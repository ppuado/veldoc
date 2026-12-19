# Veldoc for Windows x64

Extract the ZIP into a new folder. Run PowerShell 7.4 or later there. Use the ASP.NET Core 10 x64 runtime with a trusted localhost development certificate. The .NET 10 SDK includes the runtime and provides `dotnet dev-certs https --trust` for first-time setup. No IIS or separate model server is needed.

## Update VS Code dictation

For an existing setup, transfer only `VSCode\bin\CodeAssistant-0.5.2.vsix` to the machine running VS Code. In the window where you use CodeAssistant, select **Extensions → … → Install from VSIX…** and choose that file. Reload the window. Keep your existing Whisper assets, settings and Kestrel process.

For the default profile you can instead run this from the folder containing the VSIX.

~~~powershell
code --install-extension .\CodeAssistant-0.5.2.vsix --force
~~~

If you use the separate demo profile launched by `Open-Demo.ps1`, extract the updated Windows ZIP into a new folder. Use `.\VSCode\Open-Demo.ps1` from that folder for future launches. The old launcher reinstalls its bundled extension.

In Extensions check **CodeAssistant 0.5.2**. Start the microphone, wait for **Recording**, keep the sidebar open and speak past 0:30. Say another sentence, choose **✓ Finish** and check that both parts appear before you send. **×** cancels. Hiding the sidebar or changing repositories also cancels.

## Try the demo

~~~powershell
.\scripts\Start-Demo.ps1
~~~

Open https://localhost:7165/ as the same Windows user. Choose **Orders**. Expand **Investigation scope** and tick **Shipping**. Send `/trace Approve`. This works without model weights. Look for Orders.cs, Shipping.cs and ReserveStock.sql. The demo keeps its fictional files under your private CodeAssistant profile. Stop it with `.\scripts\Start-Demo.ps1 -Stop`. When running from source, build Release first.

## Use the AI

### Optional server CPU models for VS Code

The starter bundle remains unchanged. Use `-Model` for an exact selection in PowerShell 7. No Whisper, browser assets or other language models are included when choosing one of these IDs.

| ID | Model and pinned conversion | Approximate size |
| --- | --- | ---: |
| `Qwen3_4B` | [Qwen3 4B Instruct 2507](https://huggingface.co/robinsmits/qwen3-4b-instruct-2507-onnx-int4/tree/97d8690faf0cad28279dd10334a67c79f673a57f) | 2.56 GB |
| `Granite41_3B` | [IBM Granite 4.1 3B](https://huggingface.co/MiCkSoftware/Granite-4.1-3b-Onnx-q4/tree/960bf053f3a36171a55c65ee1a2914af503bc7c8) | 2.17 GB |
| `Qwen3_1_7B` | [Qwen3 1.7B](https://huggingface.co/dhirajzawar/Qwen3-1.7B-genai-int4/tree/efc1eb586f83050e1177dcd2fe20b1bca9206960) | 2.35 GB |
| `Qwen25_1_5B` | [Qwen2.5 1.5B Instruct](https://huggingface.co/keisuke-miyako/Qwen2.5-1.5B-Instruct-onnx-int4/tree/88736c2e1167ab73c7ed9e82d0fe546273c5e03d) | 1.93 GB |

The catalogue is `assets/manifests/models.json`. Server profiles have `"purpose": "server"` and use the CPU. `Qwen25_1_5B` is Qwen2.5 Instruct for server chat. `QwenCoder1_5B` is the separate browser coding model. The [Qwen2.5 family](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct) includes 0.5B and 1.5B sizes. This package uses 1.5B. IBM Granite here is the 4.1 release with 3 billion parameters.

The application server and standalone downloader each embed their own catalogue. Use the updated ZIP on the VM. If reusing a transfer folder with an older catalogue, run the new standalone downloader there with `-UpdateManifest` to back up the previous JSON and install the new copy without downloading weights. Existing model directories stay in place.

On the connected laptop, start with one model. To select several, replace the ID on each command with a comma-separated list such as `-Model Qwen25_1_5B,Qwen3_1_7B,Granite41_3B`.

~~~powershell
.\scripts\Get-VelDocAssets.ps1 -ListModels
.\scripts\Get-VelDocAssets.ps1 -Model Qwen3_4B -DryRun
.\scripts\Get-VelDocAssets.ps1 -Model Qwen3_4B -TestConnection
.\scripts\Get-VelDocAssets.ps1 -Model Qwen3_4B
.\scripts\Export-Assets.ps1 -Model Qwen3_4B -Destination ..\Transfer
~~~

The downloader follows Windows proxy settings for each HTTPS request, including redirects. If Windows has no proxy or returns a bypass for that host, it connects directly. A failure through a configured proxy stops the request. No proxy switch is needed. The connection log labels each hop `direct` or `proxy`. Only use `-ProxyUri http://proxy.example:8080` to explicitly override the Windows settings.

Use an updated server build that includes the new catalogue. Copy the contents of `Transfer\assets\models\server` into the VM's `assets\models\server`. Copy each selected directory in full. The updated catalogue contains all expected SHA256 hashes. Older checksums.json files can stay in place. Keep the existing assets. Only use a trusted transfer and protect the staged directory from changes.

On the VM run the following checks from the updated application folder. The benchmark starts a temporary loopback server on port 7164 with fictional files. It does not require a model service.

~~~powershell
.\scripts\Get-VelDocAssets.ps1 -Model Qwen3_4B -VerifyOnly
.\scripts\Measure-Models.ps1 -Model Qwen3_4B -Harness -MaxTokens 96
~~~

Restart Kestrel and select **Refresh** in the VS Code sidebar. The dropdown lists installed server profiles. Model files are checked again before inference. CPU compatibility and response times need a live test for each conversion.

### Starter bundle and optional 7B model

Merge your staged assets folder into the assets folder here. The models and runtimes go beside manifests. Keep this folder outside Server. If starting from scratch, use `.\scripts\Get-VelDocAssets.ps1 -Include7B` on the connected laptop first. Verify on the VM with the following command.

~~~powershell
.\scripts\Get-VelDocAssets.ps1 -Include7B -VerifyOnly
~~~

Restart the demo after staging. Select Qwen 7B server CPU or Qwen 1.5B browser WASM. With Shipping checked, ask “What item and quantity does ReserveStock return?” Then try “Document Orders.cs for a new user. Explain how approval reaches the SQL procedure and identify unverified steps.” Check the draft against the source. Only explicit review and Apply should change documentation.

## Try VS Code without registering anything

With desktop VS Code installed and code.cmd on PATH, run this from the extracted folder.

~~~powershell
.\VSCode\Open-Demo.ps1
~~~

This starts or reuses the demo on 7165 and opens Orders in a separate VS Code profile. The demo already knows Orders and Shipping. Your regular profile and service on 7143 stay unchanged. Open the CodeAssistant icon in the secondary sidebar. Choose **Ask** and an installed server model. In the browser or VS Code, try the following.

> Create a new Markdown file in docs, call it Overview and give me an overview of this repository.

## Repository overviews in VS Code

Use **Ask** and submit the example above or type `/overview`. Add a focus after the command if useful. The CodeAssistant sidebar shows the destination and both options in place of the prompt. Choose one, click **Cancel** or press Escape with the sidebar focused. You can switch to the editor and come back to the question.

- **One self-contained document** includes the area summaries and source references in the overview.
- **Overview with linked guides** prepares an introduction and separate guide drafts beside it. Open each **Edit or review** button, check the diff and Apply individually. Links work once their destinations are saved. Adjust the links manually if you rename a file.

The default location is `docs/Overview.md`. For a different name, try “Write docs/Operations.md with an overview of this repository.” Existing files are never silently replaced. The active checkout supplies the target. Select additional read-only repositories in **Context and instructions** before submitting if needed.

You can keep coding and hide the sidebar while progress streams. Keep that VS Code window and its server running. Cancel stops the current run. Repeat the same request to reuse completed sections. The server keeps up to 128 completed summaries per account in memory for two hours of inactivity, scoped by repository, references, model, input and evidence. A restart clears them. Saved conversations retain finished drafts. Without an installed CPU model the result is a static map.

The scanner checks up to 1,000 entries and 12 million characters of eligible text per checkout. It groups the target by project folder or top-level directory, combines excess folders into an eighth group and samples up to four batches per group. Each batch holds about 2,700 characters. Check coverage counts, linked sources and candidate dependencies before applying. A source link identifies a sampled file and line. Name matches alone cannot establish runtime behaviour.

Browser overviews and browser dictation are unchanged.

## Open another repository in the same VS Code window

Use **File → Open Folder** and choose the checkout containing your solution. In CodeAssistant select **Register this folder → Register and enable docs**. The sidebar loads that folder immediately. Try **Ask** with a short question or send `/trace` followed by a symbol name. Registration permits protected chat storage and reviewed Markdown changes. No document is written by registration.

This personal server keeps its own registrations on port 7165. Other registered folders can be selected as read-only evidence for a request. The regular server on 7143 has a separate register. Shared servers can restrict registration to administrators. The sidebar identifies the server during setup and explains a rejected registration.

When upgrading from an earlier ZIP, stop the old demo from its original folder with `.\scripts\Start-Demo.ps1 -Stop`. Use the new launcher, then run **Developer: Reload Window** in any existing demo window.

## Alternative setup for your regular VS Code profile

Stop the old service on port 7143 before setup. Open PowerShell in the extracted Veldoc folder. When prompted, enter the full path of the checkout that contains the source code. For example, if the solution and docs folder are both in Orders, select Orders.

Registration records the checkout path and permissions in your private Windows profile. It lets Kestrel recognise the folder you open in VS Code. The -UpdateDocs switch allows reviewed Markdown creation and editing. Registration does not copy or execute the project. Skip registration if the folder already has these permissions. Install the extension once per release.

~~~powershell
.\Register-Repository.ps1 -Path (Read-Host 'Documentation target') -UpdateDocs
.\VSCode\Install-Extension.ps1 -Package .\VSCode\bin\CodeAssistant-0.5.2.vsix
.\scripts\Start-Kestrel.ps1 -BrowserInference
~~~

For daily use run just the last command and leave that terminal open.

Reload your regular VS Code window and open that exact checkout. Use Ask for chat and repository documents. Use Document for a draft linked to the active file. Run .\VSCode\Register-Speech.ps1 separately for native dictation. The VM browser uses https://localhost:7143/. For a laptop connection follow **docs/Kestrel.md** from section 3.

### Optional reference repositories

Only if a different repository supplies evidence, stop Kestrel and register that checkout once with the following command. Restart Kestrel and tick the reference under **Context and instructions** in VS Code or **Investigation scope** in the browser. Up to five references can supply evidence. The active repository remains the only documentation target.

~~~powershell
.\Register-Repository.ps1 -Path (Read-Host 'Read-only reference')
~~~

## What chat remembers

Saved chats retain submitted instructions and generated overview drafts. Each request uses the instructions, recent conversation excerpts from up to four turns in the current repository, and fresh repository evidence for new topic drafts. A direct revision such as “Make it shorter” uses the previous generated draft as its starting point. Open the same saved chat to continue. A new chat starts fresh. Persistent repository guidance belongs in .codeassistant/context/root.md.

## Limits

Investigation uses indexed excerpts, names and static project metadata. It cannot prove dispatch, resolve all package versions or inspect a live database. It can request up to two more literal or symbol searches within the chosen scope. Check source links and manual procedures before applying. Other repositories are cited as text. Reference selections are temporary. Keep approved operational notes in the target's .codeassistant/context/root.md or add them to the prompt. Audio stays local. Only submit information appropriate for the target's protected chat history.
