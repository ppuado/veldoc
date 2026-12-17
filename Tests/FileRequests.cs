using Assistant;
using System.Text;

namespace Tests;

public sealed class FileRequestTests : IDisposable
{
    const string User="fiction";
    readonly string root=Directory.CreateTempSubdirectory("assistant-files-").FullName;
    readonly Workspace workspace;
    readonly LocalChat chat;

    public FileRequestTests()
    {
        Directory.CreateDirectory(Path.Combine(root,"docs"));
        File.WriteAllText(Path.Combine(root,"Report.sql"),"SELECT 1");
        workspace=new Workspace(new Settings(User,[new("a","Sample",root,true,true),new("b","Read only",root),
            new("c","Create only",root,true)]),TimeProvider.System);
        chat=new LocalChat(workspace);
    }

    Task<Reply> Ask(string text,string id="a")=>chat.Ask(User,id,new Prompt(text,[],[]),default);
    Receipt Apply(Review review,string? confirm=null)=>workspace.Apply(User,"a",review.Id,new(review.Digest,Guid.NewGuid(),confirm),default);
    static void Denied(int status,Action call)=>Assert.Equal(status,Assert.Throws<Failure>(call).Status);

    [Theory]
    [InlineData("Create a folder for me under the Docs folder called Guides.")]
    [InlineData("Could you please make a new directory named Guides in docs?")]
    [InlineData(@"Create folder docs\Guides")]
    [InlineData("mkdir docs/Guides")]
    public async Task FolderIsNeverAnMdDraft(string prompt)
    {
        var answer=await Ask(prompt);
        Assert.False(answer.SingleDraft);
        var review=Assert.IsType<Review>(answer.ActionReview);
        Assert.Equal("folder",review.Operation);
        Assert.Equal("docs/Guides",review.Path);
        var folder=Path.Combine(root,review.Path);
        Assert.False(Directory.Exists(folder));
        Denied(404,()=>workspace.Apply(User,"c",review.Id,new(review.Digest,Guid.NewGuid()),default));
        Denied(403,()=>workspace.Apply("other","a",review.Id,new(review.Digest,Guid.NewGuid()),default));
        Apply(review);
        Assert.Empty(Directory.GetFileSystemEntries(folder));
        Assert.Null((await Ask(prompt)).ActionReview);
    }

    [Fact]
    public async Task NamedFolderAndMarkdownWithSpacesWorkEndToEnd()
    {
        var folder=await Ask("Please create a folder called User Guides under the Docs folder");
        Assert.Equal("docs/User Guides",folder.ActionReview?.Path);
        Apply(folder.ActionReview!);
        var draft=await Ask("Create file docs/User Guides/First Steps.md");
        Assert.Equal("docs/User Guides/First Steps.md",draft.NewPath);
        Apply(workspace.Preview(User,"a",new(draft.NewPath!,"# Welcome"),default));
        var opened=await Ask("Open the file at the path docs/User Guides/First Steps.md");
        Assert.Equal(draft.NewPath,opened.OpenFile?.Path);
        Assert.Null((await Ask("Move docs/User Guides/First Steps.md to docs/Old.md and then delete docs/Old.md")).ActionReview);
    }

    [Fact]
    public async Task AskForMissingNamesAndRespectGrants()
    {
        var reply=await Ask("Create a folder for me under the docs folder.");
        Assert.Equal("Create folder docs/",reply.Suggestion);
        Assert.Equal("Create file docs/",(await Ask("Create a file for me under the docs folder")).Suggestion);
        Assert.False(reply.SingleDraft);
        Assert.Null(reply.ActionReview);
        Assert.Null((await Ask("Create folder docs/Foo","b")).ActionReview);
        Assert.Null((await Ask("Create file docs/Foo.md","b")).NewPath);
        Assert.Null((await Ask("Create file docs/Foo.ps1")).NewPath);
        Assert.Equal("Report.sql",(await Ask(@"Open the file at Report.sql")).OpenFile?.Path);
        Assert.Null((await Ask(@"Open ..\Report.sql")).OpenFile);
        Assert.Null((await Ask("Delete Report.sql")).ActionReview);
        Assert.Null((await Ask("Delete the docs folder")).ActionReview);
        Assert.Null((await Ask("Move Report.sql to docs/B.md")).ActionReview);
    }

    [Theory]
    [InlineData("docs/../outside")]
    [InlineData("docs/chats/hidden")]
    [InlineData("docs/aux.txt")]
    [InlineData("docs//A")]
    [InlineData("docs/CON")]
    [InlineData("docs/CON .md")]
    [InlineData("docs/x.")]
    [InlineData("docs/source:stream")]
    [InlineData(@"docs/a\b")]
    [InlineData("docs/.codeassistant")]
    [InlineData(@"C:\docs\folder")]
    [InlineData("docs/bin")]
    [InlineData("docs/a/b/c/d/e/f/g/h/i/j")]
    public void UnsafeDestinationsRejected(string path)
    {
        Denied(400,()=>workspace.PreviewFolder(User,"a",path,default));
        Denied(400,()=>workspace.Preview(User,"a",new(path+"/Readme.md","Text"),default));
    }

    [Fact]
    public async Task NestedCreateMoveAndRecoverableRemoval()
    {
        var create=await Ask("Create a file named Setup.md under docs/Guides");
        Assert.Equal("docs/Guides/Setup.md",create.NewPath);
        var source=new Entry("Report.sql",false);
        var link=new DocumentTarget(source.Id,source.Path,"docs/Setup.md",false).Link;
        var write=workspace.Preview(User,"a",new(create.NewPath!,"\uFEFF"+link+"\r\n# Setup"),default);
        Assert.Equal(["docs/Guides"],write.Folders!);
        Assert.False(Directory.Exists(Path.Combine(root,"docs","Guides")));
        Apply(write);
        string first=Path.Combine(root,write.Path);
        Assert.Contains("../../Report.sql",File.ReadAllText(first));
        Assert.Equal(write.Path,workspace.OpenDocument(User,"a",source.Id,default).Target.Destination);
        var move=(await Ask("Move docs/Guides/Setup.md to docs/Manual/Tools/Intro.md")).ActionReview!;
        Assert.Equal(["docs/Manual","docs/Manual/Tools"],move.Folders!);
        Assert.True(File.Exists(first));
        Assert.Contains("../../../Report.sql",move.Text);
        Assert.Null((await Ask("Move Setup.md to docs/Else.md","c")).ActionReview);
        Apply(move);
        string second=Path.Combine(root,move.Path);
        Assert.False(File.Exists(first));
        Assert.Equal(Encoding.UTF8.GetBytes(move.Text),File.ReadAllBytes(second));
        var entry=(await Ask(@"Open docs\Manual\Tools\Intro.md")).OpenFile!;
        Assert.Equal("linked",workspace.OpenMarkdown(User,"a",entry.Id,default).Match);
        var trash=(await Ask("Delete "+entry.Path)).ActionReview!;
        Assert.StartsWith(".codeassistant/trash/",trash.Path);
        Assert.Null((await Ask("Delete "+entry.Path,"c")).ActionReview);
        Denied(400,()=>Apply(trash));
        Denied(400,()=>Apply(trash,"wrong"));
        Assert.True(File.Exists(second));
        Apply(trash,entry.Path);
        Assert.False(File.Exists(second));
        Assert.Equal(Encoding.UTF8.GetBytes(move.Text),File.ReadAllBytes(Path.Combine(root,trash.Path)));
        Assert.DoesNotContain(workspace.Tree(User,"a",default).entries,e=>e.Path.Contains("Intro.md"));
    }

    [Fact]
    public async Task ConflictsNeverReplaceAnExistingFileOrAdoptAChangedParent()
    {
        var file=Path.Combine(root,"docs","Test.md");
        File.WriteAllText(file,"text");
        var review=(await Ask("Rename docs/Test.md to Draft.md")).ActionReview!;
        File.WriteAllText(file,"concurrent edit");
        Denied(409,()=>Apply(review));
        review=(await Ask("Move docs/Test.md to docs/Next/More/Test.md")).ActionReview!;
        Directory.CreateDirectory(Path.Combine(root,"docs","Next"));
        Denied(409,()=>Apply(review));
        review=(await Ask("Rename docs/Test.md to Draft.md")).ActionReview!;
        File.WriteAllText(Path.Combine(root,review.Path),"other writer");
        Denied(409,()=>Apply(review));
        Assert.Equal("other writer",File.ReadAllText(Path.Combine(root,review.Path)));
        Assert.Equal("concurrent edit",File.ReadAllText(file));
        var trash=(await Ask("Delete Test.md")).ActionReview!;
        File.WriteAllText(file,"last edit");
        Denied(409,()=>Apply(trash,trash.From));
        Assert.False(Directory.Exists(Path.Combine(root,".codeassistant")));
    }

    public void Dispose()
    {
        chat.Dispose();
        Directory.Delete(root,true);
    }
}
