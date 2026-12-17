using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Assistant;

public record Settings(string Owner, Repo[] Repositories);
public record RootRegistration(string Path, bool CreateDocs = false, bool UpdateDocs = false, bool UpdateOtherMarkdown = false);
public record Repo(string Id, string Name, string Root, bool CreateDocs = false, bool UpdateDocs = false, bool UpdateOtherMarkdown = false);
public record Scope(string Id, string Name, bool CreateDocs, string Folder, bool GitMarker, bool UpdateDocs = false);
public record DocumentTarget(string File, string Source, string Destination, bool Exists)
{
    public string Link => LinkAt(Destination.Count(c => c == '/'));
    internal string LinkAt(int depth) => $"[Source: {Source}]({string.Concat(Enumerable.Repeat("../",depth))}{Source})";
    public string Header => Link + "\n\n**Source type:** " + (Path.GetExtension(Source).ToLowerInvariant() switch
    {
        ".ps1" => "PowerShell script", ".psm1" => "PowerShell module", ".sql" => "SQL",
        ".cs" => "C#", ".csproj" => "C# project", ".md" => "Markdown",
        _ => Path.GetExtension(Source).TrimStart('.').ToUpperInvariant()
    });
}
public record Entry(string Path, bool Directory, string? Text = null)
{
    public string Id => Workspace.Hash(Path);
    public string? Version => Text == null ? null : Workspace.Hash(Text);
    public bool Truncated => false;
}
public record Draft(string Path, string Text, bool CreateFolder = false, string? Version = null);
public record Approval(string Digest, Guid Key, string? ConfirmPath = null);
public record Review(Guid Id, string Repository, string Path, string Text, DateTimeOffset Expires, string Digest,
    bool CreateFolder = false, string? Before = null, string Operation = "write", string? From = null,
    string[]? Folders = null);
public record Receipt(string Path, string Sha256);
public class Failure(int status) : Exception
{
    public int Status => status;
}

public sealed class Workspace(Settings settings, TimeProvider clock, string? settingsFile = null, string? templateFolder = null)
{
    volatile Repo[] roots = settings.Repositories;
    record Pending(string Owner, string Checkout, Review Review, string? SourceIdentity = null, Guid? Applied = null);
    readonly Dictionary<Guid, Pending> pending = [];
    readonly Lock gate = new();
    sealed class Change
    {
        internal Guid Cursor=Guid.NewGuid();
        internal TaskCompletionSource<Guid> Next=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    readonly Dictionary<string,Change> changes=[];

    public async Task<Guid> Changes(string user,string id,Guid? after,CancellationToken token)
    {
        Resolve(user,id);
        Task<Guid> wait;
        lock (gate)
        {
            if (!changes.TryGetValue(id,out var change)) changes.Add(id,change=new());
            if (change.Cursor!=after) return change.Cursor;
            wait=change.Next.Task;
        }
        try {await wait.WaitAsync(TimeSpan.FromSeconds(20),token);}
        catch (TimeoutException) { }
        Resolve(user,id);
        lock (gate) return changes[id].Cursor;
    }
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public bool Allowed(string? user) => !string.IsNullOrWhiteSpace(user) && user == settings.Owner;
    public bool CanRegister => settingsFile != null;
    Repo Resolve(string user, string id, bool write = false)
    {
        if (!Allowed(user)) throw new Failure(403);
        var repo = roots.SingleOrDefault(r => r.Id == id) ?? throw new Failure(404);
        if (write && !repo.CreateDocs) throw new Failure(403);
        return repo;
    }

    public Scope[] List(string user)
    {
        if (!Allowed(user)) throw new Failure(403);
        return roots.Select(r =>
        {
            bool git = false;
            try
            {
                using var checkout = new Checkout(r.Root);
                git = Path.Exists(Path.Combine(r.Root, ".git"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // A disconnected drive must not prevent selecting a different root.
            }
            return new Scope(r.Id, r.Name, r.CreateDocs, Path.GetFileName(r.Root), git,r.UpdateDocs);
        }).ToArray();
    }

    public Repo Register(string user, RootRegistration input, CancellationToken token)
    {
        if (!Allowed(user) || settingsFile == null) throw new Failure(403);
        if (string.IsNullOrWhiteSpace(input.Path)) throw new Failure(400);
        var path = input.Path.Replace('/', '\\');
        if (path.Length > 3) path = Path.TrimEndingDirectorySeparator(path);
        if (path.Split('\\').Any(part => part.Equals(".codeassistant",StringComparison.OrdinalIgnoreCase)))
            throw new Failure(400);
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1..3] != ":\\"
            || path[3..].Contains(':') || path.Contains('\0')) throw new Failure(400);
        path = char.ToUpperInvariant(path[0]) + path[1..];
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var folder = new Checkout(path);
                // Ensure we can enumerate this directory without evaluating any of its contents.
                _ = Directory.EnumerateFileSystemEntries(path).FirstOrDefault();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw new Failure(400);
            }
            var existing = roots.FirstOrDefault(r => string.Equals(r.Root,path,StringComparison.OrdinalIgnoreCase));
            if (existing != null && (!input.CreateDocs || existing.CreateDocs) &&
                (!input.UpdateDocs || existing.UpdateDocs) &&
                (!input.UpdateOtherMarkdown || existing.UpdateOtherMarkdown)) return existing;
            if (input.UpdateOtherMarkdown && !input.UpdateDocs) throw new Failure(400);
            var root = existing == null
                ? new Repo(Guid.NewGuid().ToString("N"), path.Length == 3 ? path : Path.GetFileName(path), path,
                    input.CreateDocs || input.UpdateDocs,input.UpdateDocs,input.UpdateOtherMarkdown)
                : existing with { CreateDocs = true, UpdateDocs = existing.UpdateDocs || input.UpdateDocs,
                    UpdateOtherMarkdown=existing.UpdateOtherMarkdown || input.UpdateOtherMarkdown };
            Repo[] next = [root, ..roots.Where(r => r.Id != root.Id)];
            var disk = JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsFile));
            if (disk?.Owner != user || !disk.Repositories.SequenceEqual(roots)) throw new Failure(409);
            var temp = settingsFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(new Settings(user, next),
                    new JsonSerializerOptions { WriteIndented = true }));
                token.ThrowIfCancellationRequested();
                File.Replace(temp,settingsFile,settingsFile + "." + Guid.NewGuid().ToString("N") + ".bak");
                roots = next;
                return root;
            }
            finally { File.Delete(temp); }
        }
    }

    public string[] RootIds(string user)
    {
        if (!Allowed(user)) throw new Failure(403);
        return roots.Select(r => r.Id).ToArray();
    }

    public ChatFiles Chats(string user, string id, bool create = false) =>
        new(Resolve(user, id).Root, create);

    // Only the authenticated local Razor page displays the Explorer location.
    // API requests still identify the checkout by its opaque ID.
    public string LocalFolder(string user, string id) => Resolve(user, id).Root;
    public string MatchFolder(string user, string folder)
    {
        if (!Allowed(user)) throw new Failure(403);
        if (string.IsNullOrWhiteSpace(folder)) throw new Failure(400);
        var path = Path.TrimEndingDirectorySeparator(folder.Replace('/','\\'));
        return roots.FirstOrDefault(r => r.Root.Equals(path,StringComparison.OrdinalIgnoreCase))?.Id
            ?? throw new Failure(404);
    }
    public string Label(string user, string id) => Resolve(user, id).Name;
    public object EditorAccess(string user,string folder)
    {
        var repo=Resolve(user,MatchFolder(user,folder));
        return new {repo.Id,repo.CreateDocs,repo.UpdateDocs,repo.UpdateOtherMarkdown,CanRegister};
    }
    public void CheckCreate(string user, string id) => Resolve(user, id, true);
    public static bool IsDocumentPath(string path) => Checkout.DocumentPath(path);

    public string TemplateFolder { get; } = templateFolder ?? Path.Combine(AppContext.BaseDirectory, ".codeassistant", "templates");

    public record ContextFiles(string System, string? Root, string RootPath);
    public ContextFiles Context(string user, string id)
    {
        var root = Resolve(user,id).Root;
        using var system = new Checkout(Path.Combine(Path.GetDirectoryName(TemplateFolder)!, "context"));
        var required = system.ReadTemplate("system.md", false);
        if (string.IsNullOrWhiteSpace(required)) throw new Failure(409);
        using var checkout = new Checkout(root);
        var optional = checkout.RootContext();
        return new(required, optional.Text, optional.Path);
    }

    public TemplateGroup[] TemplateGroups(string user, string? id)
    {
        if (!Allowed(user)) throw new Failure(403);
        var root = id == null ? null : Resolve(user,id).Root;
        var system = DocumentTemplate.Load("System", TemplateFolder);
        if (root == null) return [system];
        var directory = Path.Combine(root, ".codeassistant", "templates");
        var legacy = Path.Combine(root, ".codeassistant-templates");
        if (!Directory.Exists(directory) && Directory.Exists(legacy)) directory = legacy;
        return [system, Directory.Exists(directory) ? DocumentTemplate.Load("Root", directory) :
            new TemplateGroup("Root", directory, [])];
    }

    public DocumentTemplate[] Templates(string user, string id) =>
        TemplateGroups(user,id).SelectMany(g => g.Items).ToArray();

    public DocumentTarget[] Documentation(string user, string id, CancellationToken token) =>
        Plan(user,id,token).Select(p => p.Target).ToArray();

    public record DocumentEditor(DocumentTarget Target, Entry? Existing);
    public record MarkdownEditor(Entry Existing, DocumentTarget? Target, string Match);

    public MarkdownEditor OpenMarkdown(string user, string id, string file, CancellationToken token)
    {
        using var checkout = new Checkout(Resolve(user,id).Root);
        var entries = checkout.Scan(null,token,includeDocs:true);
        var doc = entries.SingleOrDefault(e => e.Id == file && e.Text != null &&
            e.Path.StartsWith("docs/",StringComparison.OrdinalIgnoreCase) &&
            e.Path.EndsWith(".md",StringComparison.OrdinalIgnoreCase)) ?? throw new Failure(404);
        if (doc.Text!.Contains("[redacted]")) return new(doc,null,"redacted");

        // Compare links only to paths derived from this authorised scan. The selected
        // document always supplies the update path and version, even with duplicate links.
        var header = doc.Text.Split('\n',2)[0].TrimStart('\uFEFF').TrimEnd();
        var sources = entries.Where(IsSource).Select(e => new DocumentTarget(e.Id,e.Path,doc.Path,true)).ToArray();
        if (header.StartsWith("[Source:",StringComparison.OrdinalIgnoreCase))
        {
            var source = sources.FirstOrDefault(t => t.Link.Equals(header,StringComparison.OrdinalIgnoreCase));
            return new(doc,source,source == null ? "missing" : "linked");
        }
        var stem = Path.GetFileNameWithoutExtension(doc.Path);
        var candidates = sources.Where(t => Path.GetFileNameWithoutExtension(t.Source).Equals(stem,StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(t.Source).Equals(stem,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (candidates.Length > 1) return new(doc,null,"ambiguous");
        var match = candidates.SingleOrDefault();
        if (match == null && doc.Path.Count(c => c == '/') == 1)
            match = Plan(entries).SingleOrDefault(p => p.Existing?.Id == file)?.Target;
        return new(doc,match,match == null ? "none" : "filename");
    }

    static bool IsSource(Entry e) => !e.Directory &&
        !e.Path.Split('/').Contains("docs", StringComparer.OrdinalIgnoreCase);

    public DocumentEditor OpenDocument(string user, string id, string file, CancellationToken token)
    {
        var editor = Plan(user,id,token).SingleOrDefault(p => p.Target.File == file) ?? throw new Failure(404);
        if (editor.Target.Exists && (editor.Existing?.Text == null || editor.Existing.Text.Contains("[redacted]")))
            throw new Failure(409);
        return editor;
    }

    DocumentEditor[] Plan(string user, string id, CancellationToken token)
    {
        using var checkout = new Checkout(Resolve(user, id, true).Root);
        return Plan(checkout.Scan(null, token, includeDocs: true));
    }

    static DocumentEditor[] Plan(List<Entry> entries)
    {
        // Match only a generated first-line marker. Never follow a path read from Markdown.
        var linked = entries.Where(e => e.Text != null)
            .ToLookup(e => e.Text!.Split('\n', 2)[0].TrimStart('\uFEFF').TrimEnd('\r'), StringComparer.OrdinalIgnoreCase);
        var paths = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
            if (!paths.TryAdd(entry.Path,entry)) throw new Failure(409);
        if (!paths.ContainsKey("docs") || !entries.Any(e => e.Directory &&
                e.Path.Equals("docs", StringComparison.OrdinalIgnoreCase))) throw new Failure(409);
        var sources = entries.Where(IsSource)
            .OrderBy(e => e.Path.Count(c => c == '/'))
            .ThenBy(e => e.Path, StringComparer.Ordinal).ToArray();
        // Reserve every original stem before allocating duplicate names. An existing
        // destination must be reported, never silently bypassed with a new suffix.
        var reserved = sources.Select(e => Path.GetFileNameWithoutExtension(e.Path))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A custom filename can coincide with a different source's default filename.
        // Reserve all marked documents before assigning names for unlinked files.
        var assigned = linked.Where(g => g.Key.StartsWith("[Source: ", StringComparison.OrdinalIgnoreCase))
            .SelectMany(g => g)
            .Where(e=>e.Path.Count(c=>c=='/')==1)
            .Select(e => Path.GetFileNameWithoutExtension(e.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return sources.Select(e =>
        {
            var stem = Path.GetFileNameWithoutExtension(e.Path);
            var target = new DocumentTarget(e.Id, e.Path, "docs/" + stem + ".md", false);
            var matches = Enumerable.Range(1,10).SelectMany(depth=>
                linked[target.LinkAt(depth)]
                    .Where(doc=>doc.Path.Count(c=>c=='/')==depth)).ToArray();
            if (matches.Length > 1)
                return new DocumentEditor(target with { Destination = matches[0].Path, Exists = true }, null);
            if (matches.Length == 1)
                return new DocumentEditor(target with { Destination = "docs/" + matches[0].Path[5..], Exists = true }, matches[0]);
            var name = stem;
            if (!assigned.Add(name))
            {
                int number = 1;
                do
                {
                    var suffix = "-" + ++number;
                    name = stem[..Math.Min(117 - suffix.Length, stem.Length)] + suffix;
                }
                while (reserved.Contains(name) || !assigned.Add(name));
            }
            var destination = "docs/" + name + ".md";
            var exists = paths.TryGetValue(destination, out var existing);
            return new DocumentEditor(target with { Destination = destination, Exists = exists }, existing);
        }).ToArray();
    }

    public record Listing(List<Entry> entries, string inventory, DocumentTemplate[] templates, bool truncated);
    public Listing Tree(string user, string id, CancellationToken token)
    {
        var repo = Resolve(user, id);
        using var checkout = new Checkout(repo.Root);
        var entries = checkout.Scan(null, token);
        var files = entries.Where(e => !e.Directory).Select(e => e.Path).ToArray();
        var projects = files.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));
        string Lines(IEnumerable<string> paths) => string.Join("\n", paths.Select(p => "- `" + p + "`"));
        var fileList = Lines(files);
        var projectList = Lines(projects);
        var templates = Templates(user,id).Select(t =>
            t.Expand(repo.Name, projectList, fileList, files.Length)).ToArray();
        var inventory = templates.FirstOrDefault(t => t.Id == "System/Inventory/template.md")?.Text ?? fileList;
        return new(entries, inventory, templates, checkout.Truncated);
    }

    public Entry Read(string user, string id, string file, CancellationToken token)
    {
        using var checkout = new Checkout(Resolve(user, id).Root);
        return checkout.Scan([file], token).SingleOrDefault(e => !e.Directory && e.Id == file) ?? throw new Failure(404);
    }

    public Entry[] Excerpts(string user, string id, HashSet<string> ids, CancellationToken token)
    {
        var repo = Resolve(user, id);
        if (ids.Count > 16) throw new Failure(400);
        using var checkout = new Checkout(repo.Root);
        return checkout.Scan(ids, token).Where(e => !e.Directory).ToArray();
    }

    // Only adjust a recognised generated first-line link, never resolve a path from Markdown.
    static string Relink(string text,string destination)
    {
        var line=text.Split('\n',2)[0].TrimStart('\uFEFF').TrimEnd('\r');
        if(!line.StartsWith("[Source: ",StringComparison.Ordinal)) return text;
        int end=line.IndexOf("](",StringComparison.Ordinal);
        if(end<10) return text;
        var source=line[9..end];
        if(!source.Split('/').All(Checkout.Safe)) return text;
        var target=new DocumentTarget("",source,destination,false);
        if(!Enumerable.Range(1,10).Any(depth=>target.LinkAt(depth)==line)) return text;
        return (text.StartsWith('\uFEFF')?"\uFEFF":"")+target.Link+text[(text.IndexOf(line,StringComparison.Ordinal)+line.Length)..];
    }

    Review Remember(string user,Repo repo,string identity,Review review,string? source=null)
    {
        var now=clock.GetUtcNow();
        foreach(var item in pending.Where(p=>p.Value.Review.Expires<=now).ToArray()) pending.Remove(item.Key);
        if(pending.Count>=128) throw new Failure(429);
        var digest=Hash(JsonSerializer.Serialize(new {user,identity,source,repo.Root,review}));
        review=review with {Digest=digest};
        pending.Add(review.Id,new Pending(user,identity,review,source));
        return review;
    }

    public Review PreviewFolder(string user,string id,string path,CancellationToken token)
    {
        var repo=Resolve(user,id,true);
        if(!Checkout.DocumentPath(path,true)) throw new Failure(400);
        lock(gate)
        {
            token.ThrowIfCancellationRequested();
            using var checkout=new Checkout(repo.Root);
            var plan=checkout.Destination(path,true);
            return Remember(user,repo,plan.Identity,new Review(Guid.NewGuid(),id,path,"",clock.GetUtcNow().AddMinutes(10),
                "",true,Operation:"folder",Folders:plan.Missing));
        }
    }

    public Review PreviewMove(string user,string id,string file,string path,CancellationToken token)
        => Relocate(user,id,file,path,token);

    public Review PreviewTrash(string user,string id,string file,CancellationToken token)
        => Relocate(user,id,file,null,token);

    Review Relocate(string user,string id,string file,string? path,CancellationToken token)
    {
        var repo=Resolve(user,id,true);
        if(!repo.UpdateDocs) throw new Failure(403);
        if(path!=null && !Checkout.DocumentPath(path)) throw new Failure(400);
        lock(gate)
        {
            var source=Read(user,id,file,token);
            if(!Checkout.DocumentPath(source.Path)) throw new Failure(400);
            var trash=path==null;
            var key=Guid.NewGuid();
            path??=$".codeassistant/trash/{key:N}/{source.Path}";
            using var checkout=new Checkout(repo.Root);
            var original=checkout.Existing(source.Path,source.Version!);
            var plan=checkout.Destination(path,false);
            var text=trash?original.Before:Relink(original.Before,path);
            if(Encoding.UTF8.GetByteCount(text)>65536) throw new Failure(400);
            return Remember(user,repo,plan.Identity,new Review(key,id,path,text,clock.GetUtcNow().AddMinutes(10),
                "",plan.Missing.Length>0,original.Before,trash?"trash":"move",source.Path,plan.Missing),original.Identity);
        }
    }

    public Review Preview(string user, string id, Draft draft, CancellationToken token)
    {
        var repo = Resolve(user, id, true);
        if (draft.Version != null && !repo.UpdateDocs) throw new Failure(403);
        if (draft.Version != null && draft.CreateFolder) throw new Failure(400);
        bool outside=draft.Path!=null && !draft.Path.StartsWith("docs/",StringComparison.OrdinalIgnoreCase);
        if (outside && draft.Version!=null && !repo.UpdateOtherMarkdown) throw new Failure(403);
        if (draft.Path == null || (outside && draft.Version==null) ||
            !draft.Path.EndsWith(".md", draft.Version == null ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) ||
            (outside ? !draft.Path.Split('/').All(Checkout.Safe) : !Checkout.DocumentPath(draft.Path)) ||
            string.IsNullOrWhiteSpace(draft.Text) || draft.Text.Contains('\0') ||
            Encoding.UTF8.GetByteCount(draft.Text) > 65536) throw new Failure(400);
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            using var checkout = new Checkout(repo.Root);
            string identity;
            string? before = null;
            string[] missing=[];
            if (draft.Version == null)
            {
                (identity,missing)=checkout.Destination(draft.Path,false);
                if(draft.CreateFolder!=missing.Contains("docs",StringComparer.OrdinalIgnoreCase)) throw new Failure(409);
            }
            else (identity,before) = checkout.Existing(draft.Path,draft.Version);
            var text=draft.Version==null ? Relink(draft.Text,draft.Path) : draft.Text;
            if(Encoding.UTF8.GetByteCount(text)>65536) throw new Failure(400);
            return Remember(user,repo,identity,new Review(Guid.NewGuid(),id,draft.Path,text,clock.GetUtcNow().AddMinutes(10),
                "",missing.Length>0,before,Folders:missing));
        }
    }

    Pending Find(string user, string id, Guid key)
    {
        if (!pending.TryGetValue(key, out var item) || item.Owner != user || item.Review.Repository != id)
            throw new Failure(404);
        if (item.Review.Expires <= clock.GetUtcNow()) throw new Failure(410);
        return item;
    }

    public void Discard(string user, string id, Guid key)
    {
        Resolve(user, id, true);
        lock (gate)
        {
            if (Find(user, id, key).Applied != null) throw new Failure(409);
            pending.Remove(key);
        }
    }

    public Receipt Apply(string user, string id, Guid key, Approval approval, CancellationToken token)
    {
        var repo = Resolve(user, id, true);
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            var item = Find(user, id, key);
            var review = item.Review;
            if (approval.Key == Guid.Empty || approval.Digest != review.Digest) throw new Failure(400);
            if (review.Operation=="trash" && approval.ConfirmPath!=review.From) throw new Failure(400);
            var result = new Receipt(review.Path, Hash(review.Text));
            if (item.Applied == approval.Key) return result;
            if (item.Applied != null) throw new Failure(409);
            using var checkout = new Checkout(repo.Root);
            var name = review.Path;
            var bytes = Encoding.UTF8.GetBytes(review.Text);
            if (review.Operation=="write" && review.Before != null)
            {
                if (!repo.UpdateDocs || (!name.StartsWith("docs/",StringComparison.OrdinalIgnoreCase) && !repo.UpdateOtherMarkdown))
                    throw new Failure(403);
                checkout.Existing(name,Hash(review.Before),item.Checkout,bytes);
            }
            else
            {
                var plan=checkout.Destination(name,review.Operation=="folder");
                if(plan.Identity!=item.Checkout || !plan.Missing.SequenceEqual(review.Folders!)) throw new Failure(409);
                if(review.From!=null)
                {
                    if(!repo.UpdateDocs) throw new Failure(403);
                    checkout.Existing(review.From,Hash(review.Before!),item.SourceIdentity,
                        review.Before==review.Text?null:bytes,name,plan.Missing,token);
                }
                else checkout.Materialize(plan.Missing,()=>{
                    if(review.Operation=="write") checkout.Publish(name,bytes,token);
                },token);
            }
            pending[key] = item with { Applied = approval.Key };
            if (changes.TryGetValue(id,out var change))
            {
                change.Cursor=Guid.NewGuid();
                change.Next.TrySetResult(change.Cursor);
                change.Next=new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            return result;
        }
    }
}
