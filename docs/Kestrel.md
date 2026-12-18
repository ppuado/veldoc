# Run Veldoc from the checkout

Use PowerShell 7.4 or later in the folder containing CodeAssistant.slnx. One foreground Kestrel process serves VS Code on the VM and the laptop browser. No IIS installation or HTTP.sys certificate binding is needed. Stop any previously installed listener before starting another copy.

## 1. Laptop assets

If the download has finished, keep the files. The script resumes partial files and checks the pinned manifest. Use the current project scripts or regenerate any older standalone downloader. The downloader follows Windows proxy settings for each HTTPS request, including redirects. If Windows has no proxy or returns a bypass for that host, it connects directly. A failure through a configured proxy stops the request. For a connection check add `-TestConnection`. NuGet restore is separate and needs a populated cache or an approved feed with its own proxy configuration.

For the optional CPU models, follow [selective staging](Harness.md#optional-server-cpu-models-for-vs-code). Replace `-Include7B` below with `-Model Qwen3_4B`, `-Model Granite41_3B`, `-Model Qwen25_1_5B` or `-Model Qwen3_1_7B` to stage and verify only that server model. Run the starter command separately if you also need browser dictation.

~~~powershell
.\scripts\Get-VelDocAssets.ps1 -Include7B
~~~

Transfer the populated assets folder beside CodeAssistant.slnx on the VM. Keep the matching source revision and exclude private config from transfers.

## 2. Prepare the VM once

Use the same Windows account for Kestrel, VS Code and authenticated browser access. Install the .NET 10 x64 SDK. Restore from your approved package source. The sample registration creates the private settings file. Replace Setup with Register-Repository for an actual checkout.

~~~powershell
.\scripts\Get-VelDocAssets.ps1 -Include7B -VerifyOnly
dotnet restore CodeAssistant.slnx
dotnet dev-certs https --trust
.\Setup.ps1
~~~

Register each real repository separately while stopped. Use `.\Register-Repository.ps1 -Path (Read-Host 'Checkout folder') -UpdateDocs` for a documentation target. Omit -UpdateDocs for read-only source access. Do not register the common parent. Dual mode disables registration through the browser. Keep settings under %LOCALAPPDATA%\CodeAssistant outside the site and registered checkouts.

For VM-only use, run `.\scripts\Start-Kestrel.ps1` and open https://localhost:7143/. Skip the network steps.

## 3. Configure the laptop address once

1. On the VM open `certlm.msc` and check **Personal → Certificates** under Local Computer. If missing, use **All Tasks → Import** to import the server PFX with its private key. A public CER alone cannot serve HTTPS. Leave the key non-exportable. Keep the certificate and password outside the checkout.
2. Check the DNS name in Subject Alternative Name, Server Authentication usage, expiry and chain. Under **All Tasks → Manage Private Keys** grant the Windows account running Kestrel Read if needed. Both machines must trust the issuing CA. Use your approved CA chain. The localhost development certificate stays on the VM.
3. Ensure the laptop resolves the certificate name to the VM. Allow inbound TCP 7144 only from the approved laptop through the VM firewall. Port 7143 stays loopback-only.
4. List certificates and save the selected name and thumbprint in your Windows user environment. Enter the full DNS name without scheme or port.

~~~powershell
Get-ChildItem Cert:\LocalMachine\My | Format-List Subject,DnsNameList,Thumbprint,HasPrivateKey,NotAfter
$env:VELDOC_DNS = Read-Host 'Server DNS name'
$env:VELDOC_CERT = Read-Host 'Thumbprint'
[Environment]::SetEnvironmentVariable('VELDOC_DNS',$env:VELDOC_DNS,'User')
[Environment]::SetEnvironmentVariable('VELDOC_CERT',$env:VELDOC_CERT,'User')
~~~

## 4. Daily use

~~~powershell
.\scripts\Start-Kestrel.ps1 -DnsName $env:VELDOC_DNS -Thumbprint $env:VELDOC_CERT -BrowserInference
~~~

Check both variables are populated in a new shell. Leave the terminal open. Stop with Ctrl+C. Use https://localhost:7143/ on the VM and the printed HTTPS URL on the laptop. Select Qwen 7B for server CPU. The browser can also select a compatible staged local profile. Omit -BrowserInference to keep language generation on the VM with default settings. Dictation remains independent.

In a second VM terminal run `.\scripts\Test-Server.ps1` and follow [VS Code installation](VSCode.md). Skip the optional Phi inference check for a Qwen-only installation. From the laptop run the following with the same DNS name.

~~~powershell
$server = Read-Host 'Server DNS name'
Test-NetConnection $server -Port 7144
Invoke-WebRequest "https://${server}:7144/" -UseDefaultCredentials | Select-Object StatusCode
~~~

Expect TCP success and HTTP 200. For timeouts check DNS, firewall and the running listener. For TLS errors check SAN, trust and private key access. For repeated 401 responses check Windows integrated authentication and intranet policy. For 403 check the registered account SID and exact URL. Verify the browser microphone prompt, a typed question, a source link and an unapplied draft before relying on the setup.

## Which scripts matter?

| Task | Script |
| --- | --- |
| Prepare or verify the recommended bundle | Get-VelDocAssets |
| Register fictional sample or real checkout | Setup or Register-Repository |
| Run from source with optional laptop access | Start-Kestrel |
| Run the isolated two-repository example on 7165 | Start-Demo |
| Bundle the Release build and VSIX without model assets | Export-Harness |
| Check local sign-in and installed models | Test-Server |
| Install the editor sidebar | VSCode/Install-Extension |
| Optional catalogue subsets and copying | Download-Assets, Download-Models, Download-Runtimes, Test-Assets, Export-Assets |
| Generate a portable downloader | Build-AssetDownloader |
| Internal helper shared by downloaders | Assets |
| Alternative installed localhost host | Start-Server and Stop-Server |
| Developer checks only | Measure-Models, Test-AssetProxy, Test-Browser, Test-IISAccess, Test-IISExpress |

The [transfer ZIP](Harness.md) includes only the scripts needed to run the demo and the prebuilt server, register checkouts, install the VSIX and prepare the recommended bundle. Use the source checkout for the other scripts.
