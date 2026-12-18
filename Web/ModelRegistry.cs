using Assistant;
using System.Security.Cryptography;
using System.Text.Json;

public record AssetFile(string Name, long Size, string Sha256);
public record Asset(string Id, string Name, string Purpose, string Directory, string? Legacy, AssetFile[] Files,
    string Source, string Revision, string? Family, string? Format, string? Description, string? License,
    string? Template, int Context, string[]? Providers, string[]? Dependencies, long MinimumBufferBytes = 0,
    string[]? RequiredFiles = null,long EstimatedBytes = 0);
public record Generation(double Temperature = 0, double TopP = .9, int TopK = 40, int MaxTokens = 512,
    int Context = 4096, double RepetitionPenalty = 1.05);
public record Selection(string Language = "Phi4Mini", string Provider = "cpu", string Speech = "WhisperBaseEn",
    Generation? Generation = null);
public record AssetState(Asset Model, string Status, string[] Issues, long Bytes, bool Enabled,
    long InstalledBytes, string[] Directories, string[] Dependencies)
{
    public bool Installed => Issues.Length == 0;
}

public sealed class ModelRegistry
{
    readonly Lock gate = new();
    readonly string root;
    readonly string? preferences;
    readonly bool allowLegacy;
    readonly Dictionary<string,(DateTime Changed, bool Valid)> checkedFiles = [];
    readonly Asset[] catalog;
    public bool BrowserAllowed { get; }
    public TimeSpan Idle { get; }
    public Selection Defaults { get; private set; } = new(Generation:new());

    public ModelRegistry(IConfiguration configuration, string contentRoot, Settings settings, string? settingsPath)
    {
        var options = configuration.GetSection("CodeAssistant");
        var configured = options["AssetRoot"];
        allowLegacy = string.IsNullOrWhiteSpace(configured);
        root = Path.GetFullPath(allowLegacy ? "../assets" : configured!,contentRoot);
        if (Path.GetRelativePath(Path.Combine(contentRoot,"wwwroot"),root).Split(Path.DirectorySeparatorChar)[0] != ".."
            && Path.GetPathRoot(root) == Path.GetPathRoot(contentRoot))
            throw new InvalidOperationException("Keep private assets outside wwwroot.");
        BrowserAllowed = options.GetValue<bool>("AllowBrowserInference");
        Idle = TimeSpan.FromMinutes(Math.Clamp(options.GetValue("IdleMinutes",5),1,120));
        using var stream = typeof(Site).Assembly.GetManifestResourceStream("models.json")!;
        catalog = JsonSerializer.Deserialize<Asset[]>(stream,JsonSerializerOptions.Web)!.Select(Staged).ToArray();
        if (settingsPath == null) return;
        var key = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(settings.Owner)));
        preferences = Path.Combine(Path.GetDirectoryName(settingsPath)!,key + ".models.json");
        if (!File.Exists(preferences)) return;
        try
        {
            var selected = JsonSerializer.Deserialize<Selection>(File.ReadAllBytes(preferences),JsonSerializerOptions.Web);
            if (selected != null) Defaults = Validate(selected);
        }
        catch (Exception e) when (e is JsonException or Failure or IOException or UnauthorizedAccessException) { }
    }

    sealed record Receipt(string Id,string Revision,AssetFile[] Files);

    // The trusted provisioning step writes the checksums beside the weights.
    // Only the embedded catalogue supplies paths, providers, templates and model revisions.
    Asset Staged(Asset model)
    {
        if(model.RequiredFiles is not {Length:>0} names) return model;
        try
        {
            var info=new FileInfo(Path.Combine(Folder(model),"checksums.json"));
            if(!info.Exists || info.Length is <1 or >65536 || info.LinkTarget!=null) return model;
            var receipt=JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(info.FullName),JsonSerializerOptions.Web);
            if(receipt?.Id!=model.Id || receipt.Revision!=model.Revision || receipt.Files?.Length!=names.Length)
                return model;
            foreach(var name in names)
            {
                if(receipt.Files.Count(f=>f?.Name==name && f.Size is >0 and <=4294967296 &&
                    f.Sha256 is {Length:64} && f.Sha256.All(char.IsAsciiHexDigit))!=1) return model;
            }
            return model with {Files=receipt.Files};
        }
        catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException) {return model;}
    }

    public Asset Get(string id) => catalog.FirstOrDefault(m => m.Id == id) ?? throw new Failure(400);
    public string Folder(Asset asset)
    {
        var path = Path.GetFullPath(asset.Directory,root);
        return allowLegacy && !Directory.Exists(path) && asset.Legacy != null
            ? Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CodeAssistant","assets",asset.Legacy)) : path;
    }

    public Selection Validate(Selection input)
    {
        var model = Get(input.Language);
        if (model.Purpose == "browser" && !BrowserAllowed) throw new Failure(403);
        if (Get(input.Speech).Purpose != "speech" || model.Purpose is not ("browser" or "server")
            || !model.Providers!.Contains(input.Provider)) throw new Failure(400);
        var g = input.Generation ?? new();
        if (g.Context is < 1024 or > 8192 || g.Context > model.Context ||
            g.MaxTokens is < 1 or > 2048 || g.MaxTokens >= g.Context ||
            g.Temperature is < 0 or > 2 || g.TopP is <= 0 or > 1 || g.TopK is < 0 or > 200 ||
            g.RepetitionPenalty is < .5 or > 2) throw new Failure(400);
        return input with {Generation = g};
    }

    public Selection Save(Selection input)
    {
        lock (gate)
        {
            var next = Validate(input);
            if (preferences != null)
            {
                var temp = preferences + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(next,JsonSerializerOptions.Web));
                File.Move(temp,preferences,true);
            }
            return Defaults = next;
        }
    }

    IEnumerable<Asset> Parts(Asset model) => (model.Dependencies ?? []).Select(Get).Append(model);

    string? Problem(Asset part, AssetFile file, bool verify, out bool verified)
    {
        verified = false;
        var relative = part.Directory + "/" + file.Name;
        var info = new FileInfo(Path.Combine(Folder(part),file.Name));
        if (!info.Exists) return "Missing " + relative;
        if (info.Length != file.Size || info.LinkTarget != null) return "Invalid " + relative;
        lock (gate)
        {
            if (!checkedFiles.TryGetValue(info.FullName,out var cached) || cached.Changed != info.LastWriteTimeUtc)
            {
                if (!verify) return null;
                using var stream = info.OpenRead();
                var digest = Convert.ToHexString(SHA256.HashData(stream));
                cached = (info.LastWriteTimeUtc,digest.Equals(file.Sha256,StringComparison.OrdinalIgnoreCase));
                checkedFiles[info.FullName] = cached;
            }
            verified = cached.Valid;
            return verified ? null : "Invalid SHA256 " + relative;
        }
    }

    public AssetState Inspect(Asset model, bool verify = false, CancellationToken token = default)
    {
        List<string> issues = [];
        if(model.RequiredFiles!=null && model.Files.Length==0)
            issues.Add("Missing or invalid "+model.Directory+"/checksums.json. Stage the complete folder and restart the server.");
        bool valid = true, missingRuntime = false, invalid = false;
        long installed = 0;
        foreach (var part in Parts(model))
        foreach (var file in part.Files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (Problem(part,file,verify,out var checkedOk) is string issue)
                {
                    issues.Add(issue);
                    invalid |= issue.StartsWith("Invalid",StringComparison.Ordinal);
                    missingRuntime |= part.Purpose == "runtime";
                }
                else if (part == model) installed += file.Size;
                valid &= checkedOk;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { invalid = true; issues.Add("Unreadable " + part.Directory + "/" + file.Name); }
        }
        var status = invalid ? "Validation failed" : missingRuntime ? "Runtime dependency missing" :
            issues.Count > 0 ? "Model files missing" : valid ? "SHA256 verified" : "Size checked";
        return new(model,status,issues.ToArray(),model.Files.Length==0 ? model.EstimatedBytes : model.Files.Sum(f => f.Size),
            model.Purpose != "browser" || BrowserAllowed,installed,Parts(model).Select(Folder).ToArray(),
            Parts(model).Where(a=>a.Purpose=="runtime").Select(a=>a.Name+" "+a.Revision).ToArray());
    }

    public object Inventory(LocalChat chat, bool verify, CancellationToken token)
    {
        if (verify) lock (gate) checkedFiles.Clear();
        var models = catalog.Where(m => m.Purpose != "runtime").Select(m => Inspect(m,verify,token)).ToArray();
        return new {models,defaults=Defaults,loaded=chat.Loaded,error=chat.Error,failed=chat.Failed,browserAllowed=BrowserAllowed,
            chat=models.Any(m => m.Model.Purpose != "speech" && m.Installed && m.Enabled),
            speech=models.Any(m => m.Model.Purpose == "speech" && m.Installed)};
    }

    public IResult PublicFile(string purpose, string path)
    {
        if (purpose == "browser" && !BrowserAllowed) return Results.NotFound();
        foreach (var model in catalog.Where(a => a.Purpose == purpose && purpose is "speech" or "browser"))
        foreach (var part in Parts(model))
        foreach (var file in part.Files)
        {
            var prefix = part.Purpose == "runtime" ? "" : Path.GetFileName(part.Directory) + "/";
            if (prefix + file.Name != path || Problem(part,file,true,out _) != null) continue;
            return Results.File(Path.Combine(Folder(part),file.Name), Path.GetExtension(path) switch
            {
                ".js" or ".mjs" => "text/javascript", ".json" => "application/json",
                ".wasm" => "application/wasm", _ => "application/octet-stream"
            }, enableRangeProcessing:true);
        }
        return Results.NotFound();
    }
}
