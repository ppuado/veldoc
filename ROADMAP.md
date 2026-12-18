# Implementation and acceptance plan

Use a clean fictional Windows checkout for tests. Record commit, host, available RAM, CPU count, model revision and exact commands. Preserve a distinction between automated checks and manual validation.

## Harness sequence

1. Establish dual HTTPS Kestrel, asset preparation with automatic Windows proxy detection and offline checks. Verify on the VM.
2. Benchmark staged Qwen on fictional documentation and tool-selection cases before adding another runtime.
3. Implement a per-session repository catalogue and bounded read-only tools. Test two concurrent windows, revoked grants and ambiguous package versions.
4. Integrate evidence-backed usage drafts, manual procedures and reviewed knowledge with source links and stale-edit checks.
5. Exercise the same workflow on VS Code CPU and browser CPU, WASM and compatible WebGPU profiles. Verify cancellation and offline operation.

See [PROGRESS.md](PROGRESS.md) for earlier checks. Live SQL metadata and source changes are deferred.

## Original acceptance references

| Stage | Deliverable | Pass condition |
| --- | --- | --- |
| 1 | Browser to checkout | Authenticated tree, text preview, deterministic inventory draft and reviewed Markdown creation work without models. A second create cannot overwrite a file. |
| 2 | Shared VM and IIS | Laptop reaches the approved HTTPS site. VM editor sees the file in its own working tree. A second Windows identity cannot read the first user's private state. |
| 3 | Dictation | Base.en and Small.en switch locally. Record, edit and copy work with external access blocked. Network inspection shows no audio upload. Permission denial leaves typing usable. |
| 4 | Repository evidence | Incremental SQLite index, project inventory, Roslyn, PowerShell AST, ScriptDom and search return real sample paths and lines. No scanned code executes. |
| 5 | Local chat | Two ONNX profiles tested separately. Stream, cancel, unload and switch without restarting. Ground answers in selected evidence. A missing model leaves browsing and dictation intact. |
| 6 | Documentation changes | Dictation to draft to reviewed create or update. Stale edits are rejected, including a saved external VS Code edit after preview. No force reload. |
| 7 | VS Code | Per-user extension resumes the browser thread, accepts selection and typed chat, follows citations and supports laptop microphone handoff. |
| 8 | Visual Studio | Separate per-user package passes the same workflow. Neither package appears for a second normal Windows account. |
| 9 | VM release | Restore from approved NuGet access, build from transferred source, stage pinned assets and verify offline with no GPU or separate services. Publish measured limits and remaining failures. |

## End-to-end rehearsal

Use a fictional Inventory solution containing a web endpoint, worker, SQL procedure and PowerShell launcher. Include a decoy with a similar name and a dynamic call with an unknowable target. Maintain an answer key outside the indexed fixture.

1. Open the fixture on the VM. Disable microphone redirection. Connect from the laptop with the same authorised account.
2. Dictate “Which script starts the worker? Cite the path and draft docs/startup.md.” Verify recording stops, text remains editable, and Copy makes no request containing the transcript.
3. Submit and inspect citations against the answer key. Require the dynamic target to be marked unresolved. Reject one draft and verify a clean working tree.
4. Approve a second draft once. Check the on-disk bytes, Git status and editor view. Retry Apply and verify one change only.
5. Preview an update. Save a competing edit in VS Code. Applying the old preview must return conflict and preserve the editor's bytes.
6. Resume the thread in both IDEs. Ensure handoff references reveal no source content to a different account. Test with an unavailable microphone and disconnected client.
7. Repeat the same queries on both models with the same evidence and token budget. Record cold load, time to first token, tokens per second, peak working set, CPU, citation accuracy and unsupported claims. Select the VM default from those results. Add embeddings only if a measured search gap justifies them.
