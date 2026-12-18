# CodeAssistant on Windows IIS

## Rehearse locally

Run these commands from the repository root with the .NET 10 SDK. The standard application needs no extension, Node or model for this test.

```powershell
dotnet restore CodeAssistant.slnx
dotnet publish Web -c Release --no-restore -o Web\obj\IIS -v quiet
.\scripts\Test-IISExpress.ps1
```

The test requires 64-bit IIS Express, its ASP.NET Core V2 module, and its trusted localhost HTTPS binding on 44364. It creates a temporary server configuration and fictional checkout, checks anonymous rejection, Windows sign-in and the exact grant, then reviews and applies one document. It restarts that test host and verifies protected history and incremental index reuse. The temporary folder is printed at startup. No global IIS configuration is changed.

## Prepare a dedicated site

1. Use full IIS with Windows Authentication and the .NET 10 Hosting Bundle. Use a dedicated x64 application pool, **No Managed Code**, one worker process, **Load User Profile** enabled and a fixed low-privilege identity. Keep the identity stable for Windows DPAPI. Configure recycling without overlapping workers. Use a dedicated HTTPS site at the root of a DNS name with a trusted certificate. Disable anonymous authentication, enable Windows Authentication and restrict access to the intended Windows users. Keep Windows authentication enabled through any front end. The application ignores forwarded user names.
2. Deploy the contents of the publish directory above to a clean site directory. Preserve the SDK-generated in-process `web.config`, `wwwroot`, and `.codeassistant` templates and system context. Keep request-body tracing, standard output logging and verbose failure pages off. Streaming needs unbuffered responses.
3. Copy [the production configuration](../config/appsettings.Production.example.json) into the published site's `appsettings.Production.json`. Set `AllowedHosts` to the actual DNS name and `CodeAssistant.Origin` to the corresponding HTTPS origin including any nonstandard port. Use an absolute `AssetRoot` outside the web root. Keep `AllowRootRegistration` false. Each account needs an explicit private settings file. The first goes in `SettingsFile`. Put the other absolute paths in `AdditionalSettingsFiles`. Leave the array empty for one account. Set `AllowBrowserInference` only if browser model access is intended for every authorised account.
4. Create the private settings directory outside the published site and every granted checkout. Create each account file from [settings.example.json](../config/settings.example.json). As the intended user, obtain the SID with `[Security.Principal.WindowsIdentity]::GetCurrent().User.Value`. Use a stable unique root ID from `[guid]::NewGuid().ToString('N')`. This example uses fictional values.

```json
{
  "Owner": "S-1-5-21-123456789-234567890-345678901-1001",
  "Repositories": [
    {
      "Id": "0123456789abcdef0123456789abcdef",
      "Name": "Inventory",
      "Root": "<absolute path to Inventory>",
      "CreateDocs": true,
      "UpdateDocs": false
    }
  ]
}
```

5. Give the pool identity Read and Execute on the site and Read on assets, settings files and approved checkout contents. Give it Modify on private state directories for model preferences, `indexes` and the primary `keys` folder. Model preferences are created next to the account file. Protect the settings files from replacement and restrict private state to the pool and administrators. Pre-create `.codeassistant\context\chats` per root with Modify for history. Grant writes under `docs` only for approved roots. Pre-create that folder to avoid granting directory creation on the checkout. A read-only docs grant has both booleans false. Updating requires both true. A shared working tree exposes saved documents to everyone with filesystem access.
6. Start the site and open it from an authorised browser. The authenticated user's SID controls all API grants. The pool identity controls physical access. Changing the settings files requires a recycle. Windows sign-in, settings and root IDs must stay stable for saved chats. Back up the DPAPI-protected keys and state securely. Changing pool identity or machine can invalidate the key ring. Pending proposals and loaded models are transient. Each account can hold one resident CPU model and the process serialises CPU inference. Confirm available memory before admitting many accounts.

## Validate two sign-ins

Use two separate Windows sessions on the client. Substitute the actual site and opaque IDs. The test uses the current sign-in, refuses redirects and makes only authenticated GET requests.

```powershell
# Session A
.\scripts\Test-IISAccess.ps1 -Origin https://assistant.example.internal -ExpectedRoots '0123456789abcdef0123456789abcdef'

# Session B with separate grants. Use the saved chat ID from A's browser link.
.\scripts\Test-IISAccess.ps1 -Origin https://assistant.example.internal -ExpectedRoots 'fedcba9876543210fedcba9876543210' -OtherChat '11111111-1111-1111-1111-111111111111'

# A session with no application grant
.\scripts\Test-IISAccess.ps1 -Origin https://assistant.example.internal -ExpectDenied
```

In account A open two browser tabs with the same approved root. Review and apply a fictional change. Confirm that the second tab refreshes or shows a change notice and that the editor sees the saved file. A saved external editor change after review must cause a conflict. Select **Compare latest version**, merge and review again. Recycle the application pool and reopen the saved conversation. Confirm account B cannot open A's conversation or review. The live notification cursor covers verified application writes for one account and root. Refresh to see changes made by other tools or accounts.

The local IIS Express test exercises one real Windows identity. The automated two-account test uses two synthetic authenticated principals. Complete the remote checks on the actual site before approving the deployment.
