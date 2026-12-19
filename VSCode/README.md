# CodeAssistant in VS Code

For an isolated demo use `.\VSCode\Open-Demo.ps1` from the extracted harness folder. See [the demo and registration guide](../docs/Harness.md). The sidebar defaults to Ask. A request such as “Create docs/Overview.md and give me an overview of this project” drafts in the conversation. Select **Edit or review** when ready.

Open a trusted local Windows folder. Select **CodeAssistant** in the secondary sidebar on the right, or use the CodeAssistant icon above a file editor. If the sidebar is hidden, use **View → Appearance → Secondary Side Bar**. A customised VS Code layout can place it on the other side. VS Code 1.106 introduced [secondary sidebar contributions](https://code.visualstudio.com/updates/v1_106#_view-containers-in-secondary-side-bar).

## Use the sidebar

Send `/overview` in **Ask**. The sidebar shows the destination and asks you to choose **One self-contained document** or **Overview with linked guides**. The question stays in place until you choose an option, select **Cancel** or press Escape in the sidebar. Registration, permissions and file confirmations use the same controls.

1. Check the folder path at the top. CodeAssistant uses the open folder. In a multi-root workspace it uses the folder containing the active file. If the folder is unfamiliar to the local service, **Register this folder** shows the exact path and asks for confirmation. Shared deployments require administrator-configured grants.
2. Open a saved file. Its name and selected lines appear above the prompt. Use **×** to remove this context. The selection is included in the saved prompt on submission. Selections must be saved, unredacted and at most 5,000 characters. The service also receives the authorised file ID. Save changes to a dirty file before using it.
3. Choose the action in the composer. **Document** creates a draft for a source file or updates its corresponding Markdown. **Edit Markdown** targets the open Markdown file and includes a matching source under the same rules as the browser for documents in docs. **Ask** streams an answer about the selection, file or folder. With no attached file, **New Markdown** drafts a document about a topic. Enter sends the prompt and Shift+Enter adds a line.
4. Select an installed CPU model at the bottom. Choose a system or root template for documentation. Expand **Context and instructions** to inspect guidance and enter preferences for the chat. Browser WASM and WebGPU models remain available in browser chat.
5. For a new document, check the suggested name under docs. Edit the proposed text and select **Review changes**. VS Code opens two read-only snapshots in a native diff. Switching files cannot redirect that draft. **Revise** returns to the draft. **Discard draft** leaves the filesystem unchanged. Only **Apply** saves the reviewed version. If another editor saved first, **Compare latest version** keeps your draft so you can merge and review again.
6. Use **Saved chats** to filter and resume conversations in the sidebar. **Open chat in browser** opens the current root and chat. **Copy browser link** under context copies the same link. The signed-in account must have access. Existing sidebar sessions remain separate by root. Live drafts and pending reviews are temporary.
7. For a quick test, open `Sample\Inventory` as the root, select the SELECT statement in `Report.sql` and use **Ask** with “What quantity does this return?” Expect 8 and a clickable source. Switch to **Document** to draft `docs/Report.md`. Use **Discard draft** to finish without writing.

### File and folder requests

Switch the action to **Ask** and enter a [file or folder command](../README.md#file-and-folder-requests). Try `Create folder docs/Guides` or `Open Report.sql`. Folder creation, moves and renames show a review in the sidebar before **Apply**. A request to delete a Markdown file also requires typing its exact path and moves it into the root's `.codeassistant/trash`. New Markdown drafts accept nested names such as `Guides/Setup.md` and use the native diff. Save or revert dirty files before applying changes.

### Microphone

Click the microphone and wait for **Recording**. The timer shows elapsed minutes and seconds. Keep the sidebar open, speak for as long as needed, then click **✓ Finish**. Whisper processes consecutive sections locally while you speak. Long takes can take a while to finish on a slower CPU. Only the combined transcript is inserted into the prompt. Check it before pressing **Send**. Split prompts longer than 8,000 characters before sending.

**×** cancels recording or transcription. Hiding the sidebar or changing repositories cancels the take. The VS Code status bar shows when recording is active. A device failure displays an interruption warning. Silence alone does not end recording. Audio stays in memory.

The VSIX bundles the Windows x64 CPU ONNX Runtime 1.23.0 and its notices. A private .NET 10 bridge captures 16 kHz mono PCM in memory, runs English Whisper locally and exits after each take. Dictation works without a browser, a running site or internet access. Only the transcript and status return to the editor. Chat and documentation requests still need the local service. To work with the service stopped, disable **CodeAssistant: Auto Start** in user settings before reopening the window.

The mic appears only after the Windows device, format, permission and local asset checks pass. If it is missing, check Windows **Privacy & security → Microphone → Let desktop apps access your microphone**, the default recording input and the asset settings, then use **Refresh**. Typing stays available.

Choose **Whisper Base.en** or **Whisper Small.en** in the speech selector below the prompt. The next recording uses it immediately. VS Code saves the selection in your user setting `codeassistant.whisper`. The selector lists verified, compatible local models. Auto in Settings prefers Base.en. Web speech preferences are independent.

Use `.\VSCode\Register-Speech.ps1` from the repository root to point the extension at the staged assets without copying model weights. This writes only the directory path to `%LOCALAPPDATA%\CodeAssistant\vscode-assets.txt`. The user setting `codeassistant.assetRoot` takes precedence. With neither set, the default is `%LOCALAPPDATA%\CodeAssistant\assets`. Use a folder containing `models\speech\whisper-base.en` or `models\speech\whisper-small.en`. The older `speech\whisper-base.en` layout also works. Refresh the sidebar after staging files.

Model weights are separate. Reuse the [staged assets](../README.md) or run `.\scripts\Download-Models.ps1 -Model WhisperBaseEn` on a connected preparation machine and transfer the staged folder. The [model manifest](../assets/manifests/models.json) pins the source URLs, revisions, licences, sizes and SHA-256 digests. The bridge checks the tokenizer, generation settings, quantized encoder and merged decoder before use. No runtime downloads are required.

### Permissions and service

New files are confined to `docs`. **Enable reviewed edits** asks before granting writes. Updating an existing Markdown file elsewhere in a trusted root requires the separate `UpdateOtherMarkdown` grant alongside `CreateDocs` and `UpdateDocs`. Existing installations keep this extra permission disabled until explicitly granted. The same path exclusions, identity checks, version conflict checks and reviewed Apply workflow apply. Never grant a whole drive just to edit one project.

The extension uses the Windows account and trusted loopback HTTPS. With **CodeAssistant: Auto Start** enabled, it can start `%LOCALAPPDATA%\CodeAssistant\Server\Web.exe` if the default port refuses connections. The server remains available for the browser after VS Code closes. A running service takes precedence. The application-level **CodeAssistant: Port** setting supports an already-running localhost instance on another port. Reload the window after changing the port. Workspace settings cannot redirect Windows credentials or choose an executable. The extension supports local Windows folders, excluding Remote, virtual and untrusted workspaces.

## Build and install

Use VS Code desktop 1.106 or later, .NET 10 x64 and the application's [local setup](../README.md#local-setup). No extension marketplace access or additional extension is needed for this VSIX. From the application repository root run

```powershell
dotnet restore CodeAssistant.slnx
dotnet dev-certs https --trust
.\VSCode\Build.ps1
.\VSCode\Install-Server.ps1
.\VSCode\Register-Speech.ps1
code --install-extension .\VSCode\bin\CodeAssistant-0.5.2.vsix --force
code --new-window .\Sample\Inventory
```

You can also use **Extensions → … → Install from VSIX**. Reload existing windows after upgrading. The optional server installer publishes a private copy of the app with the system templates and references the staged `assets` directory. It preserves existing production settings. Stop the installed host before republishing and rerun the installer after changing system templates in the application source. For a separately managed local service, omit the installer and ensure it is up to date. A user can uninstall the extension with `code --uninstall-extension veldoc.veldoc-codeassistant`.

## Reproduce the checks

```powershell
dotnet test CodeAssistant.slnx -c Release --no-restore
dotnet test VSCode/Bridge.Tests -c Release
.\VSCode\Build.ps1
.\VSCode\Test.ps1 -Speech
node --experimental-websocket .\Tests\Browser.cjs --panel
.\VSCode\Test.ps1
.\VSCode\Test.ps1 -Workflow
```

The first extension test expects the exact sample folder registered on the default local service. It uses a temporary profile to install the VSIX, open the real sidebar and verify that it connects with an active SQL selection. The longer workflow starts a temporary service on 7163 and uses a fresh fictional folder, real VS Code buffers, the native diff editor and a live CPU model. It scripts the sidebar messages, including answers to confirmation questions. It checks streaming chat, selection, resume, citations, conflicts, reviewed changes and a linked SQL draft. Only the isolated test profile skips the trust prompt for the fixed fixture.

The independent bridge tests need Windows SAPI with an English voice and both staged English models under the repository's `assets\models\speech`. They check sample order over 184 seconds of synthetic input, synthesise speech in memory and run real CPU transcription. The `-Speech` profile leaves port 7164 unused, disables automatic startup and scripts the sidebar controller with simulated microphone events. Neither test records your microphone. For a live check, say “inventory”, continue speaking past 30 seconds, say “report”, finish, confirm the editable transcript appears without a chat turn, then cancel a second take and verify the prompt is unchanged.
