# Codex implementation prompts

These are the original implementation prompts. Resume from [PROGRESS.md](PROGRESS.md) and the revised [web-first roadmap](ROADMAP.md). Preserve working functionality and defer IDE integrations. Review each diff and run platform-specific checks before marking behaviour verified.

## First task

```text
Read AGENTS.md, SPECIFICATION.md, ARCHITECTURE.md and ROADMAP.md. Implement stage 1 now. Produce source, tests and run instructions, not a plan. Preserve existing work.

Create CodeAssistant.slnx with .NET 10 ASP.NET Core Razor Pages, a shared core library and xUnit tests. Use HTTPS Kestrel on loopback and authenticated Windows access for the current explicitly configured user. Test identities must exist only in the test host. Document the local setup and exact Visual Studio launch profile and CLI commands. Fail closed when authentication is missing.

Create a fictional Inventory fixture with a solution, C# project, PowerShell launcher, SQL file and existing docs directory. Provide a repeatable way to copy the fixture to an isolated working folder and register it in private user configuration. Do not permit client-supplied absolute paths.

Build a working page with a repository selector, file tree, text preview, editable Markdown draft, before/after review and explicit Apply. Back it with /api/v1 endpoints shared by future clients. Show a real file and project inventory generated from the sample without AI. Default to read-only. Configure a create-only grant to the sample docs directory for the walkthrough. Implement immutable previews, no-overwrite creation, refresh, cancellation and a useful conflict message. Never simulate a model.

Test anonymous and wrong-user denial, cross-repository access, traversal, unsafe Windows paths and reparse points, blocked file types, CSRF, draft tampering, expired review, competing creates, retries, rejection without disk effects and exact successful bytes. Include a real filesystem integration test. Run restore, build and tests where available. Give me the precise browser and VS Code steps to verify one approved file in the same checkout. Report skipped checks and actual results. Do not push or publish.
```

## Subsequent tasks

Use the following instruction with one row at a time.

```text
Read AGENTS.md and the product, architecture and roadmap documents. Inspect the current implementation and complete the requested stage. Reuse the existing API and permission checks. Add regression tests, update setup instructions and run the full available suite. Report exact outcomes, blocked checks and manual verification steps. Do not mark untested scenarios passed or push changes.
```

| Stage | Append this task |
| --- | --- |
| 2 | Implement IIS deployment, owner-scoped SQLite state, authentication and grants, authorised change notifications and a two-account test. Write an IIS runbook covering identity, ACLs, HTTPS, recycling and remote browser validation. |
| 3 | Implement offline browser Whisper transcription in a worker, both speech profiles, editable dictation and Copy. Create a laptop asset-preparation script and manifest. Test offline loading and denied microphone access. |
| 4 | Implement the cancellable index and safe language parsers. Include test fixtures with unresolved calls, secrets and hostile content. Return versioned evidence with line ranges. |
| 5 | Add embedded ONNX CPU generation, model manager, two profiles, streaming, retrieval, benchmark harness and owner-scoped resumable conversations. Label untested conversions honestly. |
| 6 | Connect typed and dictated requests to cited Markdown proposals. Implement guarded updates, stale-review conflicts, recovery and the two-client rehearsal. No autonomous writes. |
| 7 | Build an independently packaged per-user VS Code extension with typed chat, editor context, citations, change review and browser dictation handoff. Test with microphone redirection disabled. |
| 8 | Build the equivalent per-user Visual Studio VSIX separately. Document supported IDE versions, packaging and normal-user isolation tests. |
| 9 | Run the release rehearsal, document staged dependencies and verified model versions, add CI for synthetic fixtures and report resource measurements on the CPU-only VM when available. |
