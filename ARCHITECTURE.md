# Architecture and contracts

## Harness target design

Keep an authorised catalogue of individual checkouts under the two grouping directories. Scanning the parent must never grant access. Pin the target repository by ID per conversation and VS Code window. A second window has its own target, evidence, progress, cancellation and pending reviews. Keep protected chats under the target's `.codeassistant/context/chats` and shared models in `assets`.

Follow direct project references and match NuGet package IDs and versions against permitted metadata without running builds or imports. Cite repository, file, lines and version. Flag ambiguous or missing matches. Keep additional roots read-only and verify access on every tool call. Store approved business terminology and manual procedures separately from inferred facts in target-specific `.codeassistant` guidance through a dedicated reviewed workflow.

Use one tool catalogue with validated arguments, bounded results, step and token limits, cancellation and duplicate detection. Allow automatic read-only investigation. Keep tool execution and proposal validation on the server. Separate model generation from orchestration so browser workers and embedded CPU inference can use the same contracts. VS Code uses server CPU. Start with staged ONNX profiles. Only reviewed Markdown under the target docs folder is in scope for document edits.

Start with SQL scripts. A future metadata provider must use the requesting user's database permissions, verify identity delegation where needed and restrict server, database and queries. Never fall back to the host account.

## Implemented web deployment

The [IIS guide](docs/IIS.md) describes the supported personal and shared Windows modes. The site resolves the authenticated SID to its configured workspace, protected conversations, proposals, model preferences and syntax index. One CPU generation runs at a time. Each account can keep one model loaded until idle expiry. The SQLite cache stores protected parser output keyed by account, root, path and verified content version. Current text is read through the checkout boundary. The browser consumes newline-delimited chat snapshots and uses an authenticated change cursor per root. The VS Code package builds independently.

## Deployment

One ASP.NET Core process hosts Razor Pages, versioned HTTP endpoints and authenticated long-poll notifications. Kestrel defaults to loopback HTTPS with authenticated personal access. For laptop access use [dual Kestrel](docs/Kestrel.md). Optionally use IIS with Windows Authentication, anonymous access disabled and a site-specific user allowlist. Use a dedicated low-privilege app pool identity with explicit NTFS permissions. Browser identity and process identity are distinct. Enforce application grants even when the process can see more. Keep state outside both web root and repository. Explicitly separate authorised static speech assets from private server model storage.

Use Windows identity SID as the stable owner key. Scope workspaces, SQLite records, event subscriptions and reconnect cursors by identity and grants. Protect writes with antiforgery tokens for browser auth, same-origin restrictions and host validation. Do not trust identity headers, client paths, query-string bearer tokens or arbitrary origins. IDE clients use authenticated HTTPS with their own credentials or an approved user-bound pairing flow. Do not store tokens in checked-in settings. Recheck rights before returning stream data.

## API sketch

All routes start with /api/v1. Identifiers are opaque. Names and paths are relative display values. The server maps a repository ID to a configured root and checks access on every operation.

| Method and route | Contract |
| --- | --- |
| GET /workspaces | List permitted workspaces and repository capabilities |
| GET /repos/{r}/tree | Bounded listing under a validated directory ID |
| GET /repos/{r}/files/{f} | Text, limited line range, version hash and truncation flag |
| POST /repos/{r}/scans | Return a cancellable job ID |
| POST /repos/{r}/search | Return ranked file IDs, snippets, line numbers and versions |
| POST /conversations | Start a user-owned thread with explicit scope |
| POST /conversations/{c}/messages | Submit reviewed text and optional references, return job ID |
| GET /conversations/{c}/events | Resume after a cursor, with authorised updates (design target) |
| POST /repos/{r}/proposals | Validate relative destination and text, return immutable preview |
| POST /repos/{r}/proposals/{p}/apply | Apply reviewed digest with idempotency key |
| POST /jobs/{j}/cancel | Cancel authorised scan or generation |
| GET /models | Report allowed installed profiles and readiness |

A proposal stores owner, repository, checkout identity, operation, normalised relative path, expected original SHA-256 or absent marker, exact proposed bytes, review digest, expiry and state. Bind the digest to all material fields. Editing creates a new version and invalidates old review. Apply accepts no replacement body or target path. Return 409 on stale state and show a regenerated diff. Repeated requests return the recorded result without applying twice. Send repository change events only after successful persistence. Keep audit metadata minimal.

## Filesystem boundary

- Validate reads and writes against a canonical local root. Reject rooted, drive-relative, UNC, device, traversal, alternate stream, reserved-name and ambiguous Windows paths. Reject reparse points, junctions, unexpected hard links and unsafe ancestors. Guard against path swaps at use time with verified handles or refuse the operation. Never rely solely on string prefix tests.
- Start with create-only UTF-8 Markdown in an existing approved docs folder. Stage safely on the same volume, publish without replacement and remove temporary content after failure. Handle competing creates and retries.
- For updates, revalidate owner, permissions, expiry, checkout, file identity and hash immediately before committing. Serialise competing application writes. Preserve encoding and line endings. Protect against external changes during replacement and retain recovery data outside the repo. If safe replacement cannot be established, keep the draft and offer Copy. Unsaved editor buffers are invisible to the server. Warn before applying and never force an editor reload.
- Treat files as hostile input. Disable XML external entities and DTDs. Skip secrets and sanitise excerpts before indexing, prompting or preview. Do not dereference Git worktree pointers outside approved metadata access. No automatic project evaluation.

## AI execution

Use Microsoft.ML.OnnxRuntimeGenAI CPU in process. One generation at a time, bounded queue, cancellation, 4,096 tokens initial combined budget including output and idle unloading. Store per-model tokenizer, prompt format, stop tokens, asset manifest and tested runtime version. Validate profiles and run a short smoke test before activation. Release previous sessions before loading replacements. Surface actionable errors and allow recovery to the previous profile.

| Role | Candidate source |
| --- | --- |
| General | [Phi-4 Mini CPU INT4](https://huggingface.co/microsoft/Phi-4-mini-instruct-onnx/tree/main/cpu_and_mobile/cpu-int4-rtn-block-32-acc-level-4) |
| Code | [Qwen2.5-Coder 7B community conversion](https://huggingface.co/elbruno/Qwen2.5-Coder-7B-Instruct-onnx/tree/main) |
| Browser speech | [Base.en](https://huggingface.co/Xenova/whisper-base.en) and [Small.en](https://huggingface.co/Xenova/whisper-small.en) |

These links identify candidates. Pin tested revisions and verify native runtime compatibility, dependencies, checksums and redistribution terms before release. Keep download tooling separate from runtime. Never assume a generic ONNX file is a complete GenAI profile.
