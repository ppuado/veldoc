# CodeAssistant

A self-hosted assistant for exploring and documenting repositories. This is the implementation brief. The application has yet to be generated.

## Start with Codex

1. Create or open a private GitHub repository on your development laptop. Use a clean branch. Copy the six Markdown files into the root, merging any existing README or agent instructions.
2. Open that folder with Codex and run the first prompt in [PROMPTS.md](PROMPTS.md). For a hosted Codex task, commit and push the six files first and select that repository.
3. Run the generated app against its fictional sample. Open the **same sample directory** in VS Code. Create a Markdown draft in the browser, approve it and check the file in the editor.
4. Review the generated diff and tests. Continue through [ROADMAP.md](ROADMAP.md). Keep the source transferable through a normal GitHub source download. Never give a hosted coding agent access to private target repositories.

## How the finished product should work

The laptop browser handles dictation. The ASP.NET Core process on the Windows VM owns the checkout, search index, chat and file changes. The editor on the VM opens the same checkout. No drive mapping, second clone or microphone redirection is required. Laptop access depends on an approved HTTPS route to the host. Standalone dictation and Copy still work if only the speech page is available.

Use Kestrel locally. For remote use, configure IIS with a trusted certificate, Windows authentication and an explicit user allowlist. Ensure the process can read only intended repositories and write only approved output areas. Keep databases and models separate from source. Browser previews and answers can contain private source, so use an authorised laptop.

See [SPECIFICATION.md](SPECIFICATION.md) for workflows, [ARCHITECTURE.md](ARCHITECTURE.md) for interfaces and [AGENTS.md](AGENTS.md) for coding rules.
