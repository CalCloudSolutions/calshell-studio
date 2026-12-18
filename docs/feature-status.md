# Feature status

Snapshot: 2026-12-03, version 0.1.0-alpha.1.

**The initial Windows build and automated engine checks passed.** [Run 1](https://github.com/CalCloudSolutions/calshell-studio/actions/runs/47160950956) compiled source commit `f1fd98c655d0d2a635844aee71417e48236f75e4`, passed the offline harness and real PowerShell 7.7.0 / Windows PowerShell 5.1 checks, and uploaded the portable alpha artifact. Manual Windows UI, live Git authentication, live AI and production acceptance remain outstanding. See the [validation record](validation.md) and the actual commit's [Actions run](https://github.com/CalCloudSolutions/calshell-studio/actions).

## Implemented in the source

| Area | Included | Current limits |
| --- | --- | --- |
| Native application | .NET 10 WPF, AvalonEdit, CalShell identity | Windows x64 is the initial target; performance is not yet measured |
| Editor | Multiple tabs, open/save/save-as, dirty-state prompts, syntax highlighting, line numbers, search, zoom and PowerShell 7 cmdlet/parameter suggestions | Suggestions use the engine's built-in modules; PSES navigation, diagnostics and debugging are planned |
| File integrity | Encoding preservation, new UTF-8 BOM scripts, file-change detection, atomic replacement of existing files | Manual Windows validation of metadata and unusual encodings remains required |
| Recovery | User-scoped Windows-encrypted dirty-document recovery | Does not restore live sessions, authenticated connections or console history |
| Appearance | Light, dark and system themes | Manual contrast, high-contrast and screen-reader audit remains required |
| Explorer | Local folders and cloned repositories, lazy directory expansion | Bounded listings; reparse-point directories are skipped |
| Engines | Discovery of installed PS7 and OS-provided Windows PowerShell 5.1 | Known installation paths only; no bundled runtime or automatic installer |
| Sessions | Separate persistent engine processes, output streams, Read-Host and credential/choice prompts | No full-screen/native-terminal emulation or remote-session UI |
| Run controls | F5 saved-file execution; F8 selection/current line; console commands; stop/restart | Saved files are dot sourced; Stop cannot undo completed operations |
| Workspace trust | New workspaces begin untrusted; explicit execution/integration actions | Trust and separate processes are not security sandboxes |
| Git | Status, staged/unstaged diff, selected-file stage, commit, fetch, fast-forward-only pull, push, clone | One HTTPS github.com origin; Git for Windows and GCM required; no SSH/custom hosts |
| Git boundaries | Hooks, external diff, textconv and content filters disabled; signed-commit requirements respected by declining unsupported commits | Filter/LFS workspaces and required signing need an existing Git client; clone/pull warnings explain this |
| Script Assist | Optional OpenAI Responses API, request preview, prompt-only drafts, selected-code explanation, review and replacement | API access and billing required; no other provider adapter yet |
| AI edits | Review proposed code, copy a command, open a draft tab, or apply a replacement with stale-document checks | Execution remains a separate user action |
| Secret storage | DPAPI current-user storage outside script directories | Does not protect against malicious code already running as the same Windows user |
| Build pipeline | Windows restore/build, offline checks, real PS7 and 5.1 smoke checks, portable ZIP and SHA-256 | Initial CI passed; artifacts are unsigned development builds |

## Automated coverage passed in CI

The smoke harness runs synthetic fixtures. It checks engine identity, session persistence and isolation, output streams, streamed volume, saved-file path semantics, plain/secure/cancelled prompts, overlapping execution rejection, stopping and error recovery. Offline checks cover Git output parsing, clone URL restrictions, credential redaction and AI replacement parsing.

These checks do not substitute for UI acceptance testing, live Git Credential Manager authentication, actual GitHub push/pull, a live billed AI request, enterprise application-control validation or realistic performance measurements. No production credentials or client scripts belong in CI.

## Planned, not implemented

- PowerShell Editor Services hover, navigation, diagnostics and formatting.
- Debug adapter, breakpoints, watches, stepping and call stack.
- Command explorer, parameter forms, richer snippets and Pester UI.
- Remote SSH/WSMan sessions, full terminal/ConPTY support and structured object views.
- GitHub repository picker, pull-request integration and broader Git transports.
- Azure, Copilot SDK and verified local-model adapters.
- Signed distribution, verified application updates, runtime management and measured performance targets.

See [roadmap](roadmap.md) for the release gates. There is no claim of complete ISE or Iseberg feature parity.
