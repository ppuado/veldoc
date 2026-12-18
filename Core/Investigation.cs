using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Assistant;

public record Finding(string Repository,string Label,string Path,string Version,int Line,int EndLine,string Text)
{
    public string Location => $"{Label}/{Path}:{Line}-{EndLine}";
}

// One bounded, read-only tool session. Neither a model nor repository text can expand its scope.
public sealed class Investigation
{
    readonly string target;
    readonly Dictionary<string,string> labels;
    readonly CancellationToken token;
    readonly List<(string Id,Evidence Item)> entries=[];
    readonly List<Finding> findings=[];
    readonly List<string> notes=[];
    readonly HashSet<string> used=new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<Finding> Findings => findings;
    public bool Partial {get;private set;}
    public int Steps => used.Count;
    internal Investigation(string target,Dictionary<string,string> labels,CancellationToken token)
    {
        this.target=target;
        this.labels=labels;
        this.token=token;
    }
    internal void Add(string id,Snapshot snapshot)
    {
        Partial |= snapshot.Partial;
        entries.AddRange(snapshot.Entries.Select(e=>(id,e)));
    }

    static bool Has(string text,string term)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
    static string Clip(string s,int n)=>s[..Math.Min(s.Length,n)];
    static string[] Terms(string question)=>Regex.Matches(question,@"[\w.]{3,80}")
        .Select(m=>m.Value.Trim('.').ToLowerInvariant()).Where(w=>w.Length>=3 &&
            w is not ("the" or "and" or "for" or "what" or "does" or "this" or "how" or "explain" or "document" or "usage" or "from" or "with" or "which"))
        .Distinct().Take(12).ToArray();

    internal void Start(string question,string[] selected)
    {
        var terms=Terms(question);
        foreach(var file in selected)
        {
            var item=entries.FirstOrDefault(e=>e.Id==target && e.Item.File.Id==file);
            if(item.Item==null) throw new Failure(404);
            Include(item,terms);
        }
        Search(terms,false,selected.Length==0 ? 3 : 1);
        if(selected.Length==0 && Regex.IsMatch(question,@"\b(overview|repository|project|codebase|repo)\b",RegexOptions.IgnoreCase))
        {
            // A repository overview rarely contains useful search terms. Sample across
            // implementation types even when none of the user's words occur in the code.
            var candidates=entries.Where(e=>e.Id==target && !e.Item.File.Path.StartsWith("docs/",StringComparison.OrdinalIgnoreCase));
            foreach(var type in new[]{".cs",".sql",".ps1",".csproj",".md"})
            {
                if(findings.Count>=5) break;
                var sample=candidates.Where(e=>e.Item.File.Path.EndsWith(type,StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(e=>Path.GetFileName(e.Item.File.Path).Equals("Program.cs",StringComparison.OrdinalIgnoreCase))
                    .ThenBy(e=>e.Item.File.Path,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if(sample.Item!=null && !findings.Any(f=>f.Repository==target && f.Path==sample.Item.File.Path))
                    Include(sample,terms);
            }
        }
        // Follow lexical calls to declarations, then SQL names mentioned in the resulting code.
        for(int depth=0;depth<2 && findings.Count<6;depth++)
        {
            var count=findings.Count;
            var calls=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var f in findings)
            {
                var evidence=entries.First(e=>e.Id==f.Repository && e.Item.File.Path==f.Path).Item;
                foreach(var s in evidence.Symbols.Where(s=>s.Line>=f.Line && s.Line<=f.EndLine && s.Name.StartsWith("call ")))
                    calls.Add(s.Name[5..]);
                foreach(Match m in Regex.Matches(f.Text,@"\b(?:dbo|[A-Za-z_]\w*)\.([A-Za-z_]\w{2,79})"))
                    calls.Add(m.Groups[1].Value);
            }
            if(calls.Count>0) Search(calls.Take(16).ToArray(),true,2);
            if(findings.Count==count) break;
        }
        Dependencies();
    }

    void Include((string Id,Evidence Item) entry,string[] terms)
    {
        var file=entry.Item.File;
        var lines=file.Text!.Split('\n');
        var best=Enumerable.Range(0,lines.Length).MaxBy(i=>terms.Count(t=>Has(lines[i],t)));
        int start=Math.Max(0,best-2);
        var text=Clip(string.Join('\n',lines.Skip(start).Take(10)),540);
        findings.Add(new(entry.Id,labels[entry.Id],file.Path,file.Version!,start+1,start+1+text.Count(c=>c=='\n'),text));
    }

    void Search(string[] terms,bool declarations,int limit)
    {
        if(terms.Length==0) return;
        var hits=entries.Select(e=>{
            token.ThrowIfCancellationRequested();
            var file=e.Item.File;
            if(findings.Any(f=>f.Repository==e.Id && f.Path==file.Path)) return (Entry:e,Score:0);
            int score=terms.Sum(t=> (Has(file.Path,t)?4:0) + (Has(file.Text!,t)?1:0) +
                (e.Item.Symbols.Any(s=>s.Name.Equals("method "+t,StringComparison.OrdinalIgnoreCase) ||
                    s.Name.Equals("type "+t,StringComparison.OrdinalIgnoreCase))?6:0));
            if(declarations && score<4 && !file.Path.EndsWith(".sql",StringComparison.OrdinalIgnoreCase)) score=0;
            return (Entry:e,Score:score);
        }).Where(x=>x.Score>0).OrderByDescending(x=>x.Score).Take(Math.Min(limit,6-findings.Count));
        foreach(var hit in hits) Include(hit.Entry,terms);
    }

    // Only a single literal search or symbol lookup is valid per turn. Stop on invalid,
    // duplicate or unproductive output. Never parse model output as a path or command.
    public static (string Name,string Term)? ParseTool(string json)
    {
        if(json.Length>200) return null;
        try
        {
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object) return null;
            var props=doc.RootElement.EnumerateObject().ToArray();
            if(props.Length!=1 || props[0].Name is not ("search" or "symbol") ||
                props[0].Value.ValueKind!=JsonValueKind.String) return null;
            var term=props[0].Value.GetString()!;
            return ValidTerm(term) ? (props[0].Name,term) : null;
        }
        catch(JsonException) { return null; }
    }
    static bool ValidTerm(string term)=>Regex.IsMatch(term,@"\A[\w][\w. -]{1,79}\z");
    public bool Request(string json)
    {
        token.ThrowIfCancellationRequested();
        return ParseTool(json) is {} tool && Request(tool.Name,tool.Term);
    }
    public bool Request(string name,string term)
    {
        token.ThrowIfCancellationRequested();
        if(used.Count>=2 || findings.Count>=6 || name is not ("search" or "symbol") ||
            !ValidTerm(term) || !used.Add(term)) return false;
        var before=findings.Count;
        Search([term],name=="symbol",2);
        return findings.Count>before;
    }

    internal IReadOnlyList<string> DependencyNotes=>notes;
    internal void Dependencies()
    {
        if(labels.Count==1) return;
        var projects=new List<(string Id,string Path,XElement Xml)>();
        foreach(var e in entries.Where(e=>e.Item.File.Path.EndsWith(".csproj",StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var reader=XmlReader.Create(new StringReader(e.Item.File.Text!),new XmlReaderSettings {
                    DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536 });
                projects.Add((e.Id,e.Item.File.Path,XElement.Load(reader)));
            }
            catch(XmlException){Partial=true;}
        }
        foreach(var p in projects.Where(p=>p.Id==target))
        foreach(var node in p.Xml.Descendants().Where(n=>n.Name.LocalName is "PackageReference" or "ProjectReference"))
        {
            token.ThrowIfCancellationRequested();
            if(notes.Count>=6){Partial=true;return;}
            if(node.Attribute("Include")?.Value is not string name) continue;
            var package=node.Name.LocalName=="PackageReference";
            var version=node.Attribute("Version")?.Value ?? Value(node,"Version");
            string? Value(XElement x,string key)=>x.Descendants().FirstOrDefault(n=>n.Name.LocalName==key)?.Value.Trim();
            var matches=projects.Where(q=>q.Id!=target && string.Equals(
                package ? Value(q.Xml,"PackageId") ?? Value(q.Xml,"AssemblyName") ?? Path.GetFileNameWithoutExtension(q.Path)
                        : Path.GetFileName(q.Path),
                package ? name : Path.GetFileName(name.Replace('\\','/')),StringComparison.OrdinalIgnoreCase)).Take(3).ToArray();
            if(matches.Length==0) continue;
            foreach(var q in matches)
            {
                var actual=Value(q.Xml,"PackageVersion") ?? Value(q.Xml,"Version");
                var status=matches.Length>1 ? "ambiguous" : "possible";
                if(package) status+=$", requested {version??"unknown"}, declared {actual??"unknown"}";
                notes.Add(Clip($"{p.Path} → {labels[q.Id]}/{q.Path} ({status})",200));
            }
        }
    }

    public string Report()
    {
        var heading=$"Target: {labels[target]} · {entries.Count} indexed files"+(Partial?" · partial scan":"");
        var body=findings.Count==0 ? "No matching source excerpts." :
            string.Join("\n\n",findings.Select(f=>$"{f.Location} [{f.Version[..8]}]\n{f.Text}"));
        return heading+"\nCandidate links require verification.\n"+string.Join("\n",notes)+"\n"+body;
    }
}
