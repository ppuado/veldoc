using Assistant;
using System.Text.RegularExpressions;

// Only the submitted request can supply path operands. The classifier may suggest
// an operation, never its paths, permissions, content, or approval.
sealed class FileRequests(Workspace workspace,string user,string root,Entry[] files,string[] selected,CancellationToken token)
{
    const RegexOptions Flags=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    const string Folder=@"(?:sub[- ]?)?(?:folder|directory)";
    const string Verb=@"^(?:(?:can|could|will|would) you |i (?:want|need|would like) (?:you )?to )?(?:please )?";
    static string Clean(string value)=>value.Trim().Trim('"' ,'\'','\x60','“','”').Replace('\\','/');
    static string PathText(string value)
    {
        var path=Clean(value);
        if(path.StartsWith("./")) path=path[2..];
        if(path.StartsWith("docs/",StringComparison.OrdinalIgnoreCase)) return "docs/"+path[5..];
        return path;
    }
    static string Docs(string value)
    {
        var path=PathText(value);
        return path.Contains('/') || path.Equals("docs",StringComparison.OrdinalIgnoreCase) ? path : "docs/"+path;
    }
    static Reply Help(string message,string suggestion)=>new(message,[],Suggestion:suggestion);
    static Reply FolderName(string parent="docs")=>Help(
        "What should the folder be called? Complete the path in the prompt to review it.","Create folder "+parent+"/");
    static Reply Invalid()=>new("Use a relative path under docs, such as docs/Guides or docs/Guides/Setup.md. Only Markdown files can be organised there. Nothing changed.",[]);
    static Reply Summary(Review review)=>new(
        (review.From==null ? "Create folder "+review.Path : review.Operation=="trash" ?
            "Move "+review.From+" to recoverable trash" : "Move "+review.From+" to "+review.Path)+
        ". Review and Apply to continue. Nothing has been written.",[],ActionReview:review);

    // Split the requested destination from the writing brief before parsing bare file commands.
    // The path always comes from the current submission, never from a model response.
    Reply? WritingRequest(string text,Turn? previous)
    {
        text=Regex.Replace(text,@"\\(?=\.md\b)","",Flags);
        bool followUp=previous!=null && Regex.IsMatch(text,@"^(call|name) it\b",Flags) &&
            Regex.IsMatch(previous.Question,@"\b(mark\s*down|document|overview)\b|\.md\b",Flags);
        if(Regex.IsMatch(text,@"^(?:open|delete|remove|rename|move|edit|update|show|how|what|where|why|when|which)\b|^(?:create|make) (?:a )?(?:new )?(folder|directory)\b",Flags))
            return null;
        var named=Regex.Match(text,@"\b(?:call it|name it|called|named)\s+(?<name>.+?)(?=\s*,|\s+(?:and|then|under|in|with|that|to|for|about|containing|covering)\b|[.!?]\s|$)",Flags);
        var direct=Regex.Match(text,@"^(?:create|make|write|draft|generate|prepare|new)\s+(?:(?:a|the|new|markdown|file|document|at)\s+)*(?<name>[^\s,]+\.md)(?=[,\s]|$)",Flags);
        var explicitName=named.Success ? named : direct;
        if(!explicitName.Success) return null;
        bool writing=Regex.IsMatch(text,@"\b(?:give me|populate|fill|write|describe|explain|summari[sz]e|include|covering|about|containing|with an? |that )\b",Flags)
            || Regex.IsMatch(text,@"\b(?:overview|summary|interrogation)\s+of\b",Flags);
        bool docs=Regex.IsMatch(text,@"\b(?:markdown|docs|document|file)\b|\.md\b",Flags);
        if(!direct.Success && !docs && !followUp)
            return Regex.IsMatch(text,@"^(call|name) it\b",Flags)
                ?new("What should the document cover in this repository?",[]):null;
        if(!writing && !followUp && !Regex.IsMatch(text,@"\bcall it\b|\bname it\b",Flags)) return null;
        if(!Regex.IsMatch(text,@"^(create|make|write|draft|generate|prepare|new)\b|\b(?:call it|name it)\b",Flags))
            return null;
        if(Regex.IsMatch(text,@"\b(?:then|and)\s+(?:then\s+)?(?:delete|move|rename|open|create|remove)\b",Flags)
            || Regex.Matches(text,@"\.md\b",Flags).Count>1)
            return new("Please specify one Markdown destination at a time.",[]);
        var name=PathText(explicitName.Groups["name"].Value);
        var location=Regex.Match(text,@"\b(?:under|inside|within|in)\s+(?:the\s+)?(?<dir>[^\s,]+)(?:\s+(?:folder|directory))?",Flags);
        if(location.Success && (location.Index<explicitName.Index || location.Index==explicitName.Index+explicitName.Length+1))
        {
            var folder=PathText(location.Groups["dir"].Value).TrimEnd('/');
            if(!folder.Equals("docs",StringComparison.OrdinalIgnoreCase) && !folder.StartsWith("docs/")) return Invalid();
            if(!name.StartsWith("docs/",StringComparison.OrdinalIgnoreCase)) name=folder+"/"+name;
        }
        if(!writing && !followUp) return Create(name,false);
        var plan=Create(name,false);
        return plan.NewPath==null ? plan : plan with {
            SingleDraft=true,Answer=$"Drafting {plan.NewPath} from the selected repository. Review before applying."};
    }

    public Reply? Parse(string input,Turn? previous=null)
    {
        var text=Regex.Replace(input.Trim().TrimEnd('.','?','!'),Verb,"",Flags);
        if(Regex.IsMatch(text,@"\b(do not|don't|never|instead of)\b",Flags)) return null;
        try
        {
            if(WritingRequest(Regex.Replace(text,@"\s+"," "),previous) is Reply plan) return plan;
        }
        catch(Failure e) when(e.Status==403) {return new("This repository is read-only. No file was created.",[]);}
        if(text.Length>1200 || text.Contains('\n')) return null;
        var command=Regex.Match(text,@"^(?<verb>open|show me|move|rename|delete|remove|create|make|add|mkdir|new|set up)\b\s*(?<args>.*)$",Flags);
        if(!command.Success) return null;
        var verb=command.Groups["verb"].Value.ToLowerInvariant();
        var args=command.Groups["args"].Value;
        if(Regex.IsMatch(args,@"\b(?:and|then) (?:then )?(?:delete|move|rename|open|create|make|remove|write|add)\b",Flags))
            return new("Please request one file or folder change at a time.",[]);
        var subject=Regex.Replace(args,@"^(?:me )?(?:(?:a|an|the|this) )?(?:new )?","",Flags);
        var item=Regex.Replace(subject,@"^(?:markdown )?(?:file|document)\b\s*(?:(?:at (?:the |this )?path|at|named|called|from|for me) )?","",Flags);
        try
        {
            if(verb=="open" || verb=="show me" && Regex.IsMatch(item,@"\.\w+$",Flags))
                return Existing(item,"open");
            if(verb is "move" or "rename")
            {
                if(Regex.IsMatch(item,@"^(?:to|into|under) ",Flags)) item="this "+item;
                var pair=Regex.Split(item,@"\s+(?:into|to|under)\s+",Flags);
                if(pair.Length!=2) return Help("Which Markdown file and destination? Use Move docs/Old.md to docs/Guides/New.md.","Move ");
                return Existing(pair[0],verb,pair[1]);
            }
            if((verb=="delete" && !Regex.IsMatch(item,@"\bfrom\b",Flags)) ||
                verb=="remove" && Regex.IsMatch(subject,@"^(?:file |docs[/\\])",Flags))
            {
                if(string.IsNullOrEmpty(item) || Regex.IsMatch(subject,@"^(?:folder|directory|all|every)\b",Flags))
                    return new("Name one Markdown file under docs to move to recoverable trash. Folder and bulk deletion are disabled.",[]);
                return Existing(item,"trash");
            }
            if(verb is "remove" or "delete" or "show me") return null;
            if(Regex.IsMatch(subject,@"^docs (?:sub[- ]?)?(?:folder|directory) (?:called|named) ",Flags))
                return Create(Regex.Replace(subject,@"^docs (?:sub[- ]?)?(?:folder|directory) (?:called|named) ","",Flags),true);
            var folder=Regex.Match(subject,"^"+Folder+@"\b\s*(?:for me\s*)?(.*)$",Flags);
            if(folder.Success || verb=="mkdir")
                return Create(folder.Success?folder.Groups[1].Value:subject,true);
            if(Regex.IsMatch(subject,@"^(?:a )?docs? (?:folder|directory)$",Flags)) return Create("docs",true);
            if(verb=="add" || Regex.IsMatch(item,@"^(?:for(?! me$)|about|describing|covering|explaining)\b",Flags)) return null;
            if(Regex.IsMatch(subject,@"^(?:markdown )?file\b",Flags) ||
                Regex.IsMatch(item,@"^(?:docs[/\\]|[\w.-]+\.md$)",Flags))
            {
                if(Regex.IsMatch(item,@"\b(?:each|every|per|all)\b",Flags)) return null;
                return Create(item,false);
            }
            return null;
        }
        catch(Failure e) when(e.Status==400) {return Invalid();}
        catch(Failure e) when(e.Status==403) {return new("This root needs reviewed creation permission for new folders and Markdown, and reviewed edit permission for moves.",[]);}
        catch(Failure e) when(e.Status==409) {return new("The destination already exists or the source changed. Check the paths and try again.",[]);}
    }

    Reply Create(string args,bool folder)
    {
        var item=Regex.Replace(args,@"^(?:called|named|at|for me)\s+","",Flags);
        if(Regex.IsMatch(item,@"^(?:called|named|under|in|inside|within|for me)$",Flags)) item="";
        var location=Regex.Match(item,@"^(?:(.*?) )?(?:inside|in|under|within|beneath) (?:the )?([^\s]+)(?: (?:folder|directory))?(?: (?:called|named) (.+))?$",Flags);
        if(location.Success)
        {
            var parent=PathText(location.Groups[2].Value).TrimEnd('/');
            if(!parent.Equals("docs",StringComparison.OrdinalIgnoreCase) && !parent.StartsWith("docs/")) return Invalid();
            if(location.Groups[1].Success && location.Groups[3].Success) return Invalid();
            var name=Clean(location.Groups[1].Value+location.Groups[3].Value);
            if(name=="") return folder?FolderName(parent):Help("What should the Markdown file be called?","Create file "+parent+"/");
            item=parent+"/"+name;
        }
        if(string.IsNullOrWhiteSpace(item)) return folder?FolderName():Help("What should the Markdown file be called?","Create file docs/");
        if(folder)
        {
            var path=Docs(item).TrimEnd('/');
            if(path.Equals("docs",StringComparison.OrdinalIgnoreCase)) path="docs";
            return Summary(workspace.PreviewFolder(user,root,path,token));
        }
        var destination=Docs(item);
        if(!Path.HasExtension(destination)) destination+=".md";
        if(!Workspace.IsDocumentPath(destination)) return Invalid();
        workspace.CheckCreate(user,root);
        if(files.Any(f=>f.Path.Equals(destination,StringComparison.OrdinalIgnoreCase)))
            return Help("That file already exists. Open it to review the saved version.","Open "+destination);
        return new("Preparing "+destination+" for review. Edit the draft before applying.",[],NewPath:destination);
    }

    Reply Existing(string raw,string operation,string? destination=null)
    {
        var path=PathText(raw);
        var matches=files.Where(f=>path is "" or "this" ? selected.Contains(f.Id) :
            (path.Contains('/') ? f.Path : Path.GetFileName(f.Path)).Equals(path,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1)
            return new(matches.Length==0?"I couldn't find a supported file with that path in this root.":"Several files match. Include the full root-relative path.",[]);
        var file=matches[0];
        if(operation=="open") return new("Opening "+file.Path+".",[file.Path],OpenFile:file);
        if(operation=="trash") return Summary(workspace.PreviewTrash(user,root,file.Id,token));
        var to=PathText(Regex.Replace(destination!,@"^(?:the )?(?:folder|directory) ","",Flags));
        if(operation=="move" && !to.Contains('/')) to=Docs(to);
        if(operation=="rename" && !to.Contains('/')) to=file.Path[..(file.Path.LastIndexOf('/')+1)]+to;
        if(!Path.HasExtension(to)) to=operation=="rename"?to+".md":to.TrimEnd('/')+"/"+Path.GetFileName(file.Path);
        return Summary(workspace.PreviewMove(user,root,file.Id,to,token));
    }

    static string[] Operands(string text)=>Regex.Matches(text,@"(?<![\w./:-])docs[/\\][\w./\\-]+",Flags)
        .Select(m=>m.Value.TrimEnd('.')).ToArray();

    public bool MayNeedModel(string text)=>text.Length<=600 && Operands(text).Length is 1 or 2 &&
        !Regex.IsMatch(text,@"^(how|which|what|why|where|when|explain|describe|edit|update)\b|\b(never|not|don't|delete|remove)\b",Flags)
        && Regex.IsMatch(text,@"\b(folder|directory|relocate|shift|move|create|open|display|bring up|pull up)\b",Flags);

    public string Classifier(string text)=>"<|system|>Classify the request using exactly one label. OPEN to view an existing file. "+
        "FOLDER to create a directory. MOVE to relocate a Markdown file. FILE to create a Markdown file. CHAT for everything else, questions or negations."+
        "<|end|><|user|>"+text.Replace("<|","< |")+"<|end|><|assistant|>";

    public Reply? Classified(string text,string label)
    {
        var paths=Operands(text);
        return (label.Trim().ToUpperInvariant(),paths.Length) switch
        {
            ("OPEN",1)=>Parse("open "+paths[0]),
            ("FOLDER",1)=>Parse("create folder "+paths[0]),
            ("FILE",1)=>Parse("create file "+paths[0]),
            ("MOVE",2)=>Parse("move "+paths[0]+" to "+paths[1]),
            _=>null
        };
    }
}
