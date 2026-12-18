namespace Assistant;

public record OverviewSource(string Repository,string Path,int Line,string Version);
public record OverviewArea(string Name,int Files,int Sampled,string[] Batches,OverviewSource[] Sources,string Version);
public record OverviewScan(int Indexed,int References,bool Partial,int Unresolved,OverviewArea[] Areas);

public sealed partial class RepositorySearch
{
    // The index contains syntax facts only. Never resolve a project import or load a repository assembly.
    sealed record Location(string Root,string Label,Evidence Item)
    {
        public Entry File=>Item.File;
        public string At(int line)=>$"{Label}/{File.Path}:{line}";
        public OverviewSource Source(int line)=>new(Root,File.Path,line,File.Version!);
    }

    public OverviewScan Overview(string user,string target,string[] references,CancellationToken token,Action<string> progress)
    {
        if(references.Length>5 || references.Any(string.IsNullOrWhiteSpace) ||
            references.Append(target).Distinct().Count()!=references.Length+1) throw new Failure(400);
        var roots=references.Prepend(target).ToDictionary(id=>id,id=>workspace.Label(user,id));
        var dependencies=new Investigation(target,roots,token);
        List<Location> all=[];
        bool partial=false;
        foreach(var (id,label) in roots)
        {
            token.ThrowIfCancellationRequested();
            progress("Indexing "+label+"…");
            var snapshot=index.Read(user,id,token,(done,total)=>progress($"Indexing {label} · {done}/{total}"));
            dependencies.Add(id,snapshot);
            partial|=snapshot.Partial;
            all.AddRange(snapshot.Entries.Select(e=>new Location(id,label,e)));
        }

        dependencies.Dependencies();
        partial|=dependencies.Partial;
        var local=all.Where(f=>f.Root==target).OrderBy(f=>f.File.Path,StringComparer.Ordinal).ToArray();
        // Keep lookup keys exact. Name matches are candidates, never proof of dispatch.
        var definitions=all.SelectMany(f=>f.Item.Symbols
            .Where(s=>s.Name.StartsWith("method ") || s.Name.StartsWith("object "))
            .Select(s=>(Name:s.Name.Split(' ',2)[1],File:f,s.Line)))
            .ToLookup(x=>x.Name,StringComparer.OrdinalIgnoreCase);
        var projects=local.Where(f=>f.File.Path.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase))
            .Select(f=>Folder(f.File.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        static string Folder(string path)=>path[..Math.Max(0,path.LastIndexOf('/'))];
        string Area(Location f)
        {
            var dir=Folder(f.File.Path);
            for(var parent=dir;parent.Length>0;parent=Folder(parent))
                if(projects.Contains(parent)) return parent;
            return dir.Length>0 ? dir.Split('/')[0] : "Root";
        }
        var groups=local.GroupBy(Area,StringComparer.OrdinalIgnoreCase).OrderByDescending(g=>g.Count())
            .ThenBy(g=>g.Key,StringComparer.Ordinal).ToArray();
        // Bound CPU passes even for a monorepo. Roll small folders into a visible catch-all.
        var batches=groups.Take(groups.Length>8?7:8).Select(g=>(Name:g.Key,Files:g.ToArray())).ToList();
        if(groups.Length>8) batches.Add(("Other folders",groups.Skip(7).SelectMany(g=>g).ToArray()));
        List<OverviewArea> areas=[];
        int unresolved=0;
        foreach(var (name,files) in batches)
        {
            progress($"Mapping {name} · {areas.Count+1}/{batches.Count}");
            List<(int Rank,string Text,OverviewSource Source)> rows=[];
            foreach(var f in files)
            {
                token.ThrowIfCancellationRequested();
                var facts=f.Item.Symbols;
                if(facts.Length>=1024) partial=true;
                var key=facts.FirstOrDefault(s=>s.Name.StartsWith("endpoint ") || s.Name.StartsWith("object "))
                    ?? facts.FirstOrDefault(s=>s.Name.StartsWith("method ")) ?? facts.FirstOrDefault();
                var links=new List<string>();
                var visited=new HashSet<Location>();
                void Follow(Location node,int depth)
                {
                    if(!visited.Add(node)) return;
                    foreach(var s in node.Item.Symbols.OrderByDescending(s=>s.Name.StartsWith("reference ")))
                    {
                        if(links.Count>=4) break;
                        if(!s.Name.StartsWith("call ") && !s.Name.StartsWith("reference ")) continue;
                        var term=s.Name.Split(' ',2)[1];
                        var matches=definitions[term].Take(2).ToArray();
                        if(matches.Length>1) { links.Add(term+" ambiguous"); continue; }
                        if(matches.Length==0) continue;
                        var match=matches[0];
                        links.Add(term+" → "+match.File.At(match.Line));
                        if(depth>0) Follow(match.File,depth-1);
                    }
                }
                Follow(f,1);
                unresolved+=facts.Count(s=>s.Name.StartsWith("unresolved "))+
                    links.Count(l=>l.EndsWith(" ambiguous",StringComparison.Ordinal));
                var line=Math.Max(1,key?.Line??1);
                var snippet=f.File.Text!.Split('\n',line+1).ElementAtOrDefault(line-1)?.Trim()??"";
                var details=string.Join(", ",facts.Where(s=>s!=key && !s.Name.StartsWith("call ")).Take(4).Select(s=>s.Name));
                var row=$"{f.At(line)} {key?.Name} {details} | {snippet[..Math.Min(140,snippet.Length)]}";
                if(links.Count>0) row+=" | possible links: "+string.Join(", ",links);
                int rank=links.Count>0 ? 0 : key?.Name.StartsWith("endpoint ")==true ? 1 :
                    key?.Name.StartsWith("object ")==true ? 2 : key!=null ? 3 : 4;
                rows.Add((rank,row[..Math.Min(row.Length,500)],f.Source(line)));
            }
            // Split larger areas into individually cancellable passes. Keep a hard limit on
            // generation and report the actual sample size, including on a truncated scan.
            var notes=dependencies.DependencyNotes.Where(note=>files.Any(f=>
                note.StartsWith(f.File.Path+" → ",StringComparison.Ordinal))).ToArray();
            List<string> passes=[];
            List<OverviewSource> selected=[];
            var pass=new System.Text.StringBuilder(string.Join('\n',notes));
            foreach(var row in rows.OrderBy(r=>r.Rank))
            {
                if(pass.Length+row.Text.Length>2700)
                {
                    passes.Add(pass.ToString());
                    pass.Clear();
                    if(passes.Count==4) break;
                }
                selected.Add(row.Source);
                pass.AppendLine(row.Text);
            }
            if(pass.Length>0) passes.Add(pass.ToString());
            if(selected.Count<files.Length) partial=true;
            areas.Add(new(name,files.Length,selected.Count,passes.ToArray(),
                selected.Take(4).ToArray(),
                Workspace.Hash(string.Concat(files.Select(f=>f.File.Id+f.File.Version)))));
        }
        return new(local.Length,all.Count-local.Length,partial,unresolved,areas.ToArray());
    }
}
