using Assistant;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var publicUrl = builder.Configuration["CodeAssistant:Origin"];
var origin = Site.ValidateOrigin(publicUrl ?? Site.Origin);
var remote = !origin.IsLoopback;
var iis = System.Diagnostics.Process.GetCurrentProcess().ProcessName is "w3wp" or "iisexpress";
var dual = builder.Configuration.GetValue("CodeAssistant:AlsoListenLocalhost",false);
if (dual && (!remote || iis || origin.Port == Site.Port))
    throw new InvalidOperationException("Dual Kestrel requires a network origin on a separate port.");
var configuredFile = builder.Configuration["CodeAssistant:SettingsFile"];
if ((remote || iis) && (configuredFile == null || !Path.IsPathFullyQualified(configuredFile)))
    throw new InvalidOperationException("Configure a private absolute SettingsFile for network or IIS hosting.");
var file = configuredFile ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "CodeAssistant", "settings.json");
// A private development opt-in must never travel with a published site or a remote configuration.
if (!remote && !iis && configuredFile == null &&
    Environment.GetEnvironmentVariable("CodeAssistant__AllowBrowserInference") == null)
{
    var local = Path.Combine(Path.GetDirectoryName(file)!, "personal.json");
    if (File.Exists(local))
    {
        using var policy = JsonDocument.Parse(File.ReadAllText(local));
        builder.Configuration["CodeAssistant:AllowBrowserInference"] =
            policy.RootElement.GetProperty("CodeAssistant").GetProperty("AllowBrowserInference").GetBoolean().ToString();
    }
}
var identity = WindowsIdentity.GetCurrent().User!.Value;
if (!File.Exists(file) && configuredFile == null)
{
    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    using var stream = File.Open(file,FileMode.CreateNew);
    JsonSerializer.Serialize(stream,new Settings(identity,[]));
}
var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(file))!;
if ((!iis && !remote && settings.Owner != identity) || !new SecurityIdentifier(settings.Owner).IsAccountSid()
    || settings.Repositories.Any(r => !Guid.TryParseExact(r.Id, "N", out _))
    || settings.Repositories.DistinctBy(r => r.Id).Count() != settings.Repositories.Length)
    throw new InvalidOperationException("Invalid private workspace settings.");
var otherFiles=builder.Configuration.GetSection("CodeAssistant:AdditionalSettingsFiles").Get<string[]>() ?? [];
var registerRoots=builder.Configuration.GetValue("CodeAssistant:AllowRootRegistration",!remote && !iis);
if ((remote || iis || otherFiles.Length!=0) && registerRoots)
    throw new InvalidOperationException("Root registration is limited to personal loopback hosting.");
if (otherFiles.Length!=0 && configuredFile==null)
    throw new InvalidOperationException("Shared hosting requires explicit private settings files.");
List<AccountSettings> additional=[];
foreach (var path in otherFiles)
{
    if (!Path.IsPathFullyQualified(path)) throw new InvalidOperationException("An absolute private settings path is required.");
    var account=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path))!;
    if (!new SecurityIdentifier(account.Owner).IsAccountSid() || account.Owner==settings.Owner ||
        additional.Any(a=>a.Settings.Owner==account.Owner) ||
        account.Repositories.Any(r=>!Guid.TryParseExact(r.Id,"N",out _)) ||
        account.Repositories.DistinctBy(r=>r.Id).Count()!=account.Repositories.Length)
        throw new InvalidOperationException("Invalid additional account settings.");
    additional.Add(new(account,path));
}
if (remote || iis || additional.Count>0)
{
    var accounts=additional.Append(new(settings,file)).ToArray();
    foreach (var account in accounts)
    {
        var directory=Path.GetDirectoryName(account.File!)!;
        if (Site.Inside(directory,builder.Environment.ContentRootPath) ||
            accounts.SelectMany(a=>a.Settings.Repositories).Any(r=>Site.Inside(directory,r.Root)))
            throw new InvalidOperationException("Private settings, keys and indexes must be outside the site and all granted folders.");
    }
}
if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists() ||
    !string.IsNullOrEmpty(builder.Configuration["HTTP_PORTS"]) ||
    !string.IsNullOrEmpty(builder.Configuration["HTTPS_PORTS"]) ||
    builder.Configuration["urls"] is string urls && urls != origin.GetLeftPart(UriPartial.Authority) && !iis)
    throw new InvalidOperationException("Use the single configured HTTPS origin.");
builder.WebHost.ConfigureKestrel(options =>
{
    options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
    options.Limits.MaxRequestBodySize = 524288;
    if (!remote) options.ListenLocalhost(origin.Port, endpoint => endpoint.UseHttps());
    else if (!iis)
    {
        var thumbprint = builder.Configuration["CodeAssistant:CertificateThumbprint"];
        if (string.IsNullOrWhiteSpace(thumbprint)) throw new InvalidOperationException("Missing HTTPS certificate thumbprint.");
        using var store = new System.Security.Cryptography.X509Certificates.X509Store("My",
            System.Security.Cryptography.X509Certificates.StoreLocation.LocalMachine);
        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadOnly);
        var certificate = store.Certificates.Find(System.Security.Cryptography.X509Certificates.X509FindType.FindByThumbprint,
            thumbprint,true).OfType<System.Security.Cryptography.X509Certificates.X509Certificate2>().Single();
        if (!certificate.HasPrivateKey || !certificate.MatchesHostname(origin.Host, allowCommonName:false))
            throw new InvalidOperationException("The network certificate needs a private key and matching DNS SAN.");
        options.ListenAnyIP(origin.Port, endpoint => endpoint.UseHttps(certificate));
        if (dual) options.ListenLocalhost(Site.Port, endpoint => endpoint.UseHttps());
    }
});
builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
builder.Services.Configure<IISServerOptions>(o=>o.MaxRequestBodySize=524288);
if (iis || remote)
{
    var keys=Path.Combine(Path.GetDirectoryName(file)!,"keys");
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys)).ProtectKeysWithDpapi();
}
Site.Register(builder.Services, settings, TimeProvider.System, file,registerRoots,additional);
var app = builder.Build();
Site.Map(app);
app.Run();

public static class Site
{
    public static readonly int Port = Environment.GetEnvironmentVariable("CODEASSISTANT_PORT") switch
    {
        null => 7143,
        string port when int.TryParse(port, out var number) && number is >= 1024 and <= 65535 => number,
        _ => throw new InvalidOperationException("Invalid loopback port.")
    };
    public static string Origin => $"https://localhost:{Port}";

    internal static bool Inside(string directory,string root)
    {
        var relative=Path.GetRelativePath(root,directory);
        return !Path.IsPathRooted(relative) && relative!=".." &&
            !relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal);
    }

    public static Uri ValidateOrigin(string value)
    {
        if (!Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
            uri.HostNameType != UriHostNameType.Dns || uri.UserInfo != "" ||
            !string.Equals(value.TrimEnd('/'),uri.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Specify one HTTPS DNS origin without paths or credentials.");
        return uri;
    }

    public static void Register(IServiceCollection services, Settings settings, TimeProvider clock, string? settingsFile = null, bool registerRoots = true,
        IEnumerable<AccountSettings>? additional=null)
    {
        var owners=new[] {new AccountSettings(settings,settingsFile)}.Concat(additional??[]).ToArray();
        if (registerRoots && owners.Length>1) throw new InvalidOperationException("Shared roots require explicit grants.");
        services.AddHttpContextAccessor();
        services.AddDataProtection().SetApplicationName("CodeAssistant.Local");
        services.AddSingleton(sp=>new Accounts(owners,clock,registerRoots,sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<IWebHostEnvironment>().ContentRootPath,sp.GetRequiredService<IDataProtectionProvider>()));
        services.AddScoped(sp=>sp.GetRequiredService<Accounts>().For(Owner(
            sp.GetRequiredService<IHttpContextAccessor>().HttpContext!)));
        services.AddScoped(sp=>sp.GetRequiredService<Account>().Workspace);
        services.AddScoped(sp=>sp.GetRequiredService<Account>().Models);
        services.AddScoped(sp=>sp.GetRequiredService<Account>().Chats);
        services.AddScoped(sp=>sp.GetRequiredService<Account>().Search);
        services.AddRazorPages();
        services.ConfigureHttpJsonOptions(o =>
            o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF";
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
        });
        services.AddAuthorization(o => o.FallbackPolicy =
            new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    }

    public static string Owner(HttpContext c) => c.User.FindFirst(System.Security.Claims.ClaimTypes.PrimarySid)?.Value
            ?? (OperatingSystem.IsWindows() && c.User.Identity is WindowsIdentity w ? w.User?.Value : null) ?? "";

    public static bool AcceptRequest(HttpContext c, Uri site, Uri? local)
    {
        if (local != null)
        {
            if (c.Connection.LocalPort == local.Port)
            {
                if (c.Connection.RemoteIpAddress is not {} peer || !System.Net.IPAddress.IsLoopback(peer)) return false;
                site = local;
            }
            else if (c.Connection.LocalPort != site.Port) return false;
        }
        return c.Request.IsHttps && string.Equals(c.Request.Host.Value,site.Authority,StringComparison.OrdinalIgnoreCase)
            && (!c.Request.Headers.TryGetValue("Origin", out var origin) || origin.ToString() == site.GetLeftPart(UriPartial.Authority));
    }

    public static void Map(WebApplication app)
    {
        var site = ValidateOrigin(app.Configuration["CodeAssistant:Origin"] ?? Origin);
        var local = app.Configuration.GetValue("CodeAssistant:AlsoListenLocalhost",false) ? ValidateOrigin(Origin) : null;
        app.Use(async (c, next) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self'; base-uri 'none'; frame-ancestors 'none'; object-src 'none'";
            c.Response.Headers.XContentTypeOptions = "nosniff";
            if (!AcceptRequest(c,site,local))
            {
                c.Response.StatusCode = 403;
                return;
            }
            try { await next(); }
            catch (Microsoft.Data.Sqlite.SqliteException) when (!c.Response.HasStarted) { c.Response.StatusCode=503; }
            catch (Failure e) when (!c.Response.HasStarted) { c.Response.StatusCode = e.Status; }
            catch (AntiforgeryValidationException) { c.Response.StatusCode = 400; }
            catch (Exception e) when (!c.Response.HasStarted && e is IOException or UnauthorizedAccessException) { c.Response.StatusCode = 409; }
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (c, next) =>
        {
            if (!c.RequestServices.GetRequiredService<Workspace>().Allowed(Owner(c)))
            {
                c.Response.StatusCode = 403;
                return;
            }
            if (!HttpMethods.IsGet(c.Request.Method) && !HttpMethods.IsHead(c.Request.Method))
                await c.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(c);
            await next();
        });
        app.UseStaticFiles();
        app.MapRazorPages();
        var api = app.MapGroup("/api/v1");
        api.MapPost("/dictation/start", (Account account) => account.Dictation.Start());
        api.MapPost("/dictation/wait", (Account account,DictationKey key,CancellationToken t) =>
            account.Dictation.Wait(key.Id,t));
        api.MapPost("/dictation/insert", (Account account,DictationInsert input) => account.Dictation.Insert(input));
        api.MapGet("/models", (ModelRegistry models, Account account, CancellationToken t) =>
            models.Inventory(account.Chat,false,t));
        api.MapPost("/models/validate", (ModelRegistry models, Account account, CancellationToken t) =>
            models.Inventory(account.Chat,true,t));
        api.MapPut("/models/defaults", (ModelRegistry models, Selection selection) => models.Save(selection));
        api.MapPost("/models/load", (Account account, Selection selection, CancellationToken t) => account.Chat.Load(selection,t));
        api.MapPost("/models/unload", (Account account) => account.Chat.Release());
        app.MapGet("/speech/{**asset}", (string asset, ModelRegistry models) => models.PublicFile("speech",asset));
        app.MapGet("/browser/{**asset}", (string asset, ModelRegistry models) => models.PublicFile("browser",asset));
        api.MapGet("/workspaces", (Workspace w, HttpContext c, IAntiforgery csrf) =>
            new { repositories = w.List(Owner(c)), w.CanRegister, overview=true, csrf = csrf.GetAndStoreTokens(c).RequestToken });
        api.MapPost("/workspaces", (Workspace w, HttpContext c, RootRegistration input, CancellationToken t) =>
            w.Register(Owner(c),input,t));
        api.MapPost("/workspaces/match", (Workspace w, HttpContext c, string[] folders) =>
            folders.Length == 1 ? w.EditorAccess(Owner(c),folders[0]) : throw new Failure(400));
        var chats = api.MapGroup("/chats");
        chats.MapGet("/", (ChatStore store, HttpContext c, CancellationToken t) => store.List(Owner(c), t));
        chats.MapGet("/{key:guid}", (ChatStore store, HttpContext c, Guid key) => store.Get(Owner(c), key));
        chats.MapPost("/", (ChatStore store, HttpContext c, ChatContent content, CancellationToken t) =>
            store.Save(Owner(c), null, content, t));
        chats.MapPut("/{key:guid}", (ChatStore store, HttpContext c, Guid key, ChatContent content, CancellationToken t) =>
            store.Save(Owner(c), key, content, t));
        chats.MapPatch("/{key:guid}", (ChatStore store, HttpContext c, Guid key, RenameChat change, CancellationToken t) =>
            store.Rename(Owner(c), key, change, t));
        chats.MapDelete("/{key:guid}", (ChatStore store, HttpContext c, Guid key, int revision) =>
            store.Remove(Owner(c), key, revision));
        var repos = api.MapGroup("/repos/{id}");
        repos.MapGet("/changes", async (Workspace w,HttpContext c,string id,Guid? after,CancellationToken t) =>
            new {cursor=await w.Changes(Owner(c),id,after,t)});
        repos.MapGet("/context", (Workspace w, HttpContext c, string id) => w.Context(Owner(c),id));
        repos.MapPost("/scans", (RepositorySearch search, Workspace w, HttpContext c, string id) =>
            LiveResponse.Send(c,w,id,(user,publish,t)=>Task.FromResult(search.Scan(user,id,t,
                (completed,total)=>publish(new {completed,total})))));
        repos.MapDelete("/index",(Account account,HttpContext c,string id,CancellationToken t)=>{
            account.Search.Clear(Owner(c),id,t);
            account.Chat.ClearSummaries();
        });
        repos.MapPost("/overview/stream",(Account account, Workspace w,HttpContext c,string id,OverviewRequest request) =>
            LiveResponse.Send(c,w,id,(user,publish,t)=>account.Chat.Overview(user,id,request,t,
                text=>publish(new {partial=text}))));
        repos.MapPost("/chat/stream",(Account account, Workspace w, HttpContext c, string id, Prompt prompt) =>
            LiveResponse.Send(c,w,id,(user,publish,t)=>account.Chat.Ask(user,id,prompt,t,text=>publish(new {partial=text}))));
        repos.MapPost("/search", (RepositorySearch search, HttpContext c, string id, SearchQuery query, CancellationToken t) =>
            search.Find(Owner(c),id,query.Text,t));
        repos.MapGet("/documentation", (Workspace w, HttpContext c, string id, CancellationToken t) =>
            w.Documentation(Owner(c), id, t));
        repos.MapGet("/documentation/{file}", (Workspace w, HttpContext c, string id, string file, CancellationToken t) =>
            w.OpenDocument(Owner(c),id,file,t));
        repos.MapGet("/markdown/{file}", (Workspace w, HttpContext c, string id, string file, CancellationToken t) =>
            w.OpenMarkdown(Owner(c),id,file,t));
        repos.MapPost("/documentation", (Account account, HttpContext c, string id, DraftRequest request, CancellationToken t) =>
            account.Chat.Compose(Owner(c), id, request, t));
        repos.MapPost("/documentation/{file}", (Account account, HttpContext c, string id, string file,
            DraftRequest? request, CancellationToken t) => account.Chat.Document(Owner(c), id, file, request, t));
        repos.MapPost("/chat", (Account account, HttpContext c, string id, Prompt prompt, CancellationToken t) =>
            account.Chat.Ask(Owner(c), id, prompt, t));
        repos.MapGet("/tree", (Workspace w, HttpContext c, string id, CancellationToken t) => w.Tree(Owner(c), id, t));
        repos.MapGet("/files/{file}/relationships", (RepositorySearch search,HttpContext c,string id,string file,
            string version,CancellationToken t) => search.Related(Owner(c),id,file,version,t));
        repos.MapGet("/files/{file}", (Workspace w, HttpContext c, string id, string file, CancellationToken t) =>
            w.Read(Owner(c), id, file, t));
        repos.MapPost("/proposals", (Workspace w, HttpContext c, string id, Draft draft, CancellationToken t) =>
            w.Preview(Owner(c), id, draft, t));
        repos.MapDelete("/proposals/{key:guid}", (Workspace w, HttpContext c, string id, Guid key) =>
            w.Discard(Owner(c), id, key));
        repos.MapPost("/proposals/{key:guid}/apply", (Workspace w, HttpContext c, string id, Guid key,
            Approval approval, CancellationToken t) => w.Apply(Owner(c), id, key, approval, t));
    }
}

public record SearchQuery(string Text);
