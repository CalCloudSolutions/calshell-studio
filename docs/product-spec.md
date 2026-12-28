# CalShell Studio product specification

Agreed identity and direction, 2026-12-03. This document describes the target product; consult feature-status.md for what is implemented and validated.

## Identity

| Item | Decision |
| --- | --- |
| Product | CalShell Studio |
| Short name | CalShell |
| Description | A PowerShell workspace by CalCloud |
| Executable | CalShell.exe |
| Repository | CalCloudSolutions/calshell-studio |
| Visibility | Public, explicitly requested by the owner |
| AI feature | Script Assist |
| Website | https://CalCloud.me |

The name received a preliminary public-search check, not trademark or domain clearance. No separate domain is required for the first version.

## Purpose

A lightweight, familiar Windows PowerShell workbench for editing, reviewing, and deliberately executing administrative scripts. GitHub provides source history, collaboration and distribution. Scripts execute in local PowerShell processes unless a later explicit remote-session feature is used.

## Platform and architecture

- Windows x64 is the initial target.
- C#/.NET 10 LTS, WPF, and AvalonEdit provide the native editor.
- Separate persistent processes host PowerShell 7 and Windows PowerShell 5.1.
- Engine selection is independent of the editor's own runtime version.
- The editor offers native PowerShell 7 command and parameter completion using a separate profile-free engine with its built-in modules. PowerShell Editor Services is the target for richer language features. Its 5.1 support is best-effort, so parity requires a dedicated compatibility gate.
- Git and AI are optional integrations. Local files are ordinary files, not a proprietary database.

## Required editor behavior

- Multiple file tabs with clear dirty state and close/save prompts.
- Open/save/save-as, highlighting, line numbers, find, and keyboard navigation.
- F5 executes the saved current script; F8 executes the selection or current line.
- Preserve existing encoding and line endings; warn before lossy conversion.
- Retain unsaved document recovery separately from live execution sessions.
- Light, dark, and follow-system appearance, including dialogs and output areas.
- The active engine, session state, and working folder must stay visible.

## Sessions and execution

- A session owns its variables, imported modules, working directory and live objects.
- Documents and sessions are separate concepts; opening a document need not start an engine.
- Engine switching never silently transfers authentication or state.
- Start with profiles disabled and respect operating-system/app-control/execution-policy decisions.
- Distinguish output, error, warning, verbose, debug, information and prompt messages.
- Support cooperative cancellation; explicitly report when forced termination loses session state.
- Stop is not rollback. Commands may already have made changes.
- Interactive prompts and native-terminal compatibility must be tested independently.
- No automatically elevated sessions. Any future elevation must be explicit and visibly labelled.

## Workspace explorer

Open local folders and cloned repositories. The initial explorer must be bounded, load folders on demand, avoid recursive reparse-point traversal, and handle access-denied paths without crashing. Later work includes filename/content search, favourites, pinned workspaces, and useful command/snippet collections.

Opening a folder resets trust. Ordinary local folders allow manual runs. Git actions, repositories, network locations and uncertain paths require explicit trust. Review scripts before execution. A workspace label is not evidence of the actual signed-in tenant.

## GitHub integration

- Separate application source from personal script libraries and client workspaces.
- Clone a GitHub repository to an explicit local folder.
- Use installed Git and Git Credential Manager; never collect GitHub passwords.
- Show branch, sanitized remote, modified/untracked/conflicted files, and staged state.
- Show diffs before staging and committing.
- Keep Save, Commit, Push, Fetch, and Pull separate.
- Use fast-forward-only Pull initially. Do not silently reset, merge, force-push or discard work.
- Do not automatically run repository hooks, tests, profiles or tasks.
- Use Windows CI with explicit PS7 and PS5.1 execution checks.
- Publish versioned artifacts and eventually signed releases with verified updates.

## Script Assist

Initial optional provider: the OpenAI Responses API with the user's own key and configured model. The provider interface must allow future approved Azure OpenAI/Foundry, Copilot SDK and genuinely local inference adapters.

Useful actions: explain selection; draft a script; review compatibility; improve error handling; diagnose an explicitly included error; write help/examples; suggest tests; and advise on operational risk.

Required boundaries:

- No AI calls before configuration and an explicit request.
- Preview the exact text and task to be transmitted.
- Include only the selected code and explicitly chosen context; do not automatically include a whole repository, terminal history, profiles or other clients' files.
- Show proposed changes for review. Applying an edit does not run it.
- Reject applying a stale edit if the original document or selection changed.
- Store credentials in protected per-user Windows storage, outside workspaces.
- Support cancellation and bounded responses. Do not silently retry billable calls.
- AI risk review is advisory; it cannot prove correctness, confidentiality or read-only behavior.
- API provider data retention, permissions and billing remain separate considerations.

## Later product features

Command explorer and parameter forms; PowerShell Editor Services diagnostics and debugging; Pester integration with explicit execution; richer workspace profiles; structured object viewing/export; remote SSH/WSMan sessions; verified runtime update checks; signing and a verified application updater.

## References

- [Iseberg feature/workflow reference](https://github.com/adamdriscoll/iseberg)
- [PowerShell releases](https://github.com/PowerShell/PowerShell/releases)
- [PowerShell Editor Services](https://github.com/PowerShell/PowerShellEditorServices)
- [AvalonEdit](https://github.com/icsharpcode/AvalonEdit)
- [Git Credential Manager guidance](https://docs.github.com/en/get-started/git-basics/caching-your-github-credentials-in-git)
- [Microsoft Copilot SDK](https://github.com/microsoft/copilot-sdk)

The initial source is independently implemented. No Iseberg source is vendored or silently relicensed.
