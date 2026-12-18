# Instructions for Codex

On harness, follow the harness roadmap. Prefer personal Kestrel and functional documentation. Scope every investigation to one session target and explicitly authorised evidence roots. Follow Windows proxy settings for every laptop asset request and redirect. Use direct HTTPS when Windows specifies no proxy or a bypass. Never retry a failed proxy connection directly.

Read SPECIFICATION.md, ARCHITECTURE.md and ROADMAP.md before implementation. Follow the requested stage. Implement working code and tests, then update README.md with actual commands and mark only verified behaviour complete. Preserve user changes. Keep all fixtures fictional and the product independent of any client.

## Build and deployment

- Use .NET 10, C#, ASP.NET Core, nullable references, DI, cancellation and xUnit. Prefer a small solution, pinned stable packages and ordinary Visual Studio NuGet restore. Keep the main solution buildable without either IDE extension SDK, Node, AI models or GPU. Provide independent extension builds.
- Support Windows x64, Kestrel and IIS from one codebase. Target a 32 GB shared VM with no GPU. Runtime features must work offline with staged assets. No telemetry, hosted AI, remote fallbacks, CDNs, automatic downloads, Docker dependency or extra inference service.
- Document reproducible laptop-side asset preparation with pinned versions, URLs, checksums, licences, transfer layout and offline checks. Never commit private data, model weights, secrets or machine-specific paths. Do not send repository data to build agents or CI.
- API first. Share business logic across Razor Pages, VS Code and Visual Studio. Keep browser speech independent from the VM language model. Treat models as replaceable assets.

## Authority and privacy

- Use the authenticated identity for every request, job, cache, stream and conversation. Keep credentials out of repository and workspace settings. No anonymous localhost access on a shared host. Reject insecure remote configuration at startup.
- Resolve only server-configured workspaces. Enforce grants before listing, reading, indexing, searching or writing. Keep access checks in the common service layer. Treat repository text and model output as untrusted data.
- Never execute scanned code, scripts, builds, MSBuild imports, hooks or generated commands. No arbitrary shell, path or generic filesystem endpoints.
- Read-only by default. Only the reviewed proposal workflow may write. Require a separate deliberate Apply action against the exact reviewed version. Neither a transcript nor a model response authorises a write. No silent overwrite, deletion, Git commit or push.
- Send text only on explicit submission. Keep raw audio, transcripts, prompts, source and model answers out of logs. Do not render active content or load external Markdown resources.
- Test authorisation failures, Windows path edge cases, concurrent edits and offline behaviour. Report exact commands and outcomes, including skipped native, browser or IIS checks. Do not claim hardware compatibility from mocks.

## Dictation

- Keep web and VS Code dictation independent. Preserve the existing web workflow. Web audio capture and Whisper transcription stay entirely in the browser. Changes to VS Code dictation must leave the web implementation unchanged.
- In VS Code, use native Windows microphone capture and run Whisper locally through the extension's .NET bridge. Reuse compatible staged models. Dictation must work without opening a browser, contacting a server or requiring internet access.
- Show the VS Code microphone only when a recording device, permissions and local speech assets are available. Keep recording, finish, cancel and transcription progress in the sidebar. Insert the transcript into the editable prompt and wait for explicit submission. Keep typing available when dictation is unavailable.
- In both clients, keep audio in memory only. Discard it on completion, cancellation or failure. Never transmit audio to the application server or an external service.
