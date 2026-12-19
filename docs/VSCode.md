# Set up CodeAssistant in VS Code

First start [Kestrel](Kestrel.md) or the [prebuilt server](LocalServer.md). Keep the service running. Use VS Code desktop 1.106 or later on Windows x64 with the .NET 10 runtime. No Codex account, Marketplace download, C# extension or Node installation is required to use CodeAssistant.

## Install once

Open the checkout containing CodeAssistant.slnx. Run PowerShell from that folder as the same Windows account used for the service. Choose one option.

**Prebuilt transfer** — use the VSIX prepared with the server from the same revision. This avoids NuGet restore on the restricted machine.

~~~powershell
.\VSCode\Install-Extension.ps1 -Package ..\Pilot\CodeAssistant-0.5.2.vsix -RegisterSpeech
~~~

**Build locally** — requires the .NET 10 SDK and access to approved NuGet packages for the separate bridge. Building the main solution alone does not build the extension.

~~~powershell
.\VSCode\Install-Extension.ps1 -RegisterSpeech
~~~

Both commands install into the default VS Code profile and verify the version. The speech switch registers the staged assets for this user without copying weights. Omit it for text only. To enable speech later run `.\VSCode\Register-Speech.ps1`.

If `code.cmd` is unavailable, use **Extensions → … → Install from VSIX** in the intended profile, choose the transferred file and run the speech registration script separately. If policy blocks local VSIX installation, ask IT to approve `veldoc.veldoc-codeassistant` and its bundled .NET bridge. Browser access remains independent.

## Check the connection

1. Reload the window with **Ctrl+Shift+P → Developer: Reload Window**. In Extensions verify **CodeAssistant 0.5.2** is enabled.
2. Choose **File → Open Folder** and open **Sample\Inventory** inside the checkout. Use the trusted local sample. Opening the entire checkout selects a different root. For a multi-root workspace the active file selects the folder.
3. Open **Report.sql**. Select the CodeAssistant icon in the editor title or the right sidebar. If hidden use **View → Appearance → Secondary Side Bar**.
4. Run **CodeAssistant: Check Connection** from the Command Palette. Expect a connected status for Inventory. Check the folder path and CPU model in the sidebar.
5. Select the SQL statement. Switch to **Ask**, choose Phi4Mini and ask “What quantity does this return?” Expect **8** and a source link. Then try “Create folder docs/Guides” and cancel the review.
6. Switch to **Document** to draft Markdown for Report.sql. Choose **Review changes** to inspect the native diff. **Discard draft** leaves the file untouched. **Apply** saves the reviewed version.

## Speech and daily use

Choose Whisper Base.en or Small.en below the prompt. Click the microphone, wait for **Recording**, speak with the sidebar open, then use **✓ Finish** or × to cancel. There is no fixed recording duration. Hiding the sidebar or switching repositories cancels. Correct the text before sending. The microphone appears when Windows input, permissions and compatible assets are detected. Audio stays local. The browser has independent speech preferences.

The installed server can auto-start on port 7143 when the sidebar opens. For foreground development disable **CodeAssistant: Auto Start** in user settings, start the development host first and keep its terminal open. If using a different port, set **CodeAssistant: Port** in user settings, reload and start the service manually with the matching `-Port`.

If connection fails, run `.\scripts\Test-Server.ps1` from the application checkout. A healthy server with a failed editor connection usually warrants checking the exact open folder, registration, profile and trust. Remote and virtual workspaces are unsupported. If the microphone is missing, check Windows desktop microphone permission, then run `.\VSCode\Register-Speech.ps1` from the checkout and refresh the sidebar.

For upgrades, install the matching server and extension again, then reload. For isolated development tests and detailed permissions see [the extension guide](../VSCode/README.md).
