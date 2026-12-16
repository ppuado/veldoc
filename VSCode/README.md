# CodeAssistant in VS Code

Use the Windows desktop edition of VS Code (1.95 or later), the .NET 10 SDK and a trusted local CodeAssistant development certificate. The extension calls the same Windows-authenticated API as the browser at https://localhost:7143/. It runs the local Phi-4 Mini CPU model. The browser's chat and draft model selectors are independent of VS Code.

## Prepare the sample

1. Follow [Local setup](../README.md#local-setup) and stage Phi4Mini for inference. If the site is already running, keep that instance.
2. Sign in at https://localhost:7143/ as the same Windows user. Check that **Root folder** contains the exact path to this checkout's `Sample\Inventory`. If missing, register it there. The extension can only match a registered folder you can access.
3. For the update exercise, open `docs/overview.md` in the browser. If the folder permits only creation, choose **Enable reviewed edits for this root** and confirm if you want to grant that permission. Close the editor.

## Build and run the checks

From the repository root in a second PowerShell window run

```powershell
.\VSCode\Build.ps1
.\VSCode\Test.ps1
.\VSCode\Test-Model.ps1
```

The first script builds the Windows authentication bridge and packages a VSIX independently of the solution. The second requires `code.cmd` on PATH. It installs the package in a temporary VS Code profile, starts an extension host using those installed files, checks activation and connection, selects text in Report.sql and checks for a chat tab. The isolated host skips the workspace trust prompt only for the fixed Inventory fixture. The script prints the temporary profile and log location. It leaves your usual extension list and settings alone.

The panel’s **Browser dictation** button opens the signed-in site at the current root and saved conversation. **Copy browser link** copies that address. It contains opaque identifiers in a URL fragment. Opening it still requires access. Use **Saved chats** to pick up browser changes. The application-level setting **CodeAssistant: Port** changes the loopback HTTPS port. Reload the window after a port change. A localhost link works on the same machine. On another device open the approved HTTPS site and select the saved chat there.

Run the longer rehearsal with a Release build and staged Phi4Mini.

~~~powershell
dotnet build CodeAssistant.slnx -c Release --no-restore
.\VSCode\Build.ps1
.\VSCode\Test.ps1 -Workflow
~~~

This launches an isolated HTTPS host on 7163 and a temporary VS Code profile with a fictional SQL file and Markdown document. The extension host runs the packaged controller with scripted panel messages and a scripted chat picker. It verifies typed chat, source selection, chat resume, navigation, rejection of a dirty buffer and stale review, comparison and a reviewed merge. It also opens a real panel. The test never requests a microphone. Use **Compare latest version** to inspect a competing saved edit alongside your draft before reviewing again.

The optional third script calls the built bridge directly. It checks the SQL answer and source, requests an edit to the sample overview and verifies that generation leaves the document version unchanged. It needs the original sample quantity of 8, the existing overview and the local CPU model. It sends no Apply or chat storage requests.

## Try it in your editor

Install into your own profile and open the sample with

```powershell
code --install-extension .\VSCode\bin\CodeAssistant-0.1.0.vsix --force
code --new-window .\Sample\Inventory
```

You can also use **Extensions: Install from VSIX...** in the Command Palette. Reload the window after replacing an existing installation. Only trust a folder you recognise. Remote, virtual and untrusted workspaces are unsupported.

1. Press **Ctrl+Shift+P**, run **CodeAssistant: Check Connection** and look for the folder name in the status bar.
2. Open `Report.sql`, select the SELECT line, right-click and choose **CodeAssistant: Ask About Selection**. Verify that Report.sql is attached. Enter “What quantity does the report return?” and press **Send**. Expect 8. Open the source from the answer. The selection is included in the saved prompt and the service also receives the file ID. Use **Ask About Active File** to attach a saved file without a selection.
3. Run **CodeAssistant: Open Chat**. Send “Edit docs/overview.md to add a usage example.” Inspect the proposed Markdown, then choose **Review changes**. Compare **Before** and **After**. Choose **Discard draft** to leave the file alone. To test a real write, repeat and choose **Apply**. Check the file and `git diff -- Sample/Inventory/docs/overview.md` from the repository root. Discarding a draft leaves the saved conversation intact.
4. Choose **Saved chats** to reopen a conversation. **CodeAssistant: Open Browser Dictation** opens the site. Select the same root, dictate and send there, then reopen the saved chat in VS Code. Audio stays in the browser.

If connection fails, check the site, certificate trust and Windows identity, then compare the entire VS Code folder path with **Root folder**. Opening the parent folder targets a different root. Save dirty buffers first. If a reviewed document changed on disk, discard the review and request a fresh draft. Use the browser for batch documentation and browser models.

Remove the package with `code --uninstall-extension veldoc.veldoc-codeassistant`.
