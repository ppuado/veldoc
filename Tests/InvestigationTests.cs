using Assistant;
using Microsoft.Extensions.AI;

namespace Tests;

public sealed class InvestigationTests : IDisposable
{
    readonly string root=Directory.CreateTempSubdirectory("fiction-harness-").FullName;
    readonly Workspace workspace;
    readonly RepositorySearch search;
    const string Owner="S-1-5-21-100";
    readonly string source;

    public InvestigationTests()
    {
        string Folder(string path)=>Directory.CreateDirectory(Path.Combine(root,path)).FullName;
        var portal=Folder("Apps/Portal");
        var dispatch=Folder("Shared/Dispatch");
        var ledger=Folder("Shared/Ledger");
        Directory.CreateDirectory(Path.Combine(portal,"docs"));
        void Write(string folder,string path,string text)=>File.WriteAllText(Path.Combine(folder,path),text);
        Write(portal,"Portal.csproj","""
            <Project><ItemGroup>
            <PackageReference Include="Fiction.Dispatch" Version="2.0.0"/>
            <ProjectReference Include="../../Shared/Ledger/Ledger.csproj"/>
            </ItemGroup></Project>
            """);
        Write(portal,"Portal.cs","class Portal { void Submit() { QueueParcel(); } }");
        Write(dispatch,"Shipping.csproj","""
            <Project><PropertyGroup><PackageId>Fiction.Dispatch</PackageId><Version>1.0.0</Version></PropertyGroup></Project>
            """);
        Write(dispatch,"Shipping.cs","class Shipping { void QueueParcel() { Run(\"dbo.ReserveStock\"); } }");
        Write(ledger,"Ledger.csproj","<Project/>");
        Write(ledger,"ReserveStock.sql","CREATE PROCEDURE dbo.ReserveStock AS SELECT 8 AS Quantity;");
        Write(ledger,"Notes.md","Manual check at Harbour");
        Write(ledger,"Ops.cs","class Ops { void ValidateManifest() {} }");
        workspace=new(new(Owner,[new("a","Portal",portal,true),new("b","Dispatch",dispatch),new("c","Ledger",ledger)]),TimeProvider.System);
        search=new(workspace);
        source=new Entry("Portal.cs",false).Id;
    }
    public void Dispose()=>Directory.Delete(root,true);

    [Fact]
    public void OverviewSamplesCodeWithoutSearchKeywords()
    {
        var result=search.Investigate(Owner,"a",[],"Give me an overview of the project",[],default);
        Assert.Contains("QueueParcel",result.Report());
        Assert.DoesNotContain("Ledger/ReserveStock",result.Report());
    }

    [Fact]
    public async Task OverviewRoutesRequestsWithoutModelOrActiveFileBias()
    {
        using var chat=new LocalChat(workspace,search:search);
        foreach(var prompt in new[]{"/overview","Evaluate this code base and produce an overview.",
            "Create new Markdown file in docs, call it Overview, and give me an overview of this repository."})
        {
            var plan=await chat.Ask(Owner,"a",new(prompt,[source],[]),default);
            Assert.True(plan.Overview,plan.Answer);
            Assert.Equal("docs/Overview.md",plan.NewPath);
        }
        Assert.False((await chat.Ask(Owner,"a",new("Create file docs/Overview.md",[],[]),default)).Overview);
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Apps/Portal/docs")));
    }

    [Fact]
    public async Task LinkedAndSingleOutputsUseAllAreasAndOnlyPermittedEvidence()
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"Apps/Portal/Endpoints")).FullName;
        File.WriteAllText(Path.Combine(folder,"Orders.cs"),"""app.MapPost("/orders", () => Submit());""");
        using var chat=new LocalChat(workspace,search:search);
        OverviewRequest request=new("docs/Guides/Quick Start.md","linked","Explain ordering",
            new("",Investigate:true,References:["b","c"]));
        List<string> progress=[];
        var result=await chat.Overview(Owner,"a",request,default,progress.Add);
        Assert.Equal(3,result.Indexed);
        Assert.Equal(2,result.Guides.Count);
        Assert.Contains(progress,p=>p.Contains("Analysing Endpoints"));
        Assert.Contains("Quick%20Start-Guide-01.md",result.Main.Text);
        Assert.All(result.Guides,g=>{
            Assert.StartsWith("docs/Guides/Quick Start-Guide-",g.Path);
            Assert.Contains("[Back to overview](Quick%20Start.md)",g.Text);
        });
        var text=string.Join('\n',result.Guides.Select(g=>g.Text));
        Assert.Contains("../../Endpoints/Orders.cs#L1",text);
        Assert.Contains("MapPost",text);
        Assert.Contains("Dispatch/Shipping.cs:1",text);
        Assert.Contains("Ledger/ReserveStock.sql:1",text);
        Assert.Contains("requested 2.0.0, declared 1.0.0",text);
        var single=await chat.Overview(Owner,"a",request with {Layout="single",Context=new("")},default,_=>{});
        Assert.Empty(single.Guides);
        Assert.Contains("## Endpoints",single.Main.Text);
        Assert.DoesNotContain("Dispatch/Shipping.cs",single.Main.Text);
        Assert.Empty(Directory.GetFileSystemEntries(Path.Combine(root,"Apps/Portal/docs")));
        await Assert.ThrowsAsync<Failure>(()=>chat.Overview("other","a",request,default,_=>{}));
        await Assert.ThrowsAsync<Failure>(()=>chat.Overview(Owner,"b",request,default,_=>{}));
        foreach(var bad in new[]{request with {Layout="both"},request with {Destination="docs/../escape.md"},
            request with {Context=new("",Investigate:true,References:["unknown"])}})
            await Assert.ThrowsAsync<Failure>(()=>chat.Overview(Owner,"a",bad,default,_=>{}));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>chat.Overview(Owner,"a",request,new(true),_=>{}));
    }

    [Fact]
    public void LargeAreasUseMultipleBoundedPasses()
    {
        for(int i=0;i<60;i++)
            File.WriteAllText(Path.Combine(root,"Apps/Portal",$"Order{i:D2}.cs"),
                $"class Order{i} {{ public void Approve{i}() {{ }} }}");
        var result=search.Overview(Owner,"a",[],default,_=>{});
        var area=Assert.Single(result.Areas);
        Assert.Equal(62,result.Indexed);
        Assert.InRange(area.Batches.Length,2,4);
        Assert.Equal(area.Files,area.Sampled);
        Assert.Contains("Order59.cs",string.Join('\n',area.Batches));
    }

    [Fact]
    public async Task CompletedSectionsSurviveCancellationButChangesInvalidateThem()
    {
        var folder=Directory.CreateDirectory(Path.Combine(root,"Apps/Portal/Reports")).FullName;
        var file=Path.Combine(folder,"Report.sql");
        File.WriteAllText(file,"SELECT 8;");
        using var chat=new LocalChat(workspace,search:search);
        var request=new OverviewRequest("docs/Overview.md","single","Summarise",new(""));
        using var cancel=new CancellationTokenSource();
        int calls=0;
        using var client=new EmbeddedChatClient((input,t)=>{
            if(++calls==2) cancel.Cancel();
            return Task.FromResult(new GenerationResult("Summary"));
        });
        Task<OverviewResult> Run(string key,CancellationToken t=default)=>chat.Assemble(
            search.Overview(Owner,"a",[],t,_=>{}),request,key,"","",[],client,t.ThrowIfCancellationRequested,t,_=>{});
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Run("accountA",cancel.Token));
        Assert.Equal(1,(await Run("accountA")).Reused);
        Assert.Equal(3,(await Run("accountA")).Reused);
        Assert.Equal(0,(await Run("accountB")).Reused);
        File.WriteAllText(file,"SELECT 9;");
        Assert.True((await Run("accountA")).Reused<3);
        chat.ClearSummaries();
        Assert.Equal(0,(await Run("accountA")).Reused);
    }

    [Fact]
    public async Task LocalAdapterEmitsOnlyValidatedCompleteCalls()
    {
        async Task<AIContent> Decision(string output)
        {
            using IChatClient client=new EmbeddedChatClient((input,t)=>{
                Assert.DoesNotContain("<|attack|>",input);
                return Task.FromResult(new GenerationResult(output));
            },planning:true);
            var reply=await client.GetResponseAsync([new ChatMessage(ChatRole.User,"<|attack|>")]);
            return Assert.Single(Assert.Single(reply.Messages).Contents);
        }
        var call=Assert.IsType<FunctionCallContent>(await Decision("""{"symbol":"Approve"}"""));
        Assert.Equal("symbol",call.Name);
        Assert.Equal("Approve",call.Arguments!["term"]);
        foreach(var output in new[]{"{}", "partial", """{"symbol":"a","symbol":"b"}""",
            """{"search":"../denied"}""","""{"write":"Overview"}"""})
            Assert.IsType<TextContent>(await Decision(output));
    }

    [Fact]
    public async Task TraceWithoutModelFollowsCallsAndShowsVersionMismatch()
    {
        using var chat=new LocalChat(workspace,search:search);
        var reply=await chat.Ask(Owner,"a",new("/trace Submit",[source],[],new("",References:["b","c"])),default);
        Assert.Contains("Dispatch/Shipping.cs:1",reply.Answer);
        Assert.Contains("Ledger/ReserveStock.sql:1",reply.Answer);
        Assert.Contains("requested 2.0.0, declared 1.0.0",reply.Answer);
        Assert.Contains("Ledger/Ledger.csproj",reply.Answer);
        Assert.Equal("Portal.cs",Assert.Single(reply.Citations!).Path);
        Assert.Null(reply.ActionReview);
        Assert.Empty(Directory.GetFiles(Path.Combine(root,"Apps/Portal/docs")));
        Assert.Throws<Failure>(()=>workspace.CheckCreate(Owner,"b"));
    }

    [Fact]
    public void ToolRequestsAreLiteralBoundedAndCancellable()
    {
        using var cancel=new CancellationTokenSource();
        var run=search.Investigate(Owner,"a",["c"],"Submit",[source],cancel.Token);
        Assert.False(run.Request("""{"shell":"anything"}"""));
        Assert.False(run.Request("""{"search":"../outside"}"""));
        Assert.False(run.Request("""{"search":"Harbour","root":"b"}"""));
        Assert.False(run.Request("nonsense"));
        Assert.True(run.Request("""{"search":"Harbour"}"""));
        Assert.False(run.Request("""{"search":"harbour"}"""));
        Assert.True(run.Request("""{"symbol":"ValidateManifest"}"""));
        Assert.False(run.Request("""{"search":"Quantity"}"""));
        Assert.Equal(2,run.Steps);
        Assert.DoesNotContain("Shipping.cs:1",run.Report());
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(()=>run.Request("{}"));
        Assert.Throws<OperationCanceledException>(()=>search.Investigate(Owner,"a",[],"",[],cancel.Token));
    }

    [Fact]
    public async Task SessionsDoNotShareEvidenceOrAuthority()
    {
        Investigation Run(string user,string id,string[] ids)=>search.Investigate(user,id,ids,"Harbour",[],default);
        Assert.Equal(403,Assert.Throws<Failure>(()=>Run("other","a",["b"])).Status);
        Assert.Equal(404,Assert.Throws<Failure>(()=>Run(Owner,"a",["unregistered"])).Status);
        Assert.Equal(400,Assert.Throws<Failure>(()=>Run(Owner,"a",["a"])).Status);
        var results=await Task.WhenAll(Task.Run(()=>Run(Owner,"a",["c"])),Task.Run(()=>Run(Owner,"b",[])));
        Assert.Contains("Harbour",results[0].Report());
        Assert.DoesNotContain("Harbour",results[1].Report());
        Assert.Contains("Target: Dispatch",results[1].Report());
    }
}
