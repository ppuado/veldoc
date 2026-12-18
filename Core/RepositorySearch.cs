using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Xml;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using System.Management.Automation.Language;

namespace Assistant;

public record Hit(string Id,string Path,int Line,string Snippet,int EndLine,string Version);
public record SearchResult(List<Hit> Matches,int Indexed,bool Partial,int Changed,int Removed);
public record Relationship(int Line,string Reference,string Status,string[] Candidates);
public record ScanResult(int Indexed,int Changed,int Removed,bool Partial);

public sealed partial class RepositorySearch(Workspace workspace, IndexStorage? storage=null)
{
    readonly EvidenceIndex index = new(workspace,storage);

    public Investigation Investigate(string user,string target,string[] references,string question,
        string[] files,CancellationToken token,Action<string>? progress=null)
    {
        if (references.Length>5 || references.Append(target).Distinct().Count()!=references.Length+1)
            throw new Failure(400);
        var ids=references.Prepend(target).ToArray();
        // Resolve every grant before reading the first checkout. No caller-supplied paths.
        var labels=ids.ToDictionary(id=>id,id=>workspace.Label(user,id));
        var run=new Investigation(target,labels,token);
        foreach(var id in ids)
        {
            token.ThrowIfCancellationRequested();
            progress?.Invoke("Inspecting "+labels[id]);
            run.Add(id,index.Read(user,id,token));
        }
        run.Start(question,files);
        return run;
    }

    internal static IEnumerable<(int Line,string Name)> Symbols(Entry entry,CancellationToken token)
    {
        var source = entry.Text!;
        switch (Path.GetExtension(entry.Path).ToLowerInvariant())
        {
            case ".cs":
                var root = CSharpSyntaxTree.ParseText(source,cancellationToken:token).GetRoot(token);
                foreach (var n in root.DescendantNodes())
                {
                    var label = n switch
                    {
                        AttributeSyntax a when a.Name.ToString() is "Route" or "HttpGet" or "HttpPost"
                            or "HttpDelete" or "HttpPut" or "HttpPatch" => "endpoint "+a.Name+" "+a.ArgumentList,
                        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax map } call
                            when map.Name.Identifier.Text is "MapGet" or "MapPost" or "MapPut" or "MapDelete"
                                or "MapPatch" or "MapGroup" => "endpoint "+map.Name.Identifier.Text+" "+
                                    call.ArgumentList.Arguments.FirstOrDefault()?.Expression,
                        LiteralExpressionSyntax literal when literal.Kind()==SyntaxKind.StringLiteralExpression
                            && System.Text.RegularExpressions.Regex.IsMatch(literal.Token.ValueText,
                                @"\A\w{1,80}\.\w{1,80}\z") => "reference "+literal.Token.ValueText,
                        InvocationExpressionSyntax call => call.Expression switch {
                            IdentifierNameSyntax i => "call " + i.Identifier.Text,
                            MemberAccessExpressionSyntax a => "call " + a.Name.Identifier.Text,
                            _ => "unresolved call"
                        },
                        BaseTypeDeclarationSyntax t => "type " + t.Identifier.Text,
                        MethodDeclarationSyntax m => "method " + m.Identifier.Text,
                        PropertyDeclarationSyntax p => "property " + p.Identifier.Text,
                        _ => null
                    };
                    if (label != null) yield return (n.GetLocation().GetLineSpan().StartLinePosition.Line+1,
                        label[..Math.Min(label.Length,200)]);
                }
                break;
            case ".csproj": case ".slnx":
                foreach (var item in References(source,token)) yield return item;
                break;
            case ".sql":
                var sql = new TSql170Parser(true).Parse(new StringReader(source),out var errors);
                if(errors.Count>0) yield return (errors[0].Line,"unresolved SQL syntax");
                if (sql is TSqlScript script)
                    foreach (var statement in script.Batches.SelectMany(b=>b.Statements))
                    {
                        yield return (statement.StartLine,statement.GetType().Name);
                        var name=statement switch {
                            ProcedureStatementBody p=>p.ProcedureReference?.Name,
                            ViewStatementBody v=>v.SchemaObjectName,
                            CreateTableStatement t=>t.SchemaObjectName,
                            FunctionStatementBody f=>f.Name,
                            _=>null
                        };
                        if(name?.BaseIdentifier is {} obj)
                            yield return (statement.StartLine,"object "+(name.SchemaIdentifier?.Value is string schema
                                ? schema+"." : "")+obj.Value);
                    }
                break;
            case ".ps1": case ".psm1":
                // Never resolve scripts, create a runspace, import modules or evaluate expressions.
                if (source.Contains("using",StringComparison.OrdinalIgnoreCase)) break;
                var scriptAst = Parser.ParseInput(source,out _,out _);
                foreach (var f in scriptAst.FindAll(n=>n is FunctionDefinitionAst,true).OfType<FunctionDefinitionAst>())
                    yield return (f.Extent.StartLineNumber,"function " + f.Name);
                foreach (var cmd in scriptAst.FindAll(n=>n is CommandAst,true).OfType<CommandAst>())
                    yield return (cmd.Extent.StartLineNumber,cmd.GetCommandName() is string name ? "call "+name : "unresolved dynamic call");
                break;
        }
    }

    static List<(int,string)> References(string text,CancellationToken token)
    {
        List<(int,string)> items=[];
        try
        {
            using var xml=XmlReader.Create(new StringReader(text),new XmlReaderSettings {
                DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=65536 });
            while (xml.Read())
            {
                token.ThrowIfCancellationRequested();
                if (xml.NodeType!=XmlNodeType.Element || xml.LocalName is not ("ProjectReference" or "PackageReference" or "Project")) continue;
                if ((xml.GetAttribute("Include") ?? xml.GetAttribute("Path")) is string value)
                    items.Add((((IXmlLineInfo)xml).LineNumber, "dependency "+value));
            }
        }
        catch (XmlException) { items.Clear(); }
        return items;
    }

    public Relationship[] Related(string user,string id,string file,string version,CancellationToken token)
    {
        var entries=index.Read(user,id,token).Entries;
        var item=entries.SingleOrDefault(x=>x.File.Id==file) ?? throw new Failure(404);
        if (item.File.Version!=version) throw new Failure(409);
        var declarations=entries.SelectMany(e=>e.Symbols
            .Where(s=>s.Name.StartsWith("method ") || s.Name.StartsWith("function "))
            .Select(s=>(Name:s.Name.Split(' ',2)[1],Location:e.File.Path+":"+s.Line)))
            .ToLookup(x=>x.Name,x=>x.Location,StringComparer.OrdinalIgnoreCase);
        List<Relationship> result=[];
        foreach (var symbol in item.Symbols)
        {
            token.ThrowIfCancellationRequested();
            var parts=symbol.Name.Split(' ',2);
            if (parts.Length!=2 || parts[0] is not ("call" or "dependency" or "unresolved")) continue;
            // No assembly binding, project evaluation, imports or external path traversal.
            // A matching name is evidence for inspection, never proof of runtime dispatch.
            string[] candidates=parts[0] switch {
                "call"=>declarations[parts[1]].Distinct().Take(8).ToArray(),
                "dependency"=>entries.Where(e=>Path.GetFileName(e.File.Path).Equals(
                    Path.GetFileName(parts[1].Replace('\\','/')),StringComparison.OrdinalIgnoreCase))
                    .Take(8).Select(e=>e.File.Path).ToArray(),
                _=>[]
            };
            result.Add(new(symbol.Line,symbol.Name,candidates.Length switch {
                0=>"Unresolved",1=>"Possible match",_=>"Ambiguous" },candidates));
            if (result.Count>=100) break;
        }
        return result.ToArray();
    }

    public ScanResult Scan(string user,string id,CancellationToken token,Action<int,int>? report=null)
    {
        var snapshot=index.Read(user,id,token,report);
        return new(snapshot.Entries.Count,snapshot.Changed,snapshot.Removed,snapshot.Partial);
    }

    public void Clear(string user,string id,CancellationToken token) => index.Clear(user,id,token);

    public Entry[] Retrieve(string user,string id,string[] words,CancellationToken token)
    {
        var snapshot=index.Read(user,id,token);
        int Score(string s) => words.Count(w=>s.Contains(w,StringComparison.OrdinalIgnoreCase));
        return snapshot.Entries.Select(e=>{
            token.ThrowIfCancellationRequested();
            var score=3*Score(e.File.Path)+Score(e.File.Text!)+
                2*Score(string.Join('\n',e.Symbols.Select(x=>x.Name)));
            return (e.File,score);
        }).OrderByDescending(x=>x.score).ThenBy(x=>x.File.Path,StringComparer.Ordinal)
            .Take(4).Select(x=>x.File).ToArray();
    }

    public SearchResult Find(string user,string id,string query,CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Length > 120) throw new Failure(400);
        var snapshot=index.Read(user,id,token);
        var term=query.Trim();
        bool Match(string s) => s.Contains(term,StringComparison.OrdinalIgnoreCase);
        List<(Hit Hit,int Rank)> hits=[];
        foreach (var item in snapshot.Entries)
        {
            token.ThrowIfCancellationRequested();
            var file=item.File;
            var text=file.Text!;
            var pos=text.IndexOf(term,StringComparison.OrdinalIgnoreCase);
            var symbol=item.Symbols.FirstOrDefault(s=>Match(s.Name));
            bool path=Match(file.Path);
            if (pos<0 && symbol==null && !path) continue;
            int line=pos<0 ? symbol?.Line ?? 1 : 1+text.AsSpan(0,pos).Count('\n');
            var excerpt=pos<0 ? symbol?.Name ?? file.Path :
                text[Math.Max(pos-55,text.LastIndexOf('\n',pos)+1)..Math.Min(text.Length,pos+Math.Max(term.Length,120))];
            hits.Add((new(file.Id,file.Path,line,excerpt,line+excerpt.Count(c=>c=='\n'),file.Version!),
                (path ? 4 : 0)+(symbol!=null ? 2 : 0)+(pos>=0 ? 1 : 0)));
        }
        return new(hits.OrderByDescending(x=>x.Rank).Take(50).Select(x=>x.Hit).ToList(),
            snapshot.Entries.Count,snapshot.Partial || hits.Count>50,snapshot.Changed,snapshot.Removed);
    }
}
