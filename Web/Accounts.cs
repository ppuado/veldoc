using Assistant;
using Microsoft.AspNetCore.DataProtection;

// No untrusted request can create an account or choose a settings file.
public sealed record Account(Workspace Workspace,ModelRegistry Models,ChatStore Chats,
    RepositorySearch Search,LocalChat Chat)
{
    public DictationInbox Dictation { get; }=new();
}
public sealed record AccountSettings(Settings Settings,string? File);

public sealed class Accounts : IDisposable
{
    readonly SemaphoreSlim cpu=new(1);
    readonly Dictionary<string,Account> bySid = new(StringComparer.Ordinal);
    public Accounts(IEnumerable<AccountSettings> owners,TimeProvider clock,bool registerRoots,
        IConfiguration configuration,string contentRoot,IDataProtectionProvider protection)
    {
        var templates=Path.Combine(contentRoot,".codeassistant","templates");
        var cipher=protection.CreateProtector("CodeAssistant.Index.v1");
        foreach (var (settings,file) in owners)
        {
            var workspace=new Workspace(settings,clock,registerRoots ? file : null,
                Directory.Exists(templates) ? templates : null);
            var models=new ModelRegistry(configuration,contentRoot,settings,file);
            var storage=file==null ? null : new IndexStorage(Path.Combine(Path.GetDirectoryName(file)!,"indexes"),
                (key,data)=>cipher.CreateProtector(key).Protect(data),
                (key,data)=>cipher.CreateProtector(key).Unprotect(data));
            var search=new RepositorySearch(workspace,storage);
            bySid.Add(settings.Owner,new(workspace,models,new(workspace,protection),search,
                new LocalChat(workspace,models,search,cpu)));
        }
    }
    public Account For(string sid) => bySid.TryGetValue(sid,out var account) ? account : throw new Failure(403);
    public void Dispose()
    {
        foreach (var account in bySid.Values) account.Chat.Dispose();
    }
}
