using Assistant;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace Tests;

public sealed class Stages : IDisposable
{
    readonly string folder=Directory.CreateTempSubdirectory("StageTests-").FullName;
    string Root => Path.Combine(folder,"Inventory");
    Settings User(string sid)=>new(sid,[new("one","Inventory",Root,true,true)]);
    public Stages() => Directory.CreateDirectory(Path.Combine(Root,"docs"));
    public void Dispose()=>Directory.Delete(folder,true);

    [Fact]
    public void OtherMarkdownIsExistingOnlyAndRequiresAnExplicitGrant()
    {
        var settings=User("a");
        var basic=new Workspace(settings,TimeProvider.System);
        var editable=new Workspace(new("a",[settings.Repositories[0] with {UpdateOtherMarkdown=true}]),TimeProvider.System);
        foreach (var name in new[]{"README.md","guide/Usage.MD"})
        {
            var file=Path.Combine(Root,name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file,"# Original");
            var original=editable.Read("a","one",new Entry(name,false).Id,default);
            var draft=new Draft(name,"# Reviewed",Version:original.Version);
            Assert.Equal(403,Assert.Throws<Failure>(()=>basic.Preview("a","one",draft,default)).Status);
            var review=editable.Preview("a","one",draft,default);
            Assert.Equal("# Original",File.ReadAllText(file));
            editable.Apply("a","one",review.Id,new(review.Digest,Guid.NewGuid()),default);
            Assert.Equal("# Reviewed",File.ReadAllText(file));
            Assert.Equal(409,Assert.Throws<Failure>(()=>editable.Preview("a","one",draft,default)).Status);
        }
        Assert.Throws<Failure>(()=>editable.Preview("a","one",new("New.md","# No"),default));
        foreach(var name in new[]{"../Other.md",".codeassistant/context.md","chats/messages.md","Worker.cs","nested\\foo.md"})
            Assert.Throws<Failure>(()=>editable.Preview("a","one",new(name,"# No",Version:"x"),default));
    }

    [Fact]
    public async Task CancellingDictationInvalidatesTheSingleUseTicket()
    {
        var inbox=new DictationInbox();
        var key=inbox.Start();
        var wait=inbox.Wait(key.Id,new CancellationToken(true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>wait);
        Assert.Throws<Failure>(()=>inbox.Insert(new(key.Id,"Attempt")));
    }

    [Fact]
    public void IndexReusesOnlyVerifiedEntriesAndRollsBackOnCancellation()
    {
        var cipher=new EphemeralDataProtectionProvider().CreateProtector("fixture");
        var storage=new IndexStorage(folder,(k,b)=>cipher.CreateProtector(k).Protect(b),
            (k,b)=>cipher.CreateProtector(k).Unprotect(b));
        var file=Path.Combine(Root,"Worker.cs");
        File.WriteAllText(file,"class CopperFixture {\n void Dispatch() { Run(); }\n}");
        var stamp=File.GetLastWriteTimeUtc(file);
        RepositorySearch Open(string owner="a")=>new(new Workspace(User(owner),TimeProvider.System),storage);
        var first=Open().Find("a","one","call Run",default);
        Assert.Equal(1,first.Changed);
        var hit=Assert.Single(first.Matches);
        Assert.Equal(2,hit.Line);
        Assert.Equal(2,hit.EndLine);
        Assert.Equal(0,Open().Scan("a","one",default).Changed);
        Assert.Equal(1,Open("b").Scan("b","one",default).Changed);
        Assert.Throws<Failure>(()=>Open().Clear("b","one",default));
        File.WriteAllText(file,"class CopperFixture {\n void Dispatch() { Map(); }\n}");
        File.SetLastWriteTimeUtc(file,stamp);
        using var cancel=new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(()=>Open().Scan("a","one",cancel.Token,(n,total)=>{
            if(n==total)cancel.Cancel();
        }));
        var fresh=Open().Find("a","one","call Map",default);
        Assert.Equal(1,fresh.Changed);
        Assert.NotEqual(hit.Version,Assert.Single(fresh.Matches).Version);
        Assert.Equal(1,Open("b").Scan("b","one",default).Changed);
        Assert.DoesNotContain("CopperFixture",Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(folder,"evidence.sqlite"))));
        Open().Clear("a","one",default);
        Assert.Equal(1,Open().Scan("a","one",default).Changed);
        Assert.Equal(0,Open("b").Scan("b","one",default).Changed);
        File.Delete(file);
        Assert.Equal(1,Open().Scan("a","one",default).Removed);
    }

    [Fact]
    public void RetrievalBeyondInitialFilesRejectsUnsafeProjectImportsAndMarksDynamicCalls()
    {
        for(int i=0;i<25;i++)File.WriteAllText(Path.Combine(Root,$"a{i}.txt"),"unrelated");
        File.WriteAllText(Path.Combine(Root,"worker.ps1"),"& $unknown\n# amberfixture\n$password='never-show'");
        File.WriteAllText(Path.Combine(Root,"project.csproj"),"<Project><ProjectReference Include='Data.csproj'/></Project>");
        File.WriteAllText(Path.Combine(Root,"bad.csproj"),"<!DOCTYPE x [<!ENTITY ext SYSTEM 'file:///invalid'>]><Project>&ext;</Project>");
        var index=new RepositorySearch(new Workspace(User("a"),TimeProvider.System));
        var first=index.Retrieve("a","one",["amberfixture"],default)[0];
        Assert.Equal("worker.ps1",first.Path);
        Assert.DoesNotContain("never-show",first.Text);
        Assert.Single(index.Find("a","one","unresolved dynamic call",default).Matches);
        Assert.Single(index.Find("a","one","dependency Data",default).Matches);
        Assert.Empty(index.Find("a","one","never-show",default).Matches);
    }

    [Fact]
    public void CallCandidatesAreBoundedToCurrentEvidence()
    {
        File.WriteAllText(Path.Combine(Root,"Start.cs"),"class Start { void Main() { Stock.Fetch(); } }");
        File.WriteAllText(Path.Combine(Root,"Stock.cs"),"class Stock { public static void Fetch() {} }");
        File.WriteAllText(Path.Combine(Root,"Other.cs"),"class Other { public static void Fetch() {} }");
        var index=new RepositorySearch(new Workspace(User("a"),TimeProvider.System));
        var file=Assert.Single(index.Find("a","one","Start.cs",default).Matches);
        var link=Assert.Single(index.Related("a","one",file.Id,file.Version,default));
        Assert.Equal("Ambiguous",link.Status);
        Assert.Contains("Stock.cs:1",link.Candidates);
        File.WriteAllText(Path.Combine(Root,"Start.cs"),"class Start {}");
        Assert.Equal(409,Assert.Throws<Failure>(()=>index.Related("a","one",file.Id,file.Version,default)).Status);
    }

    [Fact]
    public async Task ChangeCursorAdvancesOnlyAfterFirstVerifiedApply()
    {
        var w=new Workspace(User("a"),TimeProvider.System);
        var first=await w.Changes("a","one",null,default);
        var wait=w.Changes("a","one",first,default);
        var draft=w.Preview("a","one",new("docs/summary.md","# Fiction"),default);
        Assert.False(wait.IsCompleted);
        var key=new Approval(draft.Digest,Guid.NewGuid());
        w.Apply("a","one",draft.Id,key,default);
        var next=await wait.WaitAsync(TimeSpan.FromSeconds(1));
        Assert.NotEqual(first,next);
        w.Apply("a","one",draft.Id,key,default);
        Assert.Equal(next,await w.Changes("a","one",null,default));
        await Assert.ThrowsAsync<Failure>(()=>w.Changes("b","one",null,default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>w.Changes("a","one",next,new(true)));
    }

    [Fact]
    public async Task TwoAuthenticatedAccountsCannotSharePrivateState()
    {
        var builder=WebApplication.CreateBuilder(new WebApplicationOptions {ApplicationName=typeof(Site).Assembly.FullName});
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions,TestIdentity>("Test",null);
        var second=new Settings("b",[new("one","Also shared",Root,true),new("two","Other",Root)]);
        Site.Register(builder.Services,User("a"),TimeProvider.System,Path.Combine(folder,"a.json"),false,
            [new(second,Path.Combine(folder,"b.json"))]);
        await using var app=builder.Build();
        Site.Map(app);
        await app.StartAsync();
        async Task<HttpClient> Login(string user)
        {
            var c=app.GetTestClient();
            c.BaseAddress=new Uri(Site.Origin+"/api/v1/");
            c.DefaultRequestHeaders.Add("TestUser",user);
            var init=await c.GetAsync("workspaces");
            c.DefaultRequestHeaders.Add("Cookie",init.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
            c.DefaultRequestHeaders.Add("X-CSRF",(await init.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("csrf").GetString());
            return c;
        }
        using var a=await Login("a");
        using var b=await Login("b");
        Assert.False((await a.GetFromJsonAsync<JsonElement>("workspaces")).GetProperty("canRegister").GetBoolean());
        var ticket=await (await a.PostAsync("dictation/start",null)).Content.ReadFromJsonAsync<DictationKey>();
        var insertion=new DictationInsert(ticket!.Id,"Draft a short introduction");
        Assert.Equal(HttpStatusCode.NotFound,(await b.PostAsJsonAsync("dictation/insert",insertion)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await b.PostAsJsonAsync("dictation/wait",ticket)).StatusCode);
        (await a.PostAsJsonAsync("dictation/insert",insertion)).EnsureSuccessStatusCode();
        var transcript=await (await a.PostAsJsonAsync("dictation/wait",ticket)).Content.ReadFromJsonAsync<DictationInsert>();
        Assert.Equal(insertion,transcript);
        Assert.Equal(HttpStatusCode.NotFound,(await a.PostAsJsonAsync("dictation/insert",insertion)).StatusCode);
        Assert.Empty((await a.GetFromJsonAsync<ChatSummary[]>("chats"))!);
        Assert.Equal(HttpStatusCode.NotFound,(await a.GetAsync("repos/two/changes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await b.PostAsJsonAsync("workspaces",new RootRegistration(Root))).StatusCode);
        var chat=await (await a.PostAsJsonAsync("chats",new ChatContent("","",[new("one","turn","Example")]))).Content.ReadFromJsonAsync<ChatSummary>();
        Assert.Empty((await b.GetFromJsonAsync<ChatSummary[]>("chats"))!);
        Assert.Equal(HttpStatusCode.NotFound,(await b.GetAsync("chats/"+chat!.Id)).StatusCode);
        var draft=await (await a.PostAsJsonAsync("repos/one/proposals",new Draft("docs/new.md","# Draft"))).Content.ReadFromJsonAsync<Review>();
        var url="repos/one/proposals/"+draft!.Id+"/apply";
        var approval=new Approval(draft.Digest,Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound,(await b.PostAsJsonAsync(url,approval)).StatusCode);
        Assert.False(File.Exists(Path.Combine(Root,"docs","new.md")));
        (await a.PostAsJsonAsync(url,approval)).EnsureSuccessStatusCode();
        var result=await a.PostAsJsonAsync("repos/one/chat/stream",new Prompt("Edit docs/new.md",[],[]));
        Assert.Equal("application/x-ndjson",result.Content.Headers.ContentType!.MediaType);
        Assert.Contains("editDocumentId",await result.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound,(await a.PostAsync("repos/two/scans",null)).StatusCode);
    }
}
