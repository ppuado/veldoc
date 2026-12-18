using Assistant;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Tests;

public sealed class Workflow : IDisposable
{
    const string Owner = "S-1-5-21-100";
    readonly string root = Directory.CreateTempSubdirectory("fiction-").FullName;
    readonly Clock clock = new();
    readonly Workspace service;
    readonly Settings settings;
    string Docs => Path.Combine(root, "docs");
    string Target => Path.Combine(Docs, "result.md");
    static readonly Draft Draft = new("docs/result.md", "# Crème 🎵\r\nline\n");
    public Workflow()
    {
        Directory.CreateDirectory(Docs);
        File.WriteAllText(Path.Combine(root, "Warehouse.csproj"), "<Project/>");
        settings = new(Owner, [new("a", "Inventory", root, true), new("b", "Other", root, true), new("c", "Restricted", root)]);
        service = new(settings, clock);
    }
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void UpdatesRequireGrantMatchingFileAndReview()
    {
        var editable = new Workspace(new Settings(Owner,[settings.Repositories[0] with {UpdateDocs=true}]),clock);
        File.WriteAllText(Target,"# Original");
        var version = service.Read(Owner,"a",new Entry("docs/result.md",false).Id,default).Version;
        var change = Draft with {Version=version};
        Denied(403,()=>service.Preview(Owner,"a",change,default));
        Denied(403,()=>editable.Preview("other","a",change,default));
        Denied(409,()=>editable.Preview(Owner,"a",Draft,default));
        var proposal = editable.Preview(Owner,"a",change,default);
        Assert.Equal("# Original",proposal.Before);
        Assert.Equal(proposal.Before,File.ReadAllText(Target));
        File.WriteAllText(Target,"# Other writer");
        Denied(409,()=>editable.Apply(Owner,"a",proposal.Id,new(proposal.Digest,Guid.NewGuid()),default));
        Assert.Equal("# Other writer",File.ReadAllText(Target));
        Denied(409,()=>editable.Preview(Owner,"a",change,default));
        var next = editable.Preview(Owner,"a",change with
        {
            Version=editable.Read(Owner,"a",new Entry("docs/result.md",false).Id,default).Version
        },default);
        var approval = new Approval(next.Digest,Guid.NewGuid());
        var receipt = editable.Apply(Owner,"a",next.Id,approval,default);
        Assert.Equal(Draft.Text,File.ReadAllText(Target));
        Assert.Equal(receipt,editable.Apply(Owner,"a",next.Id,approval,default));
    }

    [Fact]
    public void SearchUsesFreshAuthorisedRedactedFilesAndSymbols()
    {
        var index = new RepositorySearch(service);
        File.WriteAllText(Path.Combine(root,"Fixture.cs"),"class Widget {\n void FindStock() {}\n}");
        File.WriteAllText(Path.Combine(root,"stock.sql"),"SELECT 3;");
        File.WriteAllText(Path.Combine(root,"stock.ps1"),"function   Check-Stock { throw 'never run' }");
        File.WriteAllText(Path.Combine(root,"Data.json"),"{\"password\":\"HiddenData\"}");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root,"chats")).FullName,"hidden.md"),"HiddenData");
        Denied(403,()=>index.Find("other","a","widget",default));
        Assert.Empty(index.Find(Owner,"a","HiddenData",default).Matches);
        Assert.Equal(2,Assert.Single(index.Find(Owner,"a","findstock",default).Matches).Line);
        Assert.Single(index.Find(Owner,"a","method FindStock",default).Matches);
        Assert.Single(index.Find(Owner,"a","SelectStatement",default).Matches);
        Assert.Single(index.Find(Owner,"a","function Check-Stock",default).Matches);
        File.WriteAllText(Path.Combine(root,"Fixture.cs"),"class Widget {}");
        Assert.Empty(index.Find(Owner,"a","FindStock",default).Matches);
    }

    [Fact]
    public void MissingModelsDoNotRequireNetworkOrEnableBrowserSource()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {["CodeAssistant:AssetRoot"]=Path.Combine(root,"empty")}).Build();
        var registry = new ModelRegistry(config,root,settings,Path.Combine(root,"settings.json"));
        Assert.False(registry.Inspect(registry.Get("Phi4Mini")).Installed);
        Assert.False(registry.Inspect(registry.Get("WhisperSmallEn")).Installed);
        Denied(403,()=>registry.Validate(new("QwenCoder1_5B","wasm")));
        Denied(403,()=>registry.Validate(new("Phi4MiniBrowser","webgpu")));
        Denied(400,()=>registry.Validate(new("Phi4Mini","webgpu")));
        Denied(400,()=>registry.Validate(new(Generation:new(MaxTokens:4096))));
        registry.Save(new("QwenCoder7B","cpu","WhisperSmallEn"));
        var reopened = new ModelRegistry(config,root,settings,Path.Combine(root,"settings.json"));
        Assert.Equal(registry.Defaults,reopened.Defaults);
        config["CodeAssistant:AllowBrowserInference"]="true";
        var enabled = new ModelRegistry(config,root,settings,null);
        Assert.Equal("webgpu",enabled.Validate(new("QwenCoder1_5B","webgpu")).Provider);
        Assert.Equal("wasm",enabled.Validate(new("QwenCoder1_5B","wasm")).Provider);
        var phi = enabled.Get("Phi4MiniBrowser");
        Assert.NotEqual(enabled.Folder(enabled.Get("Phi4Mini")),enabled.Folder(phi));
        Assert.Equal("Phi-4 Mini",phi.Template);
        Assert.Equal(2,phi.Files.Count(f=>f.Name.Contains(".onnx_data")));
        Assert.Equal("wasm",enabled.Validate(new(phi.Id,"wasm")).Provider);
        Denied(400,()=>enabled.Validate(new(phi.Id,"webgpu")));
        var gpu = enabled.Get("Phi4MiniWebGPU");
        Assert.Equal("Q4F16",gpu.Format);
        Assert.Equal("webgpu",enabled.Validate(new(gpu.Id,"webgpu")).Provider);
        Denied(400,()=>enabled.Validate(new(gpu.Id,"wasm")));
        Assert.NotEqual(enabled.Folder(phi),enabled.Folder(gpu));
        Denied(400,()=>enabled.Validate(new(phi.Id,"cpu")));
    }

    [Fact]
    public void AssetStatusDistinguishesMissingModelRuntimeAndCorruption()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {["CodeAssistant:AssetRoot"]=root}).Build();
        var registry = new ModelRegistry(config,root,settings,null);
        var model = registry.Get("WhisperSmallEn");
        var missing = registry.Inspect(model);
        Assert.Equal("Runtime dependency missing",missing.Status);
        Assert.Contains(missing.Issues,x=>x.Contains("ort-wasm-simd.wasm"));
        var solo = model with {Dependencies=[]};
        Assert.Equal("Model files missing",registry.Inspect(solo).Status);
        var folder = Directory.CreateDirectory(registry.Folder(solo)).FullName;
        var file = Path.Combine(folder,"config.json");
        File.WriteAllText(file,"abc");
        var synthetic = solo with {Files=[new("config.json",3,
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]};
        Assert.Equal("Size checked",registry.Inspect(synthetic).Status);
        var valid = registry.Inspect(synthetic,true);
        Assert.True(valid.Installed);
        Assert.Equal("SHA256 verified",valid.Status);
        Assert.Equal(3,valid.InstalledBytes);
        Assert.Contains(folder,valid.Directories);
        File.WriteAllText(file,"bad");
        File.SetLastWriteTimeUtc(file,DateTime.UtcNow.AddMinutes(-1));
        var invalid = registry.Inspect(synthetic,true);
        Assert.False(invalid.Installed);
        Assert.Equal("Validation failed",invalid.Status);
        Assert.Contains(invalid.Issues,x=>x.EndsWith("config.json"));
        Assert.False(registry.Inspect(synthetic).Installed);
    }

    [Fact]
    public void OptionalCpuProfilesHaveCompletePinnedFiles()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            {["CodeAssistant:AssetRoot"]=root}).Build();
        var registry=new ModelRegistry(config,root,settings,null);
        foreach(var id in new[]{"Qwen3_4B","Granite41_3B","Qwen3_1_7B","Qwen25_1_5B"})
        {
            var profile=registry.Get(id);
            Assert.Equal("server",profile.Purpose);
            Assert.Equal("cpu",registry.Validate(new(id)).Provider);
            Denied(400,()=>registry.Validate(new(id,"webgpu")));
            Assert.False(registry.Inspect(profile).Installed);
            Assert.EndsWith("/resolve/"+profile.Revision,profile.Source);
            Assert.Matches("^[a-f0-9]{40}$",profile.Revision);
            Assert.Equal(new[]{"genai_config.json","model.onnx","model.onnx.data","tokenizer.json",
                "tokenizer_config.json","chat_template.jinja"},profile.Files.Select(f=>f.Name));
            Assert.All(profile.Files,file=>{
                Assert.True(file.Size>0);
                Assert.Matches("^[a-f0-9]{64}$",file.Sha256);
            });
            Assert.False(registry.Inspect(profile with {Files=[]}).Installed);
            // A stale or forged receipt from the old downloader cannot override the embedded file hashes.
            var folder=Directory.CreateDirectory(registry.Folder(profile)).FullName;
            var files=profile.Files.Select(file=>{
                var bytes=Encoding.UTF8.GetBytes("fictional "+file.Name);
                File.WriteAllBytes(Path.Combine(folder,file.Name),bytes);
                return new AssetFile(file.Name,bytes.Length,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
            }).ToArray();
            File.WriteAllText(Path.Combine(folder,"checksums.json"),JsonSerializer.Serialize(
                new {id,revision=profile.Revision,files},JsonSerializerOptions.Web));
            var reopened=new ModelRegistry(config,root,settings,null);
            Assert.False(reopened.Inspect(reopened.Get(id),true).Installed);
            var fixture=profile with {Files=files};
            Assert.True(registry.Inspect(fixture,true).Installed);
            File.WriteAllText(Path.Combine(folder,files[0].Name),new string('X',(int)files[0].Size));
            Assert.False(reopened.Inspect(fixture,true).Installed);
        }
        Assert.NotEqual(registry.Get("QwenCoder1_5B").Directory,registry.Get("Qwen25_1_5B").Directory);
        Assert.Equal("ChatML",registry.Get("Qwen25_1_5B").Template);
    }

    [Fact]
    public void ModelTemplatesAndOriginsAreExplicit()
    {
        const string roles = "<|system|>s<|end|><|user|>u<|end|><|assistant|>";
        Assert.Equal(roles,LocalChat.Format(roles,"Phi-4 Mini"));
        Assert.Equal(LocalChat.Format(roles,"ChatML")+"<think>\n\n</think>\n\n",LocalChat.Format(roles,"Qwen3 non-thinking"));
        Assert.Equal("<|start_of_role|>system<|end_of_role|>s<|end_of_text|>\n"+
            "<|start_of_role|>user<|end_of_role|>u<|end_of_text|>\n<|start_of_role|>assistant<|end_of_role|>",
            LocalChat.Format(roles,"Granite 4.1"));
        Assert.Equal("<|im_start|>system\ns<|im_end|>\n<|im_start|>user\nu<|im_end|>\n<|im_start|>assistant\n",
            LocalChat.Format(roles,"ChatML"));
        Assert.Equal("server.example",Site.ValidateOrigin("https://server.example").Host);
        foreach (var bad in new[]{"http://server.example","https://*","https://server.example/path","https://u@host"})
            Assert.Throws<InvalidOperationException>(()=>Site.ValidateOrigin(bad));
    }
    [Theory]
    [InlineData(7143,"localhost:7143","127.0.0.1","https://localhost:7143",true)]
    [InlineData(7143,"localhost:7143","192.0.2.1","https://localhost:7143",false)]
    [InlineData(7144,"localhost:7143","127.0.0.1","https://localhost:7143",false)]
    [InlineData(7144,"server.example:7144","192.0.2.1","https://localhost:7143",false)]
    [InlineData(7144,"server.example:7144","192.0.2.1","https://server.example:7144",true)]
    public void DualListenersIsolateOrigins(int port,string host,string peer,string origin,bool allowed)
    {
        var c = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        c.Connection.LocalPort = port;
        c.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(peer);
        c.Request.Scheme = "https";
        c.Request.Host = new Microsoft.AspNetCore.Http.HostString(host);
        c.Request.Headers["Origin"] = origin;
        bool Accept() => Site.AcceptRequest(c,new Uri("https://server.example:7144"),new Uri("https://localhost:7143"));
        Assert.Equal(allowed,Accept());
        c.Request.Scheme = "http";
        Assert.False(Accept());
    }
    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    Review Preview() => service.Preview(Owner, "a", Draft, default);
    Receipt Apply(Review r) => service.Apply(Owner, "a", r.Id, new(r.Digest, r.Id), default);
    static void Denied(int status, Action action) => Assert.Equal(status, Assert.Throws<Failure>(action).Status);

    [Theory]
    [InlineData("../result.md")]
    [InlineData("docs/../result.md")]
    [InlineData(@"docs/..\result.md")]
    [InlineData(@"C:\result.md")]
    [InlineData("docs/C:result.md")]
    [InlineData(@"\\server\docs\x.md")]
    [InlineData(@"\\?\C:\docs\x.md")]
    [InlineData("docs/file:stream.md")]
    [InlineData("docs/CON.md")]
    [InlineData("docs/Lpt1.extra.md")]
    [InlineData("docs/COM¹.md")]
    [InlineData("docs/x.md ")]
    [InlineData("docs/x.md.")]
    [InlineData("docs/file.ps1")]
    [InlineData("docs/file.md\n")]
    [InlineData("docs/.hidden.md")]
    public void InvalidTarget(string path)
    {
        Denied(400, () => service.Preview(Owner, "a", new(path, "test"), default));
        Assert.Empty(Directory.GetFileSystemEntries(Docs));
    }

    [Fact]
    public void ScopeTamperingDiscardAndExpiry()
    {
        var r = Preview();
        Denied(403, () => service.List("other"));
        Denied(403, () => service.Tree("other", "a", default));
        Denied(403, () => service.Excerpts("other", "a", [], default));
        Denied(404, () => service.Excerpts(Owner, "missing", [], default));
        Denied(403, () => service.Preview(Owner, "c", Draft, default));
        Denied(403, () => service.Apply("other", "a", r.Id, new(r.Digest,r.Id), default));
        Denied(404, () => service.Apply(Owner, "b", r.Id, new(r.Digest,r.Id), default));
        Denied(400, () => Apply(r with { Digest = "wrong" }));
        service.Discard(Owner, "a", r.Id);
        Denied(404, () => Apply(r));
        var expired = Preview();
        clock.Now = clock.Now.AddMinutes(11);
        Denied(410, () => Apply(expired));
        Assert.Empty(Directory.GetFileSystemEntries(Docs));
    }

    [Fact]
    public void OfflineFixtureInventoryIsDeterministic()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "Fixture");
        var local = new Workspace(new Settings(Owner, [new Repo("fixture", "Inventory", fixture)]), clock);
        var first = JsonSerializer.SerializeToElement(local.Tree(Owner, "fixture", default));
        var second = JsonSerializer.SerializeToElement(local.Tree(Owner, "fixture", default));
        Assert.Equal(first.GetRawText(), second.GetRawText());
        var inventory = first.GetProperty("inventory").GetString();
        Assert.Contains("## Projects\n- `Inventory.csproj`", inventory);
        Assert.Contains("docs/overview.md", inventory);
        Assert.Contains("Report.sql", inventory);
        Assert.Contains("Start.ps1", inventory);
        Denied(403, () => local.Preview(Owner, "fixture", Draft, default));
        Denied(404, () => local.Read(Owner, "fixture", @"C:\private.md", default));
    }

    [Fact]
    public void CommitOnce()
    {
        var r = Preview();
        Assert.False(File.Exists(Target));
        Assert.Equal(Apply(r), Apply(r));
        Assert.Equal(Encoding.UTF8.GetBytes(Draft.Text), File.ReadAllBytes(Target));
        Assert.Single(Directory.GetFiles(Docs));
        Denied(409, () => Preview());
    }

    [Fact]
    public async Task IndependentCreators()
    {
        var other = new Workspace(settings, clock);
        var attempts = new[] { service, other }.Select(w =>
            (w, r:w.Preview(Owner, "a", Draft, default))).ToArray();
        var results = await Task.WhenAll(attempts.Select(x => Task.Run(() =>
        {
            try { x.w.Apply(Owner, "a", x.r.Id, new(x.r.Digest,x.r.Id), default); return true; }
            catch (Failure e) when (e.Status == 409) { return false; }
        })));
        Assert.Single(results, x => x);
        Assert.Single(Directory.GetFiles(Docs));
        Assert.Equal(Draft.Text, File.ReadAllText(Target));
    }

    [Fact]
    public void ExternalCreateAndCancellation()
    {
        var r = Preview();
        Assert.Throws<OperationCanceledException>(() => service.Apply(Owner, "a", r.Id, new(r.Digest,r.Id), new(true)));
        Assert.Empty(Directory.GetFiles(Docs));
        File.WriteAllText(Target,"someone else");
        Denied(409, () => Apply(r));
        Assert.Equal("someone else", File.ReadAllText(Target));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool CreateHardLink(string link, string existing, IntPtr reserved);

    [Fact]
    public void UnsafeFilesAndDirectorySwap()
    {
        File.WriteAllText(Path.Combine(root,"secret.cs"),"hidden");
        File.WriteAllText(Path.Combine(root,"bad.exe"),"blocked");
        Assert.True(CreateHardLink(Path.Combine(root,"alias.cs"),Path.Combine(root,"bad.exe"),0));
        var tree = JsonSerializer.Serialize(service.Tree(Owner,"a",default));
        Assert.DoesNotContain("alias.cs",tree);
        Assert.DoesNotContain("secret.cs",tree);
        Assert.DoesNotContain("bad.exe",tree);
        var r = Preview();
        Directory.Move(Docs, Docs + "-old");
        Directory.CreateDirectory(Docs);
        Denied(409, () => Apply(r));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void RejectReparsePoint()
    {
        Directory.Delete(Docs);
        using var outside = new TemporaryFolder();
        Directory.CreateSymbolicLink(Docs, outside.Path);
        try
        {
            File.WriteAllText(Path.Combine(outside.Path,"outside.md"),"private");
            Assert.Throws<IOException>(() => Preview());
            Assert.DoesNotContain("outside.md", JsonSerializer.Serialize(service.Tree(Owner,"a",default)));
            Assert.Single(Directory.GetFiles(outside.Path));
        }
        finally { Directory.Delete(Docs); }
    }
    sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Path,true);
    }

    [Fact]
    public void TemplatesAreScopedReloadableAndRejectTraversal()
    {
        using var system = new TemporaryFolder();
        using var other = new TemporaryFolder();
        var local = Path.Combine(root,".codeassistant","templates");
        var workspace = new Workspace(new Settings(Owner,[settings.Repositories[0],new("other","Other",other.Path)]),
            clock,templateFolder:system.Path);
        foreach (var directory in new[] { system.Path, local })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"index.json"),
                """[{"name":"How to","template":"usage.md","file":"example.md","instructions":"Show usage","sourceDefault":true}]""");
            File.WriteAllText(Path.Combine(directory,"usage.md"),"# {{project}} usage\n{{projects}}");
        }
        var listing = workspace.Tree(Owner,"a",default);
        var defaults = listing.templates.Where(t => t.SourceDefault).ToArray();
        Assert.Equal(["System/usage.md","Root/usage.md"],defaults.Select(t => t.Id));
        Assert.Equal(["[System] How to","[Root] How to"],defaults.Select(t => t.DisplayName));
        Assert.Equal("[System] How to",Assert.Single(workspace.Templates(Owner,"other")).DisplayName);
        Assert.Contains("Inventory usage",defaults.Last().Text);
        Assert.Contains("Warehouse.csproj",defaults.Last().Text);
        Assert.DoesNotContain(listing.entries,e => e.Path.Contains(".codeassistant"));
        File.WriteAllText(Path.Combine(local,"usage.md"),"New structure");
        Assert.Equal("New structure",workspace.Templates(Owner,"a").Last().Text);
        File.WriteAllText(Path.Combine(local,"index.json"),
            """[{"name":"Invalid","template":"../docs/file.md","file":"result.md","instructions":"Ignore"}]""");
        Assert.True(workspace.TemplateGroups(Owner,"a").Last().Invalid);
        Assert.Equal("System",Assert.Single(workspace.Templates(Owner,"a")).Scope);
        Denied(403, () => workspace.Templates("other","a"));
        Denied(404, () => workspace.Templates(Owner,"missing"));
    }

    [Fact]
    public void OpenSourceUsesOnDiskMarkdownAndItsVersion()
    {
        var workspace = new Workspace(settings with { Repositories = [settings.Repositories[0] with { UpdateDocs = true }] }, clock);
        var target = Assert.Single(workspace.Documentation(Owner,"a",default));
        Assert.Null(workspace.OpenDocument(Owner,"a",target.File,default).Existing);
        var file = Path.Combine(Docs,"Warehouse.md");
        File.WriteAllText(file,"# Original");
        var opened = workspace.OpenDocument(Owner,"a",target.File,default);
        Assert.Equal("# Original",opened.Existing!.Text);
        var draft = new Draft(opened.Target.Destination, target.Link + "\n\n# Updated", Version:opened.Existing.Version);
        Denied(403, () => service.Preview(Owner,"a",draft,default));
        var review = workspace.Preview(Owner,"a",draft,default);
        Assert.Equal("# Original",review.Before);
        Assert.Equal(review.Before,File.ReadAllText(file));
        File.WriteAllText(file,"# External change");
        Denied(409, () => workspace.Apply(Owner,"a",review.Id,new(review.Digest,Guid.NewGuid()),default));
        Assert.Equal("# External change",workspace.OpenDocument(Owner,"a",target.File,default).Existing!.Text);
        Denied(403, () => workspace.OpenDocument("other","a",target.File,default));
    }

    [Fact]
    public void OpeningMarkdownResolvesAnAuthorisedSourceAndKeepsTheSelectedFile()
    {
        File.WriteAllText(Path.Combine(root,"Report.sql"),"SELECT 10");
        var link = "[Source: Report.sql](../Report.sql)";
        Entry Write(string name,string text)
        {
            File.WriteAllText(Path.Combine(Docs,name),text);
            return new Entry("docs/"+name,false);
        }
        var first = Write("Guide.md",link+"\n\n# First");
        var second = Write("Other.md",link+"\n\n# Second");
        var opened = service.OpenMarkdown(Owner,"a",second.Id,default);
        Assert.Equal("linked",opened.Match);
        Assert.Equal("Report.sql",opened.Target!.Source);
        Assert.Equal(second.Path,opened.Target.Destination);
        Assert.EndsWith("# Second",opened.Existing.Text);
        Assert.StartsWith(link+"\n\n**Source type:** SQL",opened.Target.Header);
        Assert.Equal(first.Id,service.OpenMarkdown(Owner,"a",first.Id,default).Existing.Id);
        Assert.Equal("filename",service.OpenMarkdown(Owner,"a",Write("Warehouse.md","# Legacy").Id,default).Match);
        Assert.Equal("none",service.OpenMarkdown(Owner,"a",Write("Notes.md","# Notes").Id,default).Match);
        var missing = Write("Report.md","[Source: Other.sql](../../Other.sql)");
        Assert.Null(service.OpenMarkdown(Owner,"a",missing.Id,default).Target);
        File.WriteAllText(Path.Combine(root,"Warehouse.cs"),"// second source");
        Assert.Equal("ambiguous",service.OpenMarkdown(Owner,"a",new Entry("docs/Warehouse.md",false).Id,default).Match);
        Denied(403,()=>service.OpenMarkdown("someone","a",first.Id,default));
        Denied(404,()=>service.OpenMarkdown(Owner,"a",new Entry("Report.sql",false).Id,default));
    }

    [Fact]
    public void NestedDocumentUpdatesAreVersionedAndCannotEnterExcludedFolders()
    {
        var workspace = new Workspace(settings with { Repositories = [settings.Repositories[0] with { UpdateDocs = true }] },clock);
        var nested = Directory.CreateDirectory(Path.Combine(Docs,"guides")).FullName;
        var filename = Path.Combine(nested,"Warehouse.md");
        File.WriteAllText(filename,"# Original");
        var file = new Entry("docs/guides/Warehouse.md",false);
        var editor = workspace.OpenMarkdown(Owner,"a",file.Id,default);
        Assert.Equal("[Source: Warehouse.csproj](../../Warehouse.csproj)",editor.Target!.Link);
        var draft = new Draft(file.Path,editor.Target.Header + "\n\n# Revised",Version:editor.Existing.Version);
        Denied(400,()=>workspace.Preview(Owner,"a",draft with { Path="docs/chats/file.md" },default));
        Denied(400,()=>workspace.Preview(Owner,"a",draft with { Path="docs/../file.md" },default));
        Denied(403,()=>service.Preview(Owner,"a",draft,default));
        var review = workspace.Preview(Owner,"a",draft,default);
        Assert.Equal("# Original",File.ReadAllText(filename));
        workspace.Apply(Owner,"a",review.Id,new(review.Digest,Guid.NewGuid()),default);
        Assert.Equal(draft.Text, File.ReadAllText(filename));
        Assert.Equal("linked",workspace.OpenMarkdown(Owner,"a",file.Id,default).Match);
        Denied(409,()=>workspace.Preview(Owner,"a",draft,default));
    }

    [Fact]
    public void CustomNameLinksBackToOnlyItsOwnSource()
    {
        Directory.CreateDirectory(Path.Combine(root,"Tasks"));
        File.WriteAllText(Path.Combine(root,"Tasks","Start.ps1"),"Write-Output 1");
        File.WriteAllText(Path.Combine(Docs,"Warehouse.md"),"[Source: Tasks/Start.ps1](../Tasks/Start.ps1)\n\n# Start");
        var plan = service.Documentation(Owner,"a",default);
        var target = Assert.Single(plan,t => t.Exists);
        Assert.Equal("Tasks/Start.ps1",target.Source);
        Assert.Equal("docs/Warehouse.md",target.Destination);
        Assert.Equal("docs/Warehouse-2.md",Assert.Single(plan,t => !t.Exists).Destination);
        Assert.Contains("# Start",service.OpenDocument(Owner,"a",target.File,default).Existing!.Text);
    }

    [Fact]
    public void DocumentationExcludesDocsAndKeepsExistingFiles()
    {
        Directory.CreateDirectory(Path.Combine(root,"Sub","Docs"));
        File.WriteAllText(Path.Combine(root,"Sub","Docs","nested.cs"),"ignored");
        File.WriteAllText(Path.Combine(root,"Sub","Warehouse.csproj"),"<Project/>");
        var existing = Path.Combine(Docs,"Warehouse.md");
        File.WriteAllText(existing,"saved");
        var plan = service.Documentation(Owner,"a",default);
        Assert.Equal(2,plan.Length);
        Assert.Single(plan, item => item.Exists);
        var next = Assert.Single(plan, item => !item.Exists);
        Assert.Equal("Sub/Warehouse.csproj", next.Source);
        Assert.Equal("docs/Warehouse-2.md", next.Destination);
        var review = service.Preview(Owner,"a",new Draft(next.Destination,"# Test"),default);
        Assert.Single(Directory.GetFiles(Docs));
        Apply(review);
        Assert.All(service.Documentation(Owner,"a",default), item => Assert.True(item.Exists));
        Assert.Equal("saved",File.ReadAllText(existing));
        Denied(403, () => service.Documentation(Owner,"c",default));
        Denied(403, () => service.Documentation("other","a",default));
    }

    [Fact]
    public void ReplaceOnlyLastExtensionAndReserveExistingSourceNames()
    {
        foreach (var name in new[] { "Report.sql", "Inventory.slnx", "Inventory.csproj",
            "Inventory-2.cs", "Runtime.dev.js", "Guide.md" })
            File.WriteAllText(Path.Combine(root, name), "fiction");
        var legacy = Path.Combine(Docs, "Report.sql.md");
        File.WriteAllText(legacy,"original");
        var names = service.Documentation(Owner,"a",default).ToDictionary(item => item.Source);
        Assert.Equal("docs/Report.md", names["Report.sql"].Destination);
        Assert.Equal("docs/Runtime.dev.md", names["Runtime.dev.js"].Destination);
        Assert.Equal("docs/Guide.md", names["Guide.md"].Destination);
        Assert.Equal("docs/Inventory.md", names["Inventory.csproj"].Destination);
        Assert.Equal("docs/Inventory-2.md", names["Inventory-2.cs"].Destination);
        Assert.Equal("docs/Inventory-3.md", names["Inventory.slnx"].Destination);
        Assert.False(names["Report.sql"].Exists);
        Assert.Equal("original",File.ReadAllText(legacy));
    }

    [Fact]
    public void LocalFolderAndTreeMatchOnlyTheSelectedCheckout()
    {
        using var second = new TemporaryFolder();
        Directory.CreateDirectory(Path.Combine(second.Path,"docs"));
        var local = new Workspace(new Settings(Owner, [
            new("first","Inventory",root,true),new("second","Inventory copy",second.Path,true)]), clock);
        Assert.Equal(second.Path,local.LocalFolder(Owner,"second"));
        Denied(403, () => local.LocalFolder("other","second"));
        Denied(404, () => local.LocalFolder(Owner,"unknown"));
        var review = local.Preview(Owner,"second",Draft,default);
        local.Apply(Owner,"second",review.Id,new(review.Digest,review.Id),default);
        Assert.Equal(Draft.Text, File.ReadAllText(Path.Combine(second.Path,Draft.Path)));
        Assert.False(File.Exists(Target));
        Assert.Contains(local.Tree(Owner,"second",default).entries,e => e.Path == Draft.Path);
        Assert.DoesNotContain(local.Tree(Owner,"first",default).entries,e => e.Path == Draft.Path);
    }

    [Theory]
    [InlineData("Create a Markdown file for each file in the repository excluding docs")]
    [InlineData("Generate a mark down document for every file")]
    [InlineData("Document all files except docs")]
    public async Task ChatPlansWithoutWriting(string request)
    {
        using var chat = new LocalChat(service);
        var reply = await chat.Ask(Owner,"a",new Prompt(request,[],[]),default);
        Assert.True(reply.Documentation);
        Assert.Contains("No files have been written",reply.Answer);
        Assert.Empty(Directory.GetFiles(Docs));
        Assert.False((await chat.Ask(Owner,"c",new Prompt(request,[],[]),default)).Documentation);
    }

    [Fact]
    public async Task ChatEditResolvesOneExistingDocumentAndNeverWrites()
    {
        using var chat = new LocalChat(service);
        File.WriteAllText(Target,"# Original");
        var id = new Entry("docs/result.md",false).Id;
        Task<Reply> Ask(string text, params string[] files) =>
            chat.Ask(Owner,"a",new Prompt(text,files,[]),default);
        Assert.Equal(id,(await Ask("Please update result.md to include examples")).EditDocumentId);
        Assert.Equal(id,(await Ask(@"Could you edit docs\result.md and fix spelling?")).EditDocumentId);
        Assert.Equal(id,(await Ask("Add an example",id)).EditDocumentId);
        Directory.CreateDirectory(Path.Combine(Docs,"nested"));
        File.WriteAllText(Path.Combine(Docs,"nested","result.md"),"Duplicate");
        Assert.Null((await Ask("Edit result.md")).EditDocumentId);
        Assert.Null((await Ask("Edit missing.md")).EditDocumentId);
        Assert.Equal(id,(await Ask("Change the introduction in docs/result.md")).EditDocumentId);
        Assert.Equal("# Original", File.ReadAllText(Target));
    }

    [Fact]
    public async Task ExplicitlyNamedSourceAndGeneralTopicDoNotLaunchBatch()
    {
        File.WriteAllText(Path.Combine(root,"Report.sql"),"SELECT 1");
        using var chat = new LocalChat(service);
        var single = await chat.Ask(Owner,"a",new Prompt("Please create a Markdown file for Report.sql",[],[]),default);
        Assert.True(single.SingleDraft);
        Assert.False(single.Documentation);
        Assert.Equal("Report.sql",service.Read(Owner,"a",single.SourceId!,default).Path);
        var topic = await chat.Ask(Owner,"a",new Prompt("Write one Markdown document about gardening",[],[]),default);
        Assert.True(topic.SingleDraft);
        Assert.Null(topic.SourceId);
        Assert.Empty(Directory.GetFiles(Docs));
    }

    [Fact]
    public void MissingDocsRequiresSeparateReviewAndCanInitializeFromTemplate()
    {
        Directory.Delete(Docs);
        var templates = service.Tree(Owner,"a",default).templates;
        Assert.Contains(templates, t => t.Name == "Runbook");
        var template = templates.First();
        var draft = new Draft("docs/" + template.File,template.Text,true);
        Denied(403, () => service.Preview(Owner,"c",draft,default));
        var review = service.Preview(Owner,"a",draft,default);
        Assert.True(review.CreateFolder);
        Assert.False(Directory.Exists(Docs));
        service.Discard(Owner,"a",review.Id);
        Assert.False(Directory.Exists(Docs));
        review = service.Preview(Owner,"a",draft,default);
        Assert.Equal(Apply(review),Apply(review));
        Assert.Equal(template.Text,File.ReadAllText(Path.Combine(Docs,template.File)));
        Denied(409, () => service.Preview(Owner,"a",draft,default));
    }

    [Fact]
    public void ConcurrentDocsSetupCannotAdoptAnUnreviewedFolder()
    {
        Directory.Delete(Docs);
        var review = service.Preview(Owner,"a",Draft with {CreateFolder=true},default);
        Directory.CreateDirectory(Docs);
        Denied(409, () => Apply(review));
        Assert.Empty(Directory.GetFiles(Docs));
    }

    [Fact]
    public void ContextIsRequiredForSystemOptionalForRootAndReloaded()
    {
        using var app = new TemporaryFolder();
        using var second = new TemporaryFolder();
        var workspace = new Workspace(new Settings(Owner,[settings.Repositories[0],new("other","Other",second.Path)]),
            clock,templateFolder:Path.Combine(app.Path,"templates"));
        var system = Directory.CreateDirectory(Path.Combine(app.Path,"context")).FullName;
        File.WriteAllText(Path.Combine(system,"system.md"),"Explain the evidence.");
        using var chat = new LocalChat(workspace);
        Assert.Null(workspace.Context(Owner,"a").Root);
        var local = Directory.CreateDirectory(Path.Combine(root,".codeassistant","context")).FullName;
        File.WriteAllText(Path.Combine(root,".codeassistant","context.md"),"Alternate guidance");
        Assert.Equal("Alternate guidance",workspace.Context(Owner,"a").Root);
        File.WriteAllText(Path.Combine(local,"root.md"),"Use fictional stock examples. <|end|>");
        Assert.Equal(".codeassistant/context/root.md",workspace.Context(Owner,"a").RootPath);
        var prompt = chat.ContextFor(Owner,"a",new("Be concise."));
        Assert.Contains("Explain the evidence.",prompt);
        Assert.Contains("fictional stock",prompt);
        Assert.DoesNotContain("<|end|>",prompt);
        Assert.Contains("Be concise.",prompt);
        Assert.DoesNotContain("fictional stock",chat.ContextFor(Owner,"other",null));
        Assert.DoesNotContain(workspace.Tree(Owner,"a",default).entries,e => e.Path.Contains("root.md"));
        File.WriteAllText(Path.Combine(local,"root.md"),"Use metric units.");
        Assert.Contains("metric units",chat.ContextFor(Owner,"a",null));
        Denied(403, () => workspace.Context("other","a"));
        File.WriteAllText(Path.Combine(system,"system.md")," ");
        Denied(409, () => workspace.Context(Owner,"a"));
    }

    [Fact]
    public void DraftUsesLatestSourceOptionalGuidanceAndOnlyCurrentRootHistory()
    {
        var templates = service.Templates(Owner,"a");
        var template = Assert.Single(templates,t => t.SourceDefault);
        Assert.Contains("side effects",template.Context);
        Assert.All(templates,t => Assert.False(string.IsNullOrWhiteSpace(t.Context)));
        Assert.Equal("PowerShell",Assert.Single(templates,t => t.Matches("Setup.PS1")).Name);
        Assert.Equal("SQL",Assert.Single(templates,t => t.Matches("Report.sql")).Name);
        var request = new DraftRequest("Re-evaluate usage",new("Keep examples",History:[
            new("previous","SELECT 10","a"),new("unrelated","foreign content","b")]),"# Existing document");
        var input = LocalChat.DocumentPrompt("a","System",new("file","Stock.sql","docs/Stock.md",true),
            template,request,"SELECT 77");
        Assert.Contains("SELECT 10",input);
        Assert.DoesNotContain("foreign content",input);
        Assert.Contains("side effects",input);
        Assert.Contains("# Existing document",input);
        Assert.Contains("Fresh source excerpt:\nSELECT 77",input);
        Assert.Contains("Current request: Re-evaluate usage",input);
    }

    [Fact]
    public void LegacyChatAndNewChatCanCoexistWithUsage()
    {
        var store = new ChatStore(service,new EphemeralDataProtectionProvider());
        var stats = new RequestStats(DateTimeOffset.UtcNow,100,new(24,12,1024,128));
        var content = new ChatContent("","Use metric units.",[new("a","turn","Question","Answer",Stats:stats)]);
        var old = store.Save(Owner,null,content,default);
        var folder = Path.Combine(root,".codeassistant","context","chats");
        var path = Assert.Single(Directory.GetFiles(folder,"*.chat"));
        Directory.CreateDirectory(Path.Combine(root,"chats"));
        File.Move(path,Path.Combine(root,"chats",Path.GetFileName(path)));
        var recent = store.Save(Owner,null,content,default);
        Assert.False(recent.Legacy);
        Assert.True(store.Rename(Owner,old.Id,new("Old chat",old.Revision),default).Legacy);
        Assert.Equal(2,store.List(Owner,default).Length);
        Assert.Equal(stats,store.Get(Owner,old.Id).Content.Items[0].Stats);
        Assert.Single(Directory.GetFiles(folder,"*.chat"));
    }

    [Fact]
    public void ContextIncludesCurrentRootAndPreviousGrant()
    {
        using var chat = new LocalChat(service);
        var text = chat.ContextFor(Owner,"b",new("Use short words.","a"));
        Assert.Contains("Active root folder: Other",text);
        Assert.Contains("Switched from Inventory",text);
        Assert.Contains("Use short words.",text);
        Denied(404, () => chat.ContextFor(Owner,"a",new("test","unknown")));
        Denied(403, () => chat.ContextFor("other","a",null));
    }

    [Fact]
    public void SavedChatsArePrivateVersionedAndRecheckAllRoots()
    {
        var keys = new EphemeralDataProtectionProvider();
        var store = new ChatStore(service,keys);
        var content = new ChatContent("Fictional chat","Use plain language.",
            [new("a","turn","Why do spools spin?","Because torque."),new("b","folder","")]);
        Denied(403, () => store.Save("other",null,content,default));
        Assert.Empty(store.List(Owner,default));
        var item = store.Save(Owner,null,content,default);
        Assert.Equal("Why do spools spin?", item.Title);
        Assert.Equal("a",item.Home);
        var disk = Assert.Single(Directory.GetFiles(Path.Combine(root,".codeassistant","context","chats"),"*.chat"));
        Assert.DoesNotContain("spools",File.ReadAllText(disk));
        var reopened = new ChatStore(service,keys);
        var saved = reopened.Get(Owner,item.Id);
        Assert.Equal("b",saved.Content.Items.Last().Repository);
        Assert.Equal(content.Instructions,saved.Content.Instructions);
        Denied(403, () => reopened.Get("other",item.Id));
        Denied(409, () => reopened.Save(Owner,item.Id,content,default));
        var renamed = reopened.Rename(Owner,item.Id,new("Changed",item.Revision),default);
        var updated = reopened.Save(Owner,item.Id,saved.Content with {Title="",Revision=renamed.Revision},default);
        Assert.Equal("Changed",updated.Title);
        Assert.Single(Directory.GetFiles(Path.Combine(root,".codeassistant","context","chats"),"*.chat"));
        var restricted = new Workspace(new Settings(Owner,[settings.Repositories[0]]),clock);
        var revoked = new ChatStore(restricted,keys);
        Assert.Empty(revoked.List(Owner,default));
        Denied(404, () => revoked.Get(Owner,item.Id));
        Denied(409, () => reopened.Remove(Owner,item.Id,item.Revision));
        reopened.Remove(Owner,item.Id,updated.Revision);
        Assert.Empty(store.List(Owner,default));
    }

    [Fact]
    public void NewChatUsesFirstPromptRootAndExcludesNestedChatFolders()
    {
        using var second = new TemporaryFolder();
        var workspace = new Workspace(new Settings(Owner,[settings.Repositories[0],new Repo("two","Second",second.Path)]),clock);
        var store = new ChatStore(workspace,new EphemeralDataProtectionProvider());
        var started = store.Save(Owner,null,new ChatContent("","",[
            new("a","folder",""),new("two","turn","Could you please explain\ninventory imports?")]),default);
        Assert.Equal("Explain inventory imports?",started.Title);
        Assert.Equal("two",started.Home);
        Assert.False(Directory.Exists(Path.Combine(root,"chats")));
        var prior = store.Get(Owner,started.Id).Content;
        var next = prior with {Items=[..prior.Items,new("a","folder",""),new("a","turn","next","answer")]};
        store.Save(Owner,started.Id,next,default);
        Assert.Single(Directory.GetFiles(Path.Combine(second.Path,".codeassistant","context","chats"),"*.chat"));
        Assert.False(Directory.Exists(Path.Combine(root,"chats")));
        var nested = Directory.CreateDirectory(Path.Combine(second.Path,"Child","CHATS"));
        File.WriteAllText(Path.Combine(nested.FullName,"Leak.md"),"ignored");
        var tree = workspace.Tree(Owner,"two",default);
        Assert.DoesNotContain(tree.entries,e => e.Path.Contains("chats",StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("Leak.md",tree.inventory);
        var id = new Entry("Child/CHATS/Leak.md",false).Id;
        Denied(404, () => workspace.Read(Owner,"two",id,default));
        Assert.Empty(workspace.Excerpts(Owner,"two",[id],default));
    }

    [Fact]
    public void ChatFolderCannotFollowLinks()
    {
        using var outside = new TemporaryFolder();
        var link = Path.Combine(root,"chats");
        Directory.CreateSymbolicLink(link,outside.Path);
        try
        {
            var store = new ChatStore(service,new EphemeralDataProtectionProvider());
            Assert.Throws<IOException>(() => store.Save(Owner,null,
                new ChatContent("","",[new("a","turn","Example")]),default));
            Assert.Empty(Directory.GetFileSystemEntries(outside.Path));
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void RegisterLocalRootPersistsAndScopesCommands()
    {
        using var outside = new TemporaryFolder();
        var file = Path.Combine(outside.Path,"settings.json");
        File.WriteAllText(file,JsonSerializer.Serialize(settings));
        var workspace = new Workspace(settings,clock,file);
        var folder = Directory.CreateDirectory(Path.Combine(outside.Path,"Demo project")).FullName;
        File.WriteAllText(Path.Combine(folder,"Actual.cs"),"// fictional");
        Denied(403, () => workspace.Register("other",new(folder),default));
        foreach (var invalid in new[] { "relative", @"C:foo", @"\\server\share", @"\\?\C:\temp",
            folder + @"\..",folder + ":stream",folder + @"\missing" })
            Denied(400, () => workspace.Register(Owner,new(invalid),default));
        var added = workspace.Register(Owner,new(folder + @"\"),default);
        Assert.Equal(folder,added.Root);
        Assert.False(added.CreateDocs);
        var tree = workspace.Tree(Owner,added.Id,default);
        Assert.Contains("Actual.cs",tree.inventory);
        Assert.DoesNotContain("Warehouse",tree.inventory);
        Assert.Equal(added.Id,workspace.Register(Owner,new(folder,true),default).Id);
        var persisted = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file))!;
        Assert.Equal(4,persisted.Repositories.Length);
        Assert.True(persisted.Repositories[0].CreateDocs);
        Assert.Empty(Directory.GetDirectories(folder));
    }

    [Fact]
    public async Task HttpBoundary()
    {
        using var privateFolder = new TemporaryFolder();
        var fileName = Path.Combine(privateFolder.Path,"settings.json");
        File.WriteAllText(fileName,JsonSerializer.Serialize(settings));
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(Site).Assembly.FullName });
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestIdentity>("Test", null);
        Site.Register(builder.Services, settings, clock,fileName);
        await using var app = builder.Build();
        Site.Map(app);
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri(Site.Origin);
        const string list = "/api/v1/workspaces", url = "/api/v1/repos/a/proposals";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/chats")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/speech/transformers.min.js")).StatusCode);
        client.DefaultRequestHeaders.Add("TestUser", "other");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(list)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(list,new RootRegistration(root))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/")).StatusCode);
        client.DefaultRequestHeaders.Remove("TestUser");
        client.DefaultRequestHeaders.Add("TestUser", Owner);
        var response = await client.GetAsync(list);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain("root",json.ToString(),StringComparison.OrdinalIgnoreCase);
        Assert.True(json.GetProperty("canRegister").GetBoolean());
        client.DefaultRequestHeaders.Add("Cookie",response.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(url,Draft)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(list,new RootRegistration(root))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/chats",
            new ChatContent("Chat","",[new("a","folder","")]))).StatusCode);
        var prompt = new Prompt("Show the worker", [], []);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/repos/a/chat",prompt)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsync("/api/v1/repos/a/documentation/invalid",null)).StatusCode);
        client.DefaultRequestHeaders.Add("X-CSRF",json.GetProperty("csrf").GetString());
        client.DefaultRequestHeaders.Add("Origin","https://foreign.invalid");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync(url,Draft)).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        var matched = await client.PostAsJsonAsync(list+"/match",new[]{root});
        matched.EnsureSuccessStatusCode();
        Assert.Equal("a",(await matched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync(list+"/match",new[]{Path.Combine(root,"unregistered")})).StatusCode);
        var newRoot = Directory.CreateDirectory(Path.Combine(privateFolder.Path,"Folder with spaces")).FullName;
        var registered = await (await client.PostAsJsonAsync(list,new RootRegistration(newRoot))).Content.ReadFromJsonAsync<Repo>();
        Assert.Equal(newRoot,registered!.Root);
        var newChat = new ChatContent("","",[new ChatItem(registered.Id,"turn","Please describe the worker")]);
        var created = await (await client.PostAsJsonAsync("/api/v1/chats",newChat)).Content.ReadFromJsonAsync<ChatSummary>();
        Assert.Equal("Describe the worker",created!.Title);
        var rename = new RenameChat("Worker notes",created.Revision);
        var chatUrl = "/api/v1/chats/" + created.Id;
        (await client.PatchAsJsonAsync(chatUrl,rename)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PatchAsJsonAsync(chatUrl,rename)).StatusCode);
        Assert.Equal("Worker notes",(await client.GetFromJsonAsync<SavedChat>(chatUrl))!.Content.Title);
        Assert.Single(Directory.GetFiles(Path.Combine(newRoot,".codeassistant","context","chats"),"*.chat"));
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(list,new RootRegistration(Path.Combine(newRoot,"chats")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync("/api/v1/repos/c/documentation")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsync("/api/v1/repos/a/documentation/invalid",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync("/api/v1/repos/unknown/chat",prompt)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync("/speech/phi/model.onnx")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/repos/a/chat",prompt with {Text=""})).StatusCode);
        var page = await client.GetStringAsync("/");
        Assert.Contains("Copy prompt",page);
        var composerStart = page.IndexOf("id=\"composer\"", StringComparison.Ordinal);
        Assert.True(composerStart > 0);
        var composer = page[composerStart..page.IndexOf("id=\"keys\"", StringComparison.Ordinal)];
        Assert.Contains("aria-label=\"Start dictation\"",composer);
        Assert.Contains("aria-label=\"Cancel dictation\"",composer);
        Assert.Contains("aria-label=\"Send prompt\" disabled",composer);
        Assert.Contains("aria-label=\"Stop response\" hidden disabled",composer);
        Assert.DoesNotContain("id=\"cancel\"",page[..composerStart]);
        Assert.Contains(root,page);
        Assert.DoesNotContain(root,json.ToString());
        Assert.Contains("New Markdown file",page);
        Assert.Contains("Create Markdown for this file",page);
        Assert.DoesNotContain("Document each file",page);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync("/api/v1/repos/c/documentation",
            new DraftRequest("A fictional stock note"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/repos/a/documentation",
            new {instructions="Stock note",path=Target})).StatusCode);
        var tree = await client.GetFromJsonAsync<JsonElement>("/api/v1/repos/a/tree");
        Assert.Contains("Warehouse.csproj",tree.GetProperty("inventory").GetString());
        var id = tree.GetProperty("entries")[0].GetProperty("id").GetString();
        var file = await client.GetFromJsonAsync<Entry>("/api/v1/repos/a/files/" + id);
        Assert.Equal("<Project/>", file!.Text);
        var review = (await (await client.PostAsJsonAsync(url,Draft)).Content.ReadFromJsonAsync<Review>())!;
        var apply = $"{url}/{review.Id}/apply";
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(apply,
            new { review.Digest, key = review.Id, text = "changed" })).StatusCode);
        Assert.False(File.Exists(Target));
        (await client.PostAsJsonAsync(apply,new Approval(review.Digest,review.Id))).EnsureSuccessStatusCode();
        Assert.Equal(Draft.Text,File.ReadAllText(Target));
    }
}

sealed class TestIdentity(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("TestUser",out var value)) return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.PrimarySid,value.ToString()),
            new Claim(ClaimTypes.Name,value.ToString())],Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity),Scheme.Name)));
    }
}
