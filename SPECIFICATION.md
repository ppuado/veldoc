# Product specification

## Current scope

The [web-first roadmap](ROADMAP.md) supersedes conflicting original requirements below. Prioritise browser dictation, selectable models, authenticated server folders, local search and reviewed Markdown creation and updates. Store protected chat history in the first selected root’s chats directory and keep it out of source retrieval. The server owns all file access. Browser inference requires explicit administrator enablement. See [the current checkpoint](PROGRESS.md) for remaining validation.

## Principal workflow

1. On the VM, open a real working tree in VS Code or Visual Studio. Register that checkout once in private server configuration with a display name and grants.
2. From an authorised laptop, open the internal HTTPS site. Pick the same workspace and optionally resume an existing conversation. Show the server, checkout label, branch when known and selected scope prominently.
3. Press Record, dictate “Explain how the import job runs and draft docs/import.md”, stop and correct the transcript. Copy sends nothing to the application backend. Ask submits the edited text. Typed input works independently.
4. Browse the server tree, search files, select a project or specific lines, inspect evidence and follow file and line links. Answers distinguish observed facts, inferences and unresolved references.
5. Review a proposed file with its relative path and full diff. Edit, discard, copy or explicitly apply. A changed draft requires fresh review. Show success only after verifying persisted bytes. Refresh the tree and notify connected clients.
6. On the VM, inspect the file in the editor or Git diff. Continue the conversation by typing without needing microphone access. Changes are ordinary working-tree edits. No remote editor plugin is required for disk changes to appear.

## Web workspace

- Include dashboard, standalone dictation, explorer with search and text preview, scoped chat, document editor with Markdown preview, pending changes, model settings and diagnostics. Support keyboard navigation, readable adjustable type and light/dark themes.
- Use a server-side repository selector. A browser directory picker would select laptop files. Do not require uploading, synchronising or exposing the checkout as a network share.
- Allow multiple repositories per workspace with explicit per-repository grants. Default to one active repository. Require deliberate selection for cross-repository questions. Show scope on every proposal.
- Support Git worktrees, .sln and .slnx, .csproj, legacy .NET Framework, ASP.NET, C#, PowerShell, T-SQL, XML, JSON and Markdown. Exclude generated folders, binaries, secrets, inaccessible and oversized files. Provide incremental rescan, progress and cancellation.
- Start with deterministic project inventory, dependency links, full-text search and cited excerpts. Handle dynamic or unresolved calls explicitly. Embeddings are optional after measuring retrieval quality.
- Generate README files, build instructions, runbooks, dependency lists and Mermaid source. Include evidence links. Support draft creation without AI. Markdown under an approved docs directory is the first writable scope. Root README and other text types need separate explicit policy grants. Never enable executable output by default.

## Speech and IDE clients

Browser Whisper runs from same-origin assets in a worker with remote loading disabled. Include device selection, start, stop, cancel, edit, copy, insert and submit. Release tracks on stop, error and cancellation. A microphone denial must leave typed chat usable.

Ship separate per-user VSIX packages for VS Code and Visual Studio with independent chat panels, workspace mapping, active file and selection actions, citations, draft review and a microphone command. Use direct capture only where supported and permitted. Always provide browser handoff through a signed-in conversation picker or non-secret reference. On the VM display a reference usable on the laptop. Opening the VM browser alone cannot solve missing microphone redirection. Recheck user and workspace rights on resume. No audio transfer or credentials in links. Keep private settings outside shared editor workspace files.

## Acceptance targets

The product works without Copilot or internet access after asset installation. Missing models disable only affected actions. Separate Windows users cannot discover each other's private workspaces, drafts, conversations or settings. Files written in shared working trees inherit their filesystem visibility. Document that limitation clearly. Only explicitly selected, saved conversation history should persist by default. Offer user-scoped removal of application history and indexes without touching source files.
