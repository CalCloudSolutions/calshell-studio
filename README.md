# CalShell Studio

MSIX development packaging: see [Microsoft Store packaging](docs/msix-packaging.md) for the unsigned self-contained x64 candidate, retained portable ZIP, automated checks and outstanding installation/certification tests. No Store submission or publication is performed by CI.

**A PowerShell workspace by CalCloud.**

A native Windows scripting workbench with separate PowerShell 7 and Windows PowerShell 5.1 sessions, a local script explorer, explicit Git workflows, optional Script Assist, and light, dark, and system appearance.

**Status: 0.1.0-alpha.1 - foundation implementation.** This is an early development build, not a production-ready replacement for an established PowerShell editor. Check the actual [Windows build results](https://github.com/CalCloudSolutions/calshell-studio/actions) before downloading an artifact. A successful CI build does not replace manual Windows UI and administration-workflow validation.

## Design principles

- Local editing and execution work independently of GitHub and AI.
- Each PowerShell engine runs in its own persistent process. Switching engines does not transfer variables, modules, or authenticated connections.
- Saving a file, committing it, pushing it, and executing it are separate user actions.
- Workspaces start untrusted. Trust is a user decision, not proof that a script is safe.
- AI sees only the explicitly prepared context. Suggestions never run automatically.
- The application starts with the current user's permissions. It does not elevate itself or bypass execution policy.

## Foundation scope

The repository contains the Windows application, execution bridge, Git and OpenAI integration services, documentation, and a Windows smoke-test/build workflow.

| Area | Initial implementation target | Follow-on work |
| --- | --- | --- |
| Editing | Tabs, open/save, line numbers, PowerShell highlighting, F5/F8 | PSES completion, navigation and diagnostics |
| Engines | Installed PowerShell 7 and OS-provided Windows PowerShell 5.1 | Additional explicitly configured installations; update UI |
| Sessions | Persistent variables, output streams, prompts, cancellation and restart | Full terminal/ConPTY support and remoting |
| Workspace | Local folders, bounded explorer, explicit trust, document recovery | Search, favourites, workspace profiles |
| Git | Status, diff, explicit stage/commit/fetch/pull/push, HTTPS GitHub clone | Repository picker and pull-request integration |
| Script Assist | Optional OpenAI selected-code assistance and proposed edits | Approved Azure, Copilot SDK and local-model adapters |
| Appearance | Light, dark, and system themes | Accessibility audit and UI polish |
| Distribution | Windows build artifacts | Signed installer, verified updater and stable releases |

The [feature status](docs/feature-status.md), [product specification](docs/product-spec.md), and [roadmap](docs/roadmap.md) distinguish this foundation from the complete target product. Advanced debugging and IntelliSense are not represented as working features in this alpha.

## Requirements

- A supported Windows x64 desktop environment.
- .NET 10 SDK for building from source, or .NET 10 Desktop Runtime for the framework-dependent portable artifact.
- A separately installed, supported stable PowerShell 7 runtime for modern sessions.
- Windows PowerShell 5.1 for legacy sessions.
- Git for Windows with Git Credential Manager for GitHub operations.
- An OpenAI API account, model ID, and personal API key only if Script Assist is enabled.

PowerShell is deliberately not embedded in the application. Runtime versions can be maintained independently. The latest stable PowerShell release verified during initial planning was 7.7.0 on 2026-12-03; consult the [official releases](https://github.com/PowerShell/PowerShell/releases) for current versions.

## Build

From a reviewed checkout on a Windows development machine:

```powershell
# CHANGE: restores build dependencies and writes local build/test/package outputs.
# No system configuration or execution-policy change is performed.
.\build.ps1
```

See [building and validation](docs/building.md) for prerequisites, output paths, test coverage, and limitations. CI runs only synthetic fixtures, not client administration scripts.

## Working safely

Scripts run with the account's permissions. Separate processes, workspace trust, static analysis and AI advice are not security sandboxes. Stop cannot undo operations already completed.

Keep application source, reusable scripts, and client-specific work in separately authorized repositories. Do not add secrets, private tenant exports, credentials, or customer information to this public repository. Cloning or opening a workspace must not automatically execute its code.

Credentials and recovery data belong in per-user protected application storage, never alongside the scripts. Do not paste API keys into issues or chat. Review exactly what is sent to an AI provider; see [security and privacy](docs/security-and-privacy.md).

## Project links

- [Roadmap](docs/roadmap.md)
- [Architecture](docs/architecture.md)
- [Initial validation record](docs/validation.md)
- [Git and script workspaces](docs/github-workflow.md)
- [Security reporting](SECURITY.md)
- [Contributing](CONTRIBUTING.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)
- [CalCloud](https://CalCloud.me)

## Licensing

The project owner has not yet selected a license for original CalShell Studio code. Public repository visibility is not an open-source license grant. See [LICENSING.md](LICENSING.md). Third-party components retain their own licenses.

CalShell Studio is an independent application. PowerShell, GitHub, and the referenced provider names belong to their respective owners; their mention does not imply endorsement.
