# Run CodeAssistant locally on a restricted Windows machine

This guide reproduces the personal development setup. Both clients use **https://localhost:7143** on the same Windows x64 machine. Server mode means the server process runs the language model on its CPU. The standalone host is a per-user application that runs until stopped or signed out. For a shared network site use the [IIS guide](IIS.md).

Open the **repository folder containing CodeAssistant.slnx** in VS Code. Use Terminal → New Terminal → PowerShell as your normal Windows user. Run all commands from this folder. No Codex, Visual Studio, GPU or VS Code extension is needed for the browser.

## 1. Prepare before transfer

Git alone omits model weights, the VSIX and published server. Include new source files and scripts in the commit. Keep the transfer directory outside the checkout. On a connected Windows x64 development machine with PowerShell 7 and the .NET 10 SDK, use a fresh transfer folder on an approved drive. Replace ..\Pilot throughout if needed.

~~~powershell
$models = 'Phi4Mini','WhisperBaseEn','WhisperSmallEn'
.\scripts\Download-Assets.ps1 -Model $models
.\scripts\Export-Assets.ps1 -Model $models -Destination ..\Pilot
~~~

This is the minimum for both speech choices and the CPU test below. To match all seven staged models, substitute `-All` for `-Model $models` in both commands and in verification below. See [asset preparation](Offline.md) and the [pinned manifest](../assets/manifests/models.json) for revisions, licences and checksums.

**If NuGet access is uncertain**, also prepare binaries from the same source revision. Use a clean publish directory. Do not transfer your installed profile, credentials, certificates, settings or chats.

~~~powershell
dotnet restore CodeAssistant.slnx
dotnet publish Web -c Release --no-restore -o ..\Pilot\Server
.\VSCode\Build.ps1
Copy-Item .\VSCode\bin\CodeAssistant-0.5.0.vsix ..\Pilot\
~~~

Transfer the folder through the approved channel. The published app needs the x64 ASP.NET Core 10 runtime. The SDK includes it. A prebuilt deployment avoids package restore. If policy blocks executables, scripts or certificate trust, request approval through your administrator.

## 2. Prepare the target once

Check out the same revision. Use PowerShell 7. Confirm the runtime list includes Microsoft.AspNetCore.App and Microsoft.NETCore.App 10.x. Use the .NET 10 SDK for development and the certificate commands. With runtime only, have IT provision a trusted localhost HTTPS development certificate with its private key for this Windows account.

~~~powershell
dotnet --list-runtimes
dotnet dev-certs https --trust
dotnet dev-certs https --check --trust
Get-ChildItem ..\Pilot\assets -Force | Copy-Item -Destination .\assets -Recurse -Force
.\scripts\Test-Assets.ps1 -Model Phi4Mini,WhisperBaseEn,WhisperSmallEn
.\Setup.ps1
~~~

Copy into a fresh matching checkout. Review local asset changes before replacing any existing files. Expect `assets\models\speech` directly under the checkout. Setup registers the fictional Inventory folder with reviewed creation enabled. For updates and moves, run `.\Register-Repository.ps1 -Path .\Sample\Inventory -UpdateDocs` while the server is stopped. Use the same command with your project folder only if you intend to grant those permissions. The browser also supports **Add folder**.

## 3. Choose one startup method

### A. Run from source during development

Use the SDK and an approved NuGet feed or populated package cache.

~~~powershell
dotnet restore CodeAssistant.slnx
dotnet build CodeAssistant.slnx --no-restore
dotnet test CodeAssistant.slnx --no-build
.\scripts\Start-Server.ps1 -Development
~~~

Leave that terminal open. The host can be quiet. Use a second terminal for the checks below. Stop with Ctrl+C before switching methods. A Windows symlink test needs Developer Mode or the corresponding privilege.

### B. Install and run the standalone version

For a local build, restore as above and run `.\VSCode\Install-Server.ps1`. Despite its location this script installs the web app independently of VS Code. For the prebuilt transfer use the following instead.

~~~powershell
.\VSCode\Install-Server.ps1 -Published ..\Pilot\Server
~~~

Then start it. Repeat only the start command after signing in again.

~~~powershell
.\scripts\Start-Server.ps1
~~~

This starts a hidden process from `%LOCALAPPDATA%\CodeAssistant\Server` and checks its endpoint. The install copies templates and points to this checkout's assets. Keep those assets in place. If the checkout moves, check CodeAssistant.AssetRoot in the installed appsettings.Production.json. The installer preserves existing production settings.

## 4. Verify connectivity and real CPU inference

~~~powershell
.\scripts\Test-Server.ps1
.\scripts\Test-Server.ps1 -Inference
~~~

Expect HTTP 200, at least one registered root and Phi4Mini in the CPU list. The second command sends a fixed question about the registered sample Report.sql and checks for **8** and the correct citation. First load can take minutes. It requires the unmodified sample and creates no proposal.

In [the browser](https://localhost:7143/) select Inventory and **Phi-4 Mini · Server CPU** or the equivalent CPU entry. Ask “What quantity does Report.sql return?” Try “Create folder docs/Guides” and discard the review. Continue with [VS Code setup](VSCode.md).

## Stop, upgrade and diagnose

Save work and finish reviews first. Disable VS Code auto-start or close the sidebar before stopping. For the installed host run `.\scripts\Stop-Server.ps1`. It force-stops only the matching installed executable on the selected port. Pending reviews are lost. Repeat installation and startup after changing the application or system templates.

- **Port occupied** — Start checks the existing listener. Use `Get-NetTCPConnection -State Listen -LocalPort 7143` to inspect the owner. Stop the original host before switching builds.
- **Certificate error or 401** — Use localhost and the same Windows identity that registered the folders. Check certificate trust and local Windows authentication policy. Keep authentication and certificate checks enabled.
- **No model** — Verify the staged files and asset path. A successful HTTP check alone does not prove CPU inference.
- **Startup failure** — Open a separate PowerShell terminal, run `Set-Location "$env:LOCALAPPDATA\CodeAssistant\Server"`, then `.\Web.exe` to see errors. Check application control policy and the x64 runtime.
