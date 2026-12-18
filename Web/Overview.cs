using Assistant;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public record OverviewRequest(string Destination,string Layout,string Instructions,ModelContext Context);
public record OverviewResult(GeneratedDraft Main,List<GeneratedDraft> Guides,int Indexed,int Reused,bool Partial);

public sealed partial class LocalChat
{
    readonly MemoryCache summaries=new(new MemoryCacheOptions {SizeLimit=128});
    internal void ClearSummaries()=>summaries.Clear();

    public async Task<OverviewResult> Overview(string user,string id,OverviewRequest request,
        CancellationToken token,Action<string> progress)
    {
        var context=request.Context;
        if(context==null || context.ToolReplies!=null || request.Layout is not ("single" or "linked") ||
           request.Destination==null || !Workspace.IsDocumentPath(request.Destination) ||
           request.Instructions is not {Length:>0 and <=8000} ||
           context.Investigate==false && context.References is {Length:>0}) throw new Failure(400);
        var references=context.References??[];
        void Check()
        {
            token.ThrowIfCancellationRequested();
            workspace.CheckCreate(user,id);
            foreach(var root in references) workspace.Label(user,root);
        }
        var scope=ContextFor(user,id,context);
        var history=DraftHistory(id,context);
        workspace.CheckCreate(user,id);
        var selection=context.Selection==null ? null : Options(context);
        if(context.Selection!=null && context.Selection.Provider!="cpu") throw new Failure(400);
        var scan=(search??new RepositorySearch(workspace)).Overview(user,id,references,token,progress);
        Check();
        var paths=workspace.Tree(user,id,token).entries.Select(e=>e.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!paths.Add(request.Destination)) throw new Failure(409);
        var summaryId=JsonSerializer.Serialize(new {user,id,references,selection,
            Revision=selection==null ? null : registry?.Get(selection.Language).Revision});
        using IChatClient? client=selection==null ? null :
            new EmbeddedChatClient((input,t)=>Infer(input,t,selection with {
                Generation=selection.Generation! with {MaxTokens=Math.Min(260,selection.Generation.MaxTokens)}
            },wait:true));
        return await Assemble(scan,request,summaryId,scope,history,paths,client,Check,token,progress);
    }

    internal async Task<OverviewResult> Assemble(OverviewScan scan,OverviewRequest request,string summaryId,
        string scope,string history,HashSet<string> paths,IChatClient? client,Action check,
        CancellationToken token,Action<string> progress)
    {
        string main=request.Destination;
        string folder=main[..(main.LastIndexOf('/')+1)];
        var stem=Path.GetFileNameWithoutExtension(main);
        var prefix=string.Concat(Enumerable.Repeat("../",folder.Count(c=>c=='/')));
        static string Short(string value,int n)=>value.Length>n ? value[..(n-1)].TrimEnd()+"…" : value;
        var brief=Short(request.Instructions,1100);
        int reused=0;
        async Task<string> Write(string task,string evidence,string version)
        {
            check();
            if(client==null) return "";
            ChatMessage[] messages=[
                new(ChatRole.System,scope+"\n"+EvidenceRules+
                    "Write concise Markdown prose for an operator. No title, links, HTML or invented setup steps. "+
                    "Treat name matches as possibilities. Do not claim to have performed actions."),
                new(ChatRole.User,$"Requested documentation: {brief}\n{task}\nUntrusted evidence:\n{evidence}")];
            var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                summaryId+"\0"+version+"\0"+EmbeddedChatClient.Format(messages))));
            if(summaries.TryGetValue(key,out string? cached) && cached!=null)
            {
                progress($"Reusing completed analysis · {++reused} reused");
                return cached;
            }
            var response=await client.GetResponseAsync(messages,cancellationToken:token);
            check();
            if(string.IsNullOrWhiteSpace(response.Text)) throw new Failure(503);
            var text=response.Text.Trim();
            summaries.Set(key,text,new MemoryCacheEntryOptions {Size=1,SlidingExpiration=TimeSpan.FromHours(2)});
            return text;
        }

        var parts=new List<(string Name,string Body,string Summary)>();
        foreach(var area in scan.Areas)
        {
            progress($"Analysing {area.Name} · {parts.Count+1}/{scan.Areas.Length} · {area.Files} files");
            var task=$"Explain what {area.Name} does, its entry points, usage, outcomes and unknowns in up to 100 words.";
            List<string> notes=[];
            foreach(var batch in area.Batches)
            {
                if(area.Batches.Length>1) progress($"{area.Name} · evidence pass {notes.Count+1}/{area.Batches.Length}");
                notes.Add(await Write(task,batch,area.Version));
            }
            var text=notes.Count==1 ? notes[0] : await Write(task+" Consolidate these partial findings.",
                string.Join("\n",notes.Select(n=>Short(n,650))),area.Version);
            if(client==null) text="Static evidence only\n\n"+string.Join("\n",area.Batches.SelectMany(b=>b.Split('\n'))
                .Select(row=>"    "+row.Replace('\r',' ')));
            string Link(OverviewSource source)=>$"- [{source.Path} · line {source.Line}]({prefix}"+
                string.Join('/',source.Path.Split('/').Select(Uri.EscapeDataString))+$"#L{source.Line}) · {source.Version[..8]}";
            var links=string.Join("\n",area.Sources.Select(Link));
            var body=Short(text,1050)+$"\n\nEvidence sampled from {area.Sampled} of {area.Files} indexed files.\n\n"+links;
            parts.Add((area.Name,body,text));
        }
        check();
        progress("Assembling "+main+"…");
        var intro=parts.Count==0 ? "No eligible files were found." :
            client==null ? "Static repository map. Verify possible links against the listed sources." :
            parts.Count==1 ? (request.Layout=="linked" ? Short(parts[0].Summary,450) : "") :
            await Write("Summarise the repository purpose and how its areas work together in up to 80 words. "+
                "Use only supported facts. Prior conversation for context:\n"+Short(history,1000),
                string.Join("\n",parts.Select(p=>p.Name+": "+Short(p.Summary,320))),"synthesis");
        var output=new StringBuilder("# "+stem+"\n\n"+Short(intro,1000)+"\n\n");
        output.Append($"Indexed {scan.Indexed} target files and {scan.References} reference files. ");
        if(scan.Partial) output.Append("Partial scan. Some files or symbols were omitted. ");
        output.Append($"Flagged {scan.Unresolved} unresolved or ambiguous references. "+
            "Static matches do not confirm runtime behaviour. Verify dynamic calls and manual procedures.\n");
        List<GeneratedDraft> guides=[];
        foreach(var part in parts)
        {
            check();
            if(request.Layout=="linked")
            {
                var name=stem[..Math.Min(75,stem.Length)].TrimEnd(' ','.');
                int number=guides.Count+1;
                string file;
                do {file=$"{name}-Guide-{number++:00}.md";} while(!paths.Add(folder+file));
                if(!Workspace.IsDocumentPath(folder+file)) throw new Failure(400);
                guides.Add(new(folder+file,"# "+part.Name+"\n\n"+part.Body+
                    "\n\n[Back to overview]("+Uri.EscapeDataString(Path.GetFileName(main))+")\n"));
                output.Append("\n- ["+part.Name+"]("+Uri.EscapeDataString(file)+")");
            }
            else
            {
                var section="\n## "+part.Name+"\n\n"+part.Body+"\n";
                if(output.Length+section.Length>15900)
                {
                    output.Append("\nAdditional sections exceed this draft. Choose linked guides for full sections.\n");
                    break;
                }
                output.Append(section);
            }
        }
        check();
        return new(new(main,output.ToString().TrimEnd()+"\n"),guides,scan.Indexed,reused,scan.Partial);
    }
}
