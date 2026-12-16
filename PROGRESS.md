# CodeAssistant development checkpoint

## Current checkpoint for Stages 7, 4, 5, 6 and 2

Local Windows working tree based on d32ac4c with uncommitted changes, .NET SDK 10.0.405, 20 logical processors and 31.7 GiB RAM. Commands below ran from the repository root. PowerShell scripts ran with Windows PowerShell using `powershell.exe -NoProfile -ExecutionPolicy Bypass -File`.

- `dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet` and `dotnet test CodeAssistant.slnx --no-build` each passed 57 tests with zero skipped. `dotnet build CodeAssistant.slnx --no-restore` completed with zero errors or warnings. The restarted localhost service returned authenticated 200s for the web pages, models and chats and an anonymous 401. All seven models were listed as installed.
- `.\VSCode\Build.ps1` and `.\VSCode\Test.ps1 -Workflow` passed in a temporary VS Code profile. Real Windows authentication, local model, selection, saved chat resume, citation, editor save, dirty-buffer protection, conflict, comparison and reviewed merge were exercised. Panel messages and picker selection were scripted. The ordinary activation test also opened the real panel. The regular editor profile was left alone.
- `.\scripts\Test-Browser.ps1` passed in Chrome. It checked cold and warm indexing, search highlighting, the relationship preview, CPU and WASM streaming, an authenticated saved-chat fragment, a source link and a competing Markdown change followed by a new reviewed Apply. xUnit covered ambiguous cross-file candidates, unresolved PowerShell, blocked DTDs, removal, cancellation rollback, version binding, protected storage, separate principals and the change cursor.
- `dotnet publish Web -c Release --no-restore -o Web\obj\IIS -v quiet` and `.\scripts\Test-IISExpress.ps1` passed. The temporary IIS Express site denied anonymous access, authenticated the current user and recovered the chat and incremental index across a process restart. The Windows package in Web/bin/Release/CodeAssistant-IIS.zip matched all 205 published files by SHA-256. The grant comparison in Test-IISAccess.ps1 passed against the authenticated localhost site. See [IIS deployment](docs/IIS.md) for full IIS and separate sign-ins.

### CPU smoke measurements

`.\scripts\Measure-Models.ps1` queried the same one-file fictional SQL fixture once per model with a 4,096-token window and 48 output tokens. The measured first text interval excludes the separate model load. Peak memory is sampled process working set during the request. Throughput includes prompt processing. Revisions come from the [model manifest](assets/manifests/models.json).

| Profile and revision | Load | First text | Request | Tokens/s | Peak sample | CPU seconds | Quantity | Model named file |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- |
| Phi4Mini fc04c8f9 | 14.99 s | 5.45 s | 8.24 s | 5.83 | 3,621 MiB | 73.34 | Correct | No |
| QwenCoder7B c6f41a15 | 25.51 s | 9.63 s | 14.15 s | 3.39 | 6,141 MiB | 134.16 | Correct | Yes |

Both returned the expected source in metadata. Clickable, version-bound line ranges come from the actual model inputs. One example cannot establish general accuracy or concurrent-user performance.

### Remaining acceptance checks

Full IIS was unavailable. Real second-account and remote browser validation, sustained multi-user load, a larger repository and a manual desktop usability pass remain open. Application notifications cover verified writes for the same user and root. External editor changes are detected on read or review. Search rechecks content and reuses protected parser output for identical versions. Call and project links are syntactic candidates. Reviews are transient and an interrupted in-place update still needs a backup or Git recovery. Stage 3 changes, Visual Studio and offline VM release are outside this work.

## Earlier checks

- The web Markdown editor displays and switches its draft model independently of chat. Animated status shows the request phase and elapsed time. Chrome verified a chat edit reaching review without a write, discard and manual generation with a different model. Debug and Release passed 52 tests each.
- The separate VS Code package and Windows authentication bridge build with `.\VSCode\Build.ps1`. VS Code 1.151.0 passed `.\VSCode\Test.ps1` in an isolated profile. `.\VSCode\Test-Model.ps1` checked the Inventory SQL answer, source and draft against the running CPU model. See [the VS Code guide](VSCode/README.md) for interactive review and Apply testing.

- Opening a Markdown file under docs resolves the selected document independently of its source. Chrome verified a linked SQL edit, View source, reviewed Apply and a standalone document. The template sets now pair template.md with context.md. The Inventory chat moved to .codeassistant/context/chats with identical SHA-256 and passed an authenticated reopen.
- Phi4MiniWebGPU uses the separate Q4F16 MHA export. Chrome generated responses containing the expected numbers in two synthetic SQL checks. The worker inlines four external rotary tables and lets the runtime infer intermediate shapes. The asset catalog now covers seven models. All 51 Release tests passed with the updated editor.

- Required System guidance, optional Root and template guidance, saved chat preferences and recent same-root history feed the local model. The Context dialog previews the inputs and estimated window. Chrome verified CPU drafting, fresh SQL values on re-evaluation, dictation and saved chat timing. A Phi-4 Mini browser WASM run reported 200 input tokens and approximately three output tokens. All 49 Release tests passed with `dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet`.

- Shared System templates and additional Root templates use separate Markdown files and index.json. The Templates page shows paths, instructions and outlines. Chrome verified custom filenames, source selection, cancelled and completed browser dictation, explicit generation, reopening by relative source link, granting reviewed edits, fresh source evidence, diff and Apply in a temporary root. All 46 tests passed with `dotnet test CodeAssistant.slnx -c Release --no-restore -v quiet`.
- Installed the additional Phi4MiniBrowser Q4 package (eight files, 2,830,948,654 bytes). Browser WASM answered the SQL fixture correctly. WebGPU testing produced invalid output and a load failure, so this conversion is restricted to WASM. Server Phi and Qwen choices remain available. The original Q4 package remains WASM only.

- Authenticated single-owner Windows web application, direct local root registration and switching, protected automatic .chat storage in the first root's .codeassistant/context/chats folder, title guessing, rename and reopen. Chrome tested two temporary roots, refreshed files and active-root Phi answers.
- Search uses Windows SQLite with per-request limits, Roslyn, PowerShell syntax and SQL ScriptDom. Folder attachments and reviewed creation and updates are available. Chrome verified search, granting update permission, preview and saved Markdown in a temporary root.
- Before adding browser Phi, PowerShell 7 verified five pinned revisions and their browser runtimes. The first run reused 23 local files, skipped nine and downloaded 13. The second run skipped all 45 with zero bytes transferred. Verified dry run, selective export, offline validation and recovery of a corrupt JS fixture.
- Chrome on Windows transcribed synthetic microphone input with both Whisper Base.en and Small.en using WASM. In one chat session the same fictional SQL question returned the correct value on Phi CPU, Qwen 7B CPU, Qwen 1.5B WASM and Intel WebGPU. The worker passes in-memory tensor views from one verified Q4 file to ORT to fit the WASM heap. Some WebGPU operations use CPU.
- Debug and Release builds passed without warnings. Both xUnit runs passed 43 tests each. The restarted localhost app listed all five models, with the personal opt-in enabled. Private server model paths returned 404 and anonymous API access returned 401. See README.md for commands.

## Earlier deployment notes

Local provisioning and model smoke tests are complete. Follow docs/Offline.md for transfer. Test the restricted VM with no external network access, actual IIS and network Kestrel authentication, key persistence after recycling, the laptop's physical microphone, clipboard into remote desktop and model performance under shared load. The full transfer to a separate VM, physical microphone quality, Ctrl+C and HTTP range recovery still need manual validation.

Browser language inference requires explicit opt-in and the private local policy does not ship with the site. Reviewed edits use exclusive writes and best-effort rollback on I/O errors. Model outputs require inspection.

The Visual Studio extension, embeddings, vector databases and benchmarking dashboards are deferred.
