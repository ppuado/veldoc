# Offline setup and operations

## Prepare the laptop

Use a Windows x64 laptop with Git, Windows PowerShell 5.1 or PowerShell 7, curl.exe and tar.exe. Obtain a working tree from the approved source repository. From its root, run only the provisioning commands you need. Building and launching never download assets.

```powershell
.\scripts\Download-Models.ps1 -Model WhisperBaseEn
.\scripts\Download-Models.ps1 -Model WhisperSmallEn
.\scripts\Download-Models.ps1 -Model Phi4Mini
.\scripts\Download-Models.ps1 -Model QwenCoder7B
.\scripts\Download-Models.ps1 -Model QwenCoder1_5B

# Alternatively provision all five candidates with their runtime dependencies
.\scripts\Download-Assets.ps1 -All
.\scripts\Test-Assets.ps1 -All
.\scripts\Export-Assets.ps1 -All -Destination D:\Transfer
```

The default set is Whisper Base and Phi. For dictation alone use the following.

```powershell
.\scripts\Download-Assets.ps1 -Model WhisperBaseEn
.\scripts\Test-Assets.ps1 -Model WhisperBaseEn
.\scripts\Export-Assets.ps1 -Model WhisperBaseEn -Destination D:\Transfer
```

Use `-Model WhisperBaseEn,Phi4Mini` for selected groups, or `-All` for everything. With no explicit path, each group checks `assets` first and can reuse the earlier profile installation in `%LOCALAPPDATA%\CodeAssistant\assets`. Export normalises that layout into `Destination\assets`. Set `-AssetRoot` or `CodeAssistant__AssetRoot` to use only a particular directory. A partial group in the new layout takes precedence. Delete no working installation until its replacement has passed verification.

[The manifest](../assets/manifests/models.json) pins the source URL, revision, individual byte lengths and SHA256 digests. A model URL is the source plus slash plus the file name. JavaScript packages use pinned registry archives with SHA512 checks and per-file verification. Rerun interrupted downloads to resume from partial files. If a mirror refuses resume, inspect and move the indicated partial file aside. Use `-Force` for a deliberate refresh. Reserve at least 16 GiB for all groups, more for export and replacements. Keep upstream licences and notices with transfers.

| Group | Runtime and format | Evidence |
| --- | --- | --- |
| [Whisper Base.en](https://huggingface.co/Xenova/whisper-base.en) | English quantised encoder and merged decoder, Transformers.js 2.17.2, ONNX Runtime Web 1.14.0, WASM | Chrome synthetic speech tested |
| [Whisper Small.en](https://huggingface.co/Xenova/whisper-small.en) | Separate weights, same browser worker | Manifest checked, load and recognition pending |
| [Phi-4 Mini](https://huggingface.co/microsoft/Phi-4-mini-instruct-onnx) | CPU INT4 RTN, GenAI 0.10.0, MIT | Local CPU inference tested |
| [Qwen Coder 7B](https://huggingface.co/elbruno/Qwen2.5-Coder-7B-Instruct-onnx) | Qwen2 GenAI configuration, external weights, ChatML | Configuration inspected. Precision, packaging rights, load and answers need confirmation |
| [Qwen Coder 1.5B](https://huggingface.co/onnx-community/Qwen2.5-Coder-1.5B-Instruct) | Self-contained q4 graph, Transformers.js 3.7.6 with matching ORT Web JSEP modules, WASM or WebGPU | Runtime hashes checked. Model inference pending |

Whisper conversions identify Apache 2.0, upstream Whisper MIT. Qwen2.5 Coder 7B and 1.5B base releases use Apache 2.0. Confirm conversion terms before redistribution. Transformers.js uses Apache 2.0 and ONNX Runtime uses MIT. Browser and server conversions need different runtimes. To add a compatible conversion, add one manifest record with a unique ID and directory, the matching family, purpose, providers, dependencies, context, template and complete file list. Calculate digests on a trusted laptop with `Get-FileHash -Algorithm SHA256` and compare published hashes. Rebuild Web to embed the manifest. New formats or templates need an adapter and tests. Never add a server directory to a static mapping.

## Transfer and build on the server

Transfer the reviewed source including scripts and the manifest through approved channels, or check out the same revision on the server. Keep all private workspaces, settings, chats and model files out of the source transfer. Place exported assets in a private directory outside any web root. Use the same variables in the environment that starts Web, including Visual Studio when launching from there. From the source directory run

```powershell
$env:CodeAssistant__AssetRoot = 'D:\AssistantPrivate\assets'
.\scripts\Test-Assets.ps1 -Model WhisperBaseEn,Phi4Mini
dotnet restore CodeAssistant.slnx
dotnet build CodeAssistant.slnx --no-restore
dotnet test CodeAssistant.slnx --no-build
dotnet run --project Web --launch-profile CodeAssistant --no-build
```

Use .NET 10 x64, an approved NuGet source or populated package cache and a supported Windows installation with winsqlite3.dll. For Visual Studio open CodeAssistant.slnx, restore packages, build the solution and launch Web with the CodeAssistant profile. No extensions, Node, Python, container, GPU or separate inference service are needed. Windows symlink tests need Developer Mode or symbolic-link permission.

Local Kestrel uses a trusted development certificate and https://localhost:7143/. A new local account starts with no registrations. The app can open /Dictation and /Models with an empty repository list. For browser dictation install a speech group. The physical laptop needs HTTPS trust, browser microphone permission and an available microphone. The server needs none of those audio devices.

## Remote HTTPS and IIS

Use one dedicated site and one authorised Windows identity per instance. This release has no multi-user grant editor. Deploy at the site root. Reserve a private settings directory outside the site, with Modify permission for the host identity. Create settings.json there from [the template](../config/settings.example.json). Obtain the intended user's SID by running `[Security.Principal.WindowsIdentity]::GetCurrent().User.Value` as that user. For each approved repository add an object with a unique `Id` from `[guid]::NewGuid().ToString('N')`, display `Name`, absolute `Root` and boolean `CreateDocs` and `UpdateDocs`. Updates require both grants. Choose only directories that the application identity may read. Allow writes to their chats subdirectories and, when needed, docs. A missing chats or docs folder requires permission to create it. Protect the data protection key ring, settings and backups. Retain the same account, keys and registration IDs to reopen saved conversations.

1. Install IIS Windows Authentication and the approved .NET 10 Hosting Bundle. Publish from source with `dotnet publish Web -c Release -o D:\Sites\Assistant`. Keep the generated web.config. Use an x64 application pool with No Managed Code, a dedicated low-privilege identity, Load User Profile enabled and a single worker process.
2. Copy [the production example](../config/appsettings.Production.example.json) to appsettings.Production.json in the published site. Replace all examples with the actual DNS name, private settings and asset locations. Keep AllowedHosts, Origin and the IIS binding consistent. Only HTTPS origins without a path are accepted. Keep private files outside the publish directory. Grant read access to the asset directory.
3. Bind IIS to HTTPS with a certificate trusted by the laptop. Disable anonymous authentication, enable Windows Authentication and restrict Windows access to the intended user. Prefer the standard in-process hosting model. Require SSL. Use the site directly without another proxy. Restart the pool after configuration changes. See [Microsoft's IIS hosting guide](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/) and [Windows Authentication guidance](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/windowsauth).
4. For standalone network Kestrel, use the same private configuration and set `CodeAssistant__CertificateThumbprint` to a valid server certificate with an accessible private key in LocalMachine\My. Set Origin to the exact DNS URL including any nonstandard port. Run `dotnet Web.dll` in the published directory without a localhost launch profile. Limit firewall access to approved clients. Network Kestrel and IIS still require validation on the deployment host.
5. Registration is off by default for remote hosting. Setting `AllowRootRegistration` to true gives the authorised account the ability to register readable local folders under the service identity. Prefer preconfigured roots on the VM. `AllowBrowserInference` defaults to false. Enabling it permits the selected excerpts and prompt context to be sent to a browser language worker. Normal preview and search still send their requested results. Speech works independently of this setting.

## Operate and verify

Open **Models** to refresh installation state, check all digests, select defaults for the Windows account, adjust generation, or explicitly load and unload. Size checks distinguish missing files. A hash match alone does not prove runtime compatibility. The first load verifies server files and may take time. Server CPU keeps one resident model, with idle expiry controlled by `IdleMinutes`. Browser workers are page-local. Use **Reuse prompt** to compare models without submitting automatically. Prefer a fresh chat with the same attachments and instructions for comparison.

Generation defaults to greedy decoding with a 4,096-token budget including up to 512 generated tokens. The app accepts contexts up to 8,192. The active folder supplies bounded filenames and excerpts. At most two recent turns for the same folder are included. Oversized tokenised input is rejected. Shorten the question or raise the budget within the host's available memory. Phi uses its tokenizer's role and end markers without adding a BOS token. Qwen uses ChatML start, role newline and end markers. The runtime uses the pinned generation configuration for end tokens. Untrusted excerpts have role markers escaped. Inspect citations before relying on an answer.

Use **Dictation** to select an input, record, finish, edit, copy, clear or insert into a chat tab. A popup blocker can prevent opening a new tab. Use Copy if blocked. Insert does not submit text. Allow access on the laptop and refresh the device list by reconnecting the device. Transcription uses one WASM thread and reuses the loaded recogniser within that page. Speech audio stays in memory and the user can cancel. External asset fetching and browser model disk caches are disabled.

For acceptance, disable external networking while retaining internal HTTPS. Test anonymous rejection, a second account, the correct folder, model switches, each microphone, copy into the remote desktop, a competing Markdown edit and reopening a saved chat after recycling. Inspect Network for same-origin requests, no audio uploads and no repository data in URLs. Missing assets should appear in Models. Verify paths, hashes, service permissions and browser memory before retrying. For sign-in loops check Windows browser policy, site DNS and service identity. For out-of-memory errors unload the previous worker, lower the context and select a smaller model. No VM performance threshold has been established.
