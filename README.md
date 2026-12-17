# CodeAssistant · Local repository chat

**Restricted Windows development setup** — Start with [the browser and standalone server](docs/LocalServer.md), then [install and test the VS Code extension](docs/VSCode.md). Both guides include a prebuilt option for machines without NuGet access. Codex is optional.

Type or dictate, inspect a Windows working folder, search the source, chat using local models and review Markdown changes. Personal mode uses the current Windows account. Shared hosting uses separate per-SID grants and private state. See [IIS setup and account validation](docs/IIS.md) and the [current checkpoint](PROGRESS.md) for validated features and remaining hardware checks.

## Portable laptop download

Run `.\scripts\Build-AssetDownloader.ps1` to generate a standalone script in Downloads. Copy only that script to the connected Windows laptop. From PowerShell in Downloads run

~~~powershell
.\Get-VelDocAssets.ps1
.\Get-VelDocAssets.ps1 -VerifyOnly
~~~

If curl cannot connect on a managed laptop, run `.\Get-VelDocAssets.ps1 -TestConnection` to trace HTTPS redirects using the Windows system proxy. This requests headers without saving model files. Retry with `.\Get-VelDocAssets.ps1 -WindowsProxy` to use those settings and the current account for proxy authentication. Include `-Include7B` on both commands if required. Keep the revision after `/resolve/` intact. Large files can redirect to a different hostname. Report the failing host and HTTP status to IT, omitting signed URLs.

The default bundle in `%USERPROFILE%\Downloads\VelDoc_assets\assets` contains Whisper Small.en, Qwen2.5-Coder 1.5B Instruct for the browser, their Transformers.js and WASM runtimes and the project manifest. Append `-Include7B` to both commands for Qwen2.5-Coder 7B Instruct on the server and VS Code. Rerun after interruptions to resume. Valid files are reused. Existing extra files are retained. Use an empty destination for a clean subset. Windows curl.exe and tar.exe must be available. Network policy must allow registry.npmjs.org, huggingface.co and their HTTPS download redirects.

Transfer the entire VelDoc_assets folder. Verify against the matching checkout on the restricted machine from the repository root, replacing the drive path as needed.

~~~powershell
$models = 'WhisperSmallEn','QwenCoder1_5B'
# If included, add the CPU model before verification
# $models += 'QwenCoder7B'
.\scripts\Test-Assets.ps1 -AssetRoot D:\VelDoc_assets\assets -Model $models
~~~

Use that inner assets directory as CodeAssistant.AssetRoot or merge its contents into the checkout's assets folder. For native speech run `.\VSCode\Register-Speech.ps1 -AssetRoot D:\VelDoc_assets\assets` with the permanent location. Browser generation requires administrator approval. For a personal development launch where permitted set `$env:CodeAssistant__AllowBrowserInference='true'` before starting the host. Select Qwen 1.5B WASM and Whisper Small.en in the browser. The Phi-specific inference test requires a different bundle.

## Provision all seven model packages

Run this from the repository root in PowerShell 7 on the connected laptop.

~~~powershell
.\scripts\Download-Assets.ps1 -All
~~~

The script verifies existing files and downloads only missing or invalid content. Add `-WhatIf` to preview. Run `.\scripts\Test-Assets.ps1` offline to check all 53 files. Run `.\scripts\Export-Assets.ps1 -Destination D:\Transfer` to export the verified layout. See [the offline guide](docs/Offline.md) for individual downloads, private configuration, transfer and installation.

**Models** shows server CPU, browser WASM, WebGPU and both Whisper choices. Browser language inference requires an explicit `CodeAssistant:AllowBrowserInference` opt-in. A private localhost override is separate from restricted deployment policy. Speech uses WASM independently.

## Local setup

Use Windows x64 with a local NTFS profile, the .NET 10 SDK and PowerShell. For Visual Studio use a version supporting .NET 10 and .slnx with the ASP.NET and web development workload. Run as your normal Windows account. Creating the directory symlink in one test requires Windows Developer Mode or symbolic-link privileges.

From the source root in PowerShell run

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet restore CodeAssistant.slnx
dotnet build CodeAssistant.slnx --no-restore
dotnet test CodeAssistant.slnx --no-build
dotnet dev-certs https --trust
.\scripts\Test-Assets.ps1
$checkout = .\Setup.ps1
$checkout
code --new-window "$checkout"
dotnet run --project Web --launch-profile CodeAssistant --no-build
```

Approve the local development certificate trust prompt only for your own development machine. If the VS Code CLI is unavailable use **File → Open Folder** and paste the printed checkout path. For Visual Studio open **CodeAssistant.slnx**, set **Web** as the startup project, select **CodeAssistant** (Project / Kestrel) and press Ctrl+F5 instead of running the final command. Use one host at a time. Stop the CLI host with Ctrl+C.

NuGet restore needs the pinned packages or a populated cache. Model staging is a separate one-time online step. No Node installation is required. Skip model verification for manual editing, search, Copy and file browsing. Standalone dictation needs only the speech group. Setup registers the actual Sample/Inventory directory in this working tree and preserves other registrations.

## Browser tools

- **[Dictation](https://localhost:7143/Dictation)** works independently of repositories and chat. Pick a microphone, record, finish, edit and copy or insert into chat. The Markdown editor also has a dictation control.
- **[Models](https://localhost:7143/Models)** shows installed assets, errors, model size and active provider choices. Select defaults or override in the chat dropdowns. Browser language inference requires administrator opt-in. Speech uses browser WASM.
- **Search files and symbols** looks for a literal substring, including C# declarations, PowerShell functions and SQL statement kinds. It returns the first hit per matching file. **Rescan** checks the current root, reuses protected SQLite syntax records for unchanged text, removes stale entries and reports progress. **Clear index** discards the active account’s cached records for this folder. Source text is reopened and checked on demand. The existing checkout walk visits up to 1,000 entries. Analysis is limited to 12,582,912 characters, 1,024 symbols per file and 50 search results. Select a search hit to highlight the matching lines. **Find related files** in a source preview shows up to 100 calls or project references. Matching names are candidates and dynamic calls can be unresolved. PowerShell scripts containing “using” receive text search only. Click **Root folder** to hide or show its controls. In **Files**, click a folder to expand or collapse it. Open folders are remembered per root during the page session. Click a file to preview it or use a folder’s paperclip to attach up to six files in total.

## Dictate, copy or ask

1. Select a path under **Root folder**. The fictional project ends in `Sample\Inventory`. Try “Which script starts the inventory worker?”
2. Click the **microphone** and allow access. Speak while the timer and waveform are visible. Click the **checkmark** to finish, or let the 60-second limit finish the recording. The selected Whisper model runs in a browser worker. The **×** or Esc cancels recording or transcription and keeps your original text. Review the transcript at the cursor before sending. Transcription never submits a message.
3. **Copy** uses the clipboard. The **up arrow** becomes available when there is text to send. Press Enter to send or Shift+Enter to insert a new line. Ctrl+Enter and Cmd+Enter also send. The authenticated local API receives the text, chat instructions, up to two recent turns for the active root and attached IDs. Audio stays in the browser.
4. With no attachments the server ranks current file paths, syntax records and contents across the bounded search scope and supplies up to four excerpts. Attach up to six files to select the excerpts yourself. Send uses saved files, while Copy uses attached preview snapshots. The model also sees a partial repository file list. This is a bounded heuristic and can miss relevant code. Web chat shows partial CPU or browser text while generating. Stop cancels the request. Select a file and line range below an answer to verify the supplied excerpt. A changed version requires a fresh question. A source button indicates model input, not proof of the answer.
5. While waiting for an answer, click the **stop square** in the composer or press Esc. Generation stops between tokens. Native model loading and prompt processing may delay cancellation. The submitted prompt stays in the chat. Only **Apply** can create a Markdown document.

## Conversations and context

**Chat instructions** apply to each question and generated Markdown draft in this conversation. For example, ask for concise explanations for new maintainers. The model receives the active root label and any previous root change. Switching roots keeps the conversation and notes the change in the chat. It clears attachments and excludes prior roots' turns from inference. It prompts before discarding an open Markdown draft.

**New chat** starts empty. The first **Send** automatically saves the prompt before the model runs. The app derives a short title from the opening words, omitting polite prefixes. Use **Rename** next to the title or in **Saved chats** to change it. Replies, folder changes and Apply results save automatically. Check the save status beside the title before closing the page. If a save fails, keep the page open to copy any unsaved text.

The root selected on the first Send owns the conversation. Its `.codeassistant\context\chats\` folder holds a protected `.chat` file named by ID and revision. The title can change without moving the chat. **Saved chats** lists conversations across registered folders and lets you reopen or delete them. Opening a chat keeps the selected root. To save a separate conversation in a different location, switch roots and use **New chat**.

Submitted text including dictation, answers, source references, instructions and results can contain sensitive information. The host uses ASP.NET Core Data Protection. Keep the Windows profile, its protection keys and access to every referenced root. Audio, unsent prompts, attachment snapshots and pending reviews are excluded. The app skips every `chats` directory in file browsing, model file selection and documentation. This project ignores `chats/` in Git. Add that rule to other projects before sharing changes. The app leaves their Git settings alone.

## Create Markdown in a root folder

In **Add folder**, enter the full path and select **Allow reviewed Markdown creation in docs**. You can also enable it on an existing registration this way. To do this from PowerShell instead, run the following from CodeAssistant, substituting your actual checkout, then restart Web.

```powershell
.\Register-Repository.ps1 -Path "C:\Repos\MyProject" -CreateDocs
```

1. Check **Root folder**. With the create grant, a missing docs directory offers **Set up docs**. Choose Project overview, Architecture, Runbook or File inventory and edit the proposed file. Review and Apply creates the directory and its first file. A competing folder creation invalidates the review.
2. For one file, click its name and **Create Markdown for this file**. For an independent document use **New Markdown file**. Enter a filename under docs or change the suggested one. Choose a template to put editable starting text in **Markdown**. Type your instructions or press the microphone and finish with the checkmark. The cross discards the recording. Only **Generate draft** starts single-document generation. It uses the current Markdown, instructions and any selected source. You can also write Markdown by hand and proceed directly to review.
3. To document multiple files, type or dictate “Create a Markdown file for each file in the repository excluding docs” and Send. Drafting starts in chat. The progress panel shows the current source, destination and count. Common commands use rules and other documentation requests use local model classification. Check the selected action and cancel if needed. The selected model uses the first 4,500 characters of each supported preview. All directories named docs are excluded. The first 32 missing destinations are attempted per run. Report.sql becomes docs/Report.md. Duplicate stems receive numbered suffixes while preserving distinct existing source names. Existing destinations are skipped and older files with double extensions stay unchanged.
4. Review the full contents and destinations. Click **Apply** within ten minutes or discard. Each create is independent. The results list verified files and any remaining failures. Repeat for additional groups. No overwrite, Git add, commit or push is performed.
5. In that same working directory run `git status --short --untracked-files=all -- docs`. Empty directories do not appear in Git. For an ignored file use `git check-ignore -v -- docs/filename.md`. A remote repository page will not show local uncommitted files.

### Persistent context and usage

Use **Context** in Chat or the Markdown editor to inspect the active instructions, recent history and the estimated token budget before sending. The preview stays local. It reads files without running inference. Manage the following Markdown files in VS Code.

| Scope | File | When applied |
| --- | --- | --- |
| System | [Web/.codeassistant/context/system.md](Web/.codeassistant/context/system.md) | Required for every chat answer and document generation |
| Root | `<root>\.codeassistant\context\root.md` | Optional conventions for this root. Falls back to .codeassistant/context.md |
| Template | [Usage/context.md](Web/.codeassistant/templates/Usage/context.md) or the context.md beside the selected template.md | Optional guidance for that template |
| Conversation | **Chat instructions** and the two most recent answered turns from the active root | Instructions follow the saved chat across roots. Recent turns use up to 360 question and 550 answer characters each. |

Changes to the context files apply on the next request. Refresh the file list after editing a template to see changes in the picker. On existing documents, changing the guidance selector preserves the Markdown. To keep a preference across conversations, add it to root.md or system.md. Sending a message does not modify either file.

New chats are protected using Windows profile keys and saved under `.codeassistant/context/chats` in the first prompt's root. Older chats in `chats` remain accessible and are updated in place. Keep chat directories out of Git. CodeAssistant excludes dot directories from source browsing. In VS Code check User and Workspace settings for `files.exclude` and `explorer.excludeGitIgnore` if the folder is hidden. See [VS Code Explorer settings](https://code.visualstudio.com/docs/editing/getting-started/userinterface#_explorer-view).

Request times use the browser clock. Elapsed time includes loading the model and waiting for the response. Chat turns keep their timings when saved. The preview estimates four characters per token and excludes model wrappers and automatic chat excerpts. Each runtime checks the tokenised prompt plus the reserved response against the configured window before generating. CPU counts come from the generator. Browser output counts are approximate because the worker tokenises returned text again. The remaining count describes that request only.

### Template definitions

Open **Templates** from Chat to inspect each outline, its instructions and the folder on the server. The page is read-only. Edit the files on disk, refresh the file list and open a new draft. No rebuild or restart is required. Changes made in the Markdown editor affect only that document.

| Picker label | Folder | Applies to |
| --- | --- | --- |
| [System] | [Web/.codeassistant/templates](Web/.codeassistant/templates) | Shared across all roots |
| [Root] | `.codeassistant/templates` inside the active root | This root only. Falls back to the older `.codeassistant-templates` when absent. |

To add a set, copy [index.json](Web/.codeassistant/templates/index.json) and the required subfolders. Each entry gives a name, a suggested output file, an outline such as SQL/template.md and optional instructions. The adjacent SQL/context.md supplies additional guidance. Legacy flat outlines with a matching .context.md are still supported. See the [Inventory Deployment example](Sample/Inventory/.codeassistant/templates/Deployment/context.md).

PowerShell scripts and modules and SQL files select matching templates using the extensions array. A matching Root template takes precedence over System. When there is no match, the sourceDefault entry applies, normally Purpose and usage. Linked drafts start with a relative link and source type. Review the header and body before Apply.

The starting Markdown supports `{{project}}` for the active root name, `{{projects}}` for project files, `{{files}}` and `{{count}}` for the visible inventory and `{{source}}` for the selected source path. The model receives chat preferences, template guidance, your typed or dictated request and current editor text. For source-linked generation it also receives a fresh, redacted preview of up to 4,500 source characters. Generation accepts up to 16,000 Markdown characters and must fit the model's context. Templates do not train the model.

## Edit existing Markdown

In the main web chat, try “Edit docs/overview.md to add a usage example.” You can also attach one existing document under `docs` and ask “Add a usage example.” Give the full relative path when several documents share a name. With reviewed edits enabled, the app loads the saved Markdown and any matching source, drafts the change and opens the review. Inspect both versions and choose **Apply** or discard the review. Chat alone never saves the Markdown.

**Draft model** shows the model and execution provider. Each editor session starts with the main chat choice. Change it for subsequent drafts in that session without changing chat. Editing by hand requires no model. During requests the animated status shows the current operation and elapsed seconds. Opening the dialog manually still leaves generation and review under your control.

Click any supported Markdown file under docs to edit it in place. The editor checks the source header against the permitted file inventory, then uses filename matching for older documents without a header. **View source** reads the current file. Missing or ambiguous matches open in Markdown-only mode. A broken explicit source link never falls back to an unrelated file with the same name. Nested documents can be updated, while new documents are created directly in docs. Redacted content stays preview-only.

Choose **Create Markdown for this file** on a source to open its existing document. New source documents get a relative first-line link such as `[Source: Tasks/Start.ps1](../Tasks/Start.ps1)`. Keep that line to reopen a custom filename. Without a link, the app checks the suggested destination such as `docs/Start.md`. An older document gets the link when reviewed from its source. Opening performs no inference or writes.

If the root only permits creation, choose **Enable reviewed edits for this root** and confirm the permission. Edit directly or give instructions such as “Re-evaluate usage against the latest script and preserve the examples.” **Generate draft** uses the editor and fresh source together. **Review changes** shows the diff and both versions. Only **Apply** writes to disk. If another editor saves first, **Compare latest version** preserves your draft and shows the current disk text. Merge changes yourself, review again and apply the new proposal.

To grant edit access during registration, select **Also allow reviewed edits** or use the registration script with -UpdateDocs. This grants creation and update access. Review the changed lines and complete before and after text. Apply checks the reviewed file identity and exact version again. Competing edits conflict. Redacted files are ineligible. An exclusive handle protects the update and errors trigger a restore attempt. A power loss during an in-place update can interrupt the write. Keep a backup or Git history.

### Offline assets

Follow [the transfer and hosting guide](docs/Offline.md). The legacy Stage-Models.ps1 entry point invokes the manifest-driven scripts. Pinned assets live under assets/models and assets/runtimes or a configured private root. No ordinary app request downloads a model.

### Private configuration

Setup registers Sample/Inventory in place. The settings file holds the current SID, root IDs, paths and grants. **Add folder** updates private settings immediately. Restart Web after manual or PowerShell configuration changes. Earlier versions used isolated copies under `%LOCALAPPDATA%\CodeAssistant\Inventory-*`. Existing files there remain untouched. If an older registration still uses the name Inventory, rename that entry in private settings before registering the Git folder. To inspect registered roots and reopen Inventory run

```powershell
$config = Get-Content "$env:LOCALAPPDATA\CodeAssistant\settings.json" -Raw | ConvertFrom-Json
$config.Repositories | Format-Table Name,Root,CreateDocs
$checkout = ($config.Repositories | Where-Object Name -eq Inventory).Root
code --new-window "$checkout"
```

Each entry in Repositories has a unique 32-digit hexadecimal Id, Name, absolute local Root and optional CreateDocs. The default leaves source and documentation read-only. Chat storage still needs write permission for `<root>\.codeassistant\context\chats`. Setup explicitly enables reviewed Markdown creation for the sample. Keep settings and checkouts private using Windows permissions. Files created in shared folders inherit their filesystem visibility. Use only fictional inputs for this stage. Filename exclusions and sensitive-line redaction are heuristics and cannot identify every secret.

Local startup creates an empty settings file when absent and requires a matching process SID. Use https://localhost:7143/ and sign in with the configured Windows account. Remote hosting requires explicit private settings, HTTPS and Windows Authentication as described in the deployment guide.

## Work with your own repository

Click **Add folder**, paste the full path of an existing directory on the Windows host and click **Use folder**. The app works directly in that directory. A Git checkout is optional. Use an absolute path on a fixed or removable local drive. Network shares, mapped network drives, device paths, traversal, linked directories, `.git` and `chats` are rejected.

**Root folder** shows full paths. Selecting another path refreshes **Files**, clears attachments and directs the next question or documentation command to the selected folder. The tab remembers the selection on reload if it is still available. To register by script instead, run `.\Register-Repository.ps1 -Path "C:\Repos\MyProject" -Name "My project"` and restart Web.

Select a root in the sidebar. Type or paste into the prompt. Click a file and choose **Attach file text** to include a snapshot of its preview. Remove attachments with ×. **Preview** shows the exact text included by **Copy**. Copy uses the browser clipboard and makes no request. Check attached material before pasting elsewhere.

## File and folder requests

Use web chat or **Ask** in VS Code. Give one instruction per message, using paths relative to the active root. Forward and backslashes both work. A unique filename also works for an existing file.

| Request | Result |
| --- | --- |
| `Open Report.sql` | Opens a supported file from the authorised listing |
| `Create a folder called User Guides under docs` | Reviews the new folder without opening a Markdown editor |
| `Create file docs/User Guides/Setup.md` | Opens an editable Markdown draft with that path |
| `Move docs/User Guides/Setup.md to docs/Manual/Setup.md` | Reviews the move and any required directories |
| `Rename docs/Manual/Setup.md to Install.md` | Reviews a rename in place |
| `Delete docs/Manual/Install.md` | Requires Apply and an exact source path confirmation to move the file to trash |

**Apply** is required for each change. Review expires after ten minutes. For new documents, the path field also accepts subdirectories such as `Manual/Setup.md`. Missing directories are listed for review. Generated first-line source links are adjusted for the destination depth. Other relative links in moved files may need manual updates.

`CreateDocs` enables folders and new Markdown under docs. Moves and recoverable removal also require `UpdateDocs`. No occupied destination is replaced. Open the selected root in File Explorer and move the saved copy from `.codeassistant/trash/<review-id>/docs/…` back to the original location to recover it. The result in chat shows the exact path. Trash stays on disk until manually managed. Exclude `.codeassistant/trash/` from Git in other checkouts. Bulk removal, folder removal, permanently deleting files and arbitrary shell commands are unavailable.

Explicit requests use the shared command parser. A local CPU model can help classify less direct requests with literal docs paths. It cannot supply a path or approve a change. If the assistant asks for a missing name, complete the proposed command and submit again.

## VS Code extension

Use the **CodeAssistant** tab in the secondary sidebar of VS Code 1.106 or later. The editor title icon opens the view too. See [Install and test CodeAssistant in VS Code](VSCode/README.md) for local startup, permissions, Whisper, independent packaging and review exercises. After restoring the solution, use PowerShell from the repository root.

```powershell
.\VSCode\Build.ps1
.\VSCode\Install-Server.ps1
.\VSCode\Register-Speech.ps1
code --install-extension .\VSCode\bin\CodeAssistant-0.4.0.vsix --force
code --new-window .\Sample\Inventory
```

The open VS Code folder determines the root. Select a source file to document it or open existing Markdown to edit it. Selected lines become removable context. The sidebar offers installed server CPU models and root and system templates. **Review changes** opens a read-only VS Code diff. **Apply** saves only the reviewed version. Editing existing Markdown outside docs requires the separate `UpdateOtherMarkdown` grant alongside `CreateDocs` and `UpdateDocs`. The main solution builds independently.

VS Code dictation uses the default Windows microphone and local Whisper through the extension bridge. Click the microphone, speak for up to 30 seconds, click **✓** and edit the transcript before sending. **×** cancels. See [microphone setup and staged models](VSCode/README.md#microphone) for the user settings. Web dictation continues to run in the browser.

## Browser and editor rehearsal

Run `.\scripts\Test-Browser.ps1 -FileActions` to test file operations in headless Chrome on a temporary checkout. Use `.\VSCode\Test.ps1 -Workflow` for the editor workflow and `.\VSCode\Test.ps1 -Speech` for the standalone picker and controller checks.

1. Open https://localhost:7143/ and select the path ending in `Sample\Inventory`. Confirm the VS Code folder matches **Root folder**. Use **Copy docs path** to paste that root's docs path into File Explorer. No fixture scripts or builds are required.
2. Click **Program.cs** to preview saved source. Close the preview, choose **New Markdown file** and select **File inventory**. Check the draft lists Inventory.csproj, Start.ps1 and Report.sql.
3. Enter **startup.md** as the file name. Edit the draft, click **Review creation** and inspect the absent before state and complete after text. **Discard review** should leave no file in VS Code. Editing the draft hides the review and requests its cancellation.
4. Review again. Check the path and text and close any unsaved editor buffer for that destination. Click **Apply** once. Confirm the verified location and refreshed tree. In VS Code expand docs and open startup.md, using Explorer Refresh if needed. Compare the contents and run `Get-FileHash (Join-Path $checkout docs/startup.md)` in the setup shell.
5. Change the draft and try **Review creation** again with the same path. Expect a conflict and an unchanged hash. Choose a new name for a new creation. **Refresh** rereads the checkout. The stop square aborts pending reads or previews. Apply cannot be recalled once published.

## Local rehearsals

After building Release, run the optional checks from the repository root. Use a trusted local .NET certificate and Windows sign-in. Each live script uses its own temporary fictional root. No live test requires changing your personal registrations.

~~~powershell
dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet
.\scripts\Measure-Models.ps1
.\scripts\Test-Browser.ps1
.\VSCode\Build.ps1
.\VSCode\Test.ps1 -Workflow
.\scripts\Test-Browser.ps1 -Dictation
dotnet publish Web -c Release --no-restore -o Web\obj\IIS -v quiet
.\scripts\Test-IISExpress.ps1
~~~

- The benchmark runs Phi4Mini and QwenCoder7B CPU on localhost port 7164. It records load, first streamed text, total time, CPU, sampled working set, tokens and simple fixture checks. It runs in a separate process from the main app.
- The Chrome rehearsal uses port 7151, desktop Chrome, Node with WebSocket support (tested on 21.6), Phi4Mini CPU and QwenCoder1_5B WASM. It covers index reuse, a versioned search result, both streaming paths, citation navigation, a conversation link and a conflicting edit followed by a merged review.
- The [VS Code workflow](VSCode/README.md) uses port 7163 and Phi4Mini. The [IIS Express test](docs/IIS.md) uses the local IIS Express binding on port 44364. Full IIS and real second-account checks are separate.

## API and limits

The VS Code client sends a one-element JSON array with the local folder path to POST `/api/v1/workspaces/match` using the authenticated session and CSRF token. Matching returns the ID of an existing authorised root. Registration and grants remain separate.

Use authenticated same-origin HTTPS. GET `/api/v1/workspaces` returns permitted repository descriptors and a CSRF token. Retain the cookie and send the token as X-CSRF for every mutation. Under `/api/v1/repos/{id}` use the following routes.

| Method | Route | Result or JSON request |
| --- | --- | --- |
| GET | /context | Active System and optional Root guidance for an authorised folder |
| GET | /tree | Sorted entries, relative paths, opaque file IDs, inventory and templates |
| POST | /scans | Stream completed and total counts, followed by indexed, changed and removed counts |
| DELETE | /index | Clear this account’s evidence cache for this root |
| GET | /files/{file}/relationships?version={hash} | Static call and dependency candidates for the verified version |
| GET | /changes?after={cursor} | Account and root scoped long poll with a 20-second timeout. Omit after for the initial cursor |
| POST | /chat/stream | Same request as /chat, with newline-delimited JSON partial text snapshots followed by a result or error |
| POST | /search | JSON with text for literal path, symbol and content search |
| POST | /chat | Prompt text, file IDs, recent turns and context with model selection |
| GET | /documentation | Eligible sources and proposed destinations |
| GET | /markdown/{file} | Selected Markdown by file ID, saved version, match status and optional source |
| GET | /documentation/{file} | Source target and matching Markdown text and version if present |
| POST | /documentation/{file} | Draft from fresh source, instructions, current Markdown and optional scoped template ID |
| POST | /documentation | Draft about a topic using supplied instructions |
| GET | /files/{file} | Bounded UTF-8 preview and hash of displayed text |
| POST | /proposals | `{"path":"docs/startup.md","text":"# Startup"}` returns immutable review, expiry and digest |
| DELETE | /proposals/{reviewId} | Discard an unapplied review |
| POST | /proposals/{reviewId}/apply | Supply only digest and a nonempty UUID key. Retry with the same key to retrieve the original receipt |

In personal loopback mode only, the authenticated owner can register a folder with POST `/api/v1/workspaces` and a JSON body such as `{"path":"C:\\Repos\\MyProject","createDocs":false}`. Subsequent operations use the returned ID.

Chat storage uses `/api/v1/chats` for GET list and POST create. GET, PUT, PATCH and DELETE at `/api/v1/chats/{id}` read, update, rename or remove a conversation. PUT and PATCH require the last revision in the body. For example, PATCH accepts `{"title":"Worker startup","revision":2}`. DELETE requires the revision query parameter. The host limits requests to 512 KiB and saved chats to 500 items.

Reviews and receipts live in memory for up to ten minutes of validity, with 128 slots. Restarting loses them. After an interrupted operation refresh and inspect disk before retrying. Conflicting creates return 409. Markdown creation requires a direct, simple ASCII .md filename under docs. The optional createFolder flag binds review to an absent docs directory for initial setup. Output is UTF-8 without BOM, up to 64 KiB. The service pins directories, checks checkout identity, stages beside the destination and renames by handle without replacement. It verifies bytes before and after publication. A crash may leave an empty docs directory or temporary file. Updates require a separate grant and a version from the preview. Only the app’s own protected chat revisions can be removed. The application never commits or pushes.

Listing is bounded to 1,000 visited entries and ten nested directory levels. If the tree is partial, choose a narrower root. Only simple ASCII names and selected extensions (.sln, .slnx, .csproj, .cs, .ps1, .sql, .md, .js, .css, .cshtml, .html, .ts, .py, .xml, .json, .config, .aspx, .psm1, .psd1 and .txt) are included. Oversized, inaccessible, hidden, generated and unsafe entries may be omitted. Project inventory is based on filenames. No project evaluation or source execution occurs. The fixture answer key is Start.ps1 → Program.cs with --worker. StartPreview.ps1 is a decoy with a runtime-supplied script block.

## Verification record

See [current checks and model measurements](PROGRESS.md) for the latest runs. The following entries describe earlier checkpoints.

- `dotnet build CodeAssistant.slnx --no-restore` completed with zero warnings and errors. `dotnet test CodeAssistant.slnx --no-build` and `dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet` each passed 52 tests. Chrome verified an animated CPU Markdown request, main chat review without a file change, discard, and an independent browser WASM draft selection.
- Windows PowerShell ran `.\VSCode\Build.ps1`, `.\VSCode\Test.ps1` and `.\VSCode\Test-Model.ps1`. VS Code 1.151.0 activated the installed files in an isolated test profile, matched Inventory and opened the panel from a SQL selection. A separate bridge test verified the live Phi-4 Mini SQL answer, source and unsaved Markdown draft. The full interactive VS Code review and Apply sequence remains a manual check.

- Browser Phi uses two separate packages. Stage them with `.\scripts\Download-Models.ps1 -Model Phi4MiniBrowser,Phi4MiniWebGPU`. The WebGPU choice uses Q4F16 and requires a compatible adapter with shader-f16. WASM uses the Q4 conversion. Both run locally when browser inference is enabled.
- Chrome checked the Markdown editor with a fictional SQL file and simulated microphone. Opening, editing, choosing a template and dictating sent no generation requests. Generate draft sent one request with the source ID, instructions and starter Markdown, and preserved the selected output name. The updated Debug build and all 43 tests passed.

- Current provisioning passed `.\scripts\Download-Models.ps1 -All -DryRun`, `.\scripts\Download-Assets.ps1 -All`, `.\scripts\Test-Assets.ps1` and a second `.\scripts\Download-Assets.ps1 -All` on PowerShell 7.6.11. All 45 files passed offline verification. The second run skipped every file and downloaded zero bytes. An isolated fixture exercised `.\scripts\Download-Runtimes.ps1 -All` with and without `-WhatIf` and verified repair of a corrupt runtime and selective export.
- `dotnet build CodeAssistant.slnx -c Release --no-restore -v quiet` and `dotnet build CodeAssistant.slnx --no-restore` completed without warnings. `dotnet test CodeAssistant.slnx -c Release --no-build` and `dotnet test CodeAssistant.slnx --no-build` each passed 43 tests, zero skipped.
- Headless Chrome with a temporary root and localhost certificate exception switched through both CPU models and the browser Q4 graph on WASM and Intel WebGPU. All four returned the number from a fictional SQL query. WebGPU also used CPU operations. Both Whisper models transcribed simulated microphone input without a chat submission. Physical microphone, separate offline VM and IIS checks remain open.

### Previous installation checks

- The updated local host passed `dotnet build CodeAssistant.slnx --no-restore` with no warnings or errors and `dotnet test CodeAssistant.slnx --no-build` with 42 passed and zero skipped. All scripts in Web/wwwroot passed `node --input-type=module --check` via standard input. The restarted Debug process served /, /Dictation, /Models, /api/v1/chats and /api/v1/models with Windows credentials. Anonymous chat access returned 401.

- The web expansion passed `dotnet restore CodeAssistant.slnx` and `dotnet test CodeAssistant.slnx -c Release --no-restore` with 42 tests and zero skips. `dotnet publish Web -c Release --no-restore -o Tests/obj/Deployment -v quiet` produced a Windows deployment. A separate Kestrel instance with no roots or models served all three authenticated pages and denied browser access to private assets.
- `.\scripts\Test-Assets.ps1` verified 20 staged files. `.\scripts\Download-Models.ps1 -Model WhisperBaseEn` skipped valid files. `.\scripts\Export-Assets.ps1 -Destination Tests\obj\transfer -Model SpeechJS` and `.\scripts\Test-Assets.ps1 -AssetRoot Tests\obj\transfer\assets -Model SpeechJS` verified selective export. `.\scripts\Download-Assets.ps1 -Model BrowserJS` and `.\scripts\Test-Assets.ps1 -Model BrowserJS` verified the additional runtime.
- Headless Chrome with synthetic audio and real Whisper Base checked standalone dictation without submitting text. The Models page loaded and unloaded Phi. Chrome also verified fresh search, separate update permission, difference review and confirmed bytes on disk in a temporary working folder. Remaining validation is listed in PROGRESS.md.

### Earlier checks

- Folder and autosave checks passed `dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet -clp:ErrorsOnly` with 38 passed and zero skipped, `node --check Web/wwwroot/chats.js` and `node --check Web/wwwroot/site.js`. Headless Chrome with Windows authentication, a localhost certificate exception and the staged local model verified automatic titles, persistence, rename, folder registration, refreshed files, active root inference and reopening chats across two temporary folders.

- Composer verification passed `node --check Web/wwwroot/site.js` and `node --check Web/wwwroot/record.js`. Headless Chrome with synthetic microphone input and real Whisper checked the timer, waveform, audio release, recording and transcription cancellation, editable transcription without submission, Shift+Enter, Enter, Stop and preservation of typed text. A separate denied-permission test confirmed typing remained available. The composer was inspected at desktop and 375-pixel viewport widths. A physical microphone and phone were not tested.

- Direct root and chat changes passed `dotnet build CodeAssistant.slnx --no-restore` with zero warnings or errors, `dotnet test CodeAssistant.slnx --no-build` and `dotnet test CodeAssistant.slnx -c Release --no-restore` (35 tests each). The live API distinguished a named Report.sql request, a general topic and a batch request. Headless Chrome exercised single-file drafting, a free topic, chat-driven batch progress and Apply in a temporary Git working tree. A second temporary root exercised a template-based docs setup, switching roots and reopening a saved conversation with instructions. These used real local Phi inference and a localhost certificate exception. Running setup twice in a temporary settings profile preserved another registration and used the original Sample/Inventory directory.

- Documentation workflow verification used `dotnet test CodeAssistant.slnx -c Release --no-restore` (28 passed) and `node --check Web/wwwroot/site.js`. Headless Chrome with a localhost certificate exception used the real model to prepare two reviews in a temporary Git checkout. After Apply both new files appeared in the refreshed tree and in `git status --short --untracked-files=all`.

Windows x64, SDK 10.0.405, ASP.NET Core 10.0.16, 20 logical processors, about 5.7 GiB free RAM at inspection. Base commit 818f407fcf6787fc611c44d1315b5e7e417d4fbb plus local Stage 1 changes. No model revision applies.

- The restore, build and test commands above passed with zero build warnings and errors and 24 tests passed, zero skipped. Coverage includes test-host access failures, CSRF, wrong repository, hostile paths, real NTFS links, checkout swaps, rejection, cancellation, expiration, tampering, concurrency, replay, exact bytes and offline fixture inventory.
- `node --check Web/wwwroot/site.js` passed as an optional syntax check. The named CLI launch returned HTTP 200 with current Windows credentials. Anonymous HTTPS returned 401 in the Kestrel smoke check. `dotnet Web/bin/Debug/net10.0/Web.dll --urls http://0.0.0.0:7143` failed at startup as intended.
- Headless Chrome with localhost integrated authentication and a local certificate exception exercised preview, discard, review, Apply, refreshed listing and duplicate conflict using docs/browser-check.md. PowerShell Get-FileHash matched the receipt.
- After the chat expansion, restore, Debug build and all 24 tests passed. The asset verifier checked 20 files. A fresh speech-only installation also verified successfully. Headless Chrome used synthetic speech through a simulated microphone and real local Whisper and Phi inference. The sample worker question returned Start.ps1.
- Physical microphone quality, trusted certificate prompts, interactive Visual Studio, a second real account, physically disconnected networking and IIS were not verified. Remote deployment remains unverified.

See [the specification](SPECIFICATION.md), [architecture](ARCHITECTURE.md), [roadmap](ROADMAP.md), [development rules](AGENTS.md) and [task sequence](PROMPTS.md).
