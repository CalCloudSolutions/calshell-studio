# Architecture

## Structure

| Project or directory | Responsibility |
| --- | --- |
| src/CalShell.App | WPF UI, documents, trust decisions, protected user settings and recovery |
| src/CalShell.Core/PowerShell | Runtime discovery, process lifecycle, request/response routing |
| src/CalShell.Core/Runtime | PowerShell worker bootstrap and host support |
| src/CalShell.Core/Git | Git process integration and parsed repository state |
| src/CalShell.Core/AI | Explicit-context model-provider contract and OpenAI implementation |
| tests/CalShell.SmokeTests | Synthetic real-engine execution checks |
| .github/workflows | Windows build, validation, and portable artifacts |

```mermaid
flowchart TD
    UI["Native editor and workspace"] --> Session["Session manager"]
    Session --> PS7["PowerShell 7 process"]
    Session --> PS51["Windows PowerShell 5.1 process"]
    UI --> Git["Explicit Git actions"]
    Git --> Repo["Local repository"]
    Repo --> Remote["Selected GitHub remote"]
    UI --> Context["Reviewed AI context"]
    Context --> Provider["Configured model provider"]
```

## Client workspaces

StudioWindow owns the ordered profile list, selection, shared appearance settings and the administrator window handle. Each ClientWorkspace owns its documents, folder trust, variable pane, AI previews, completion worker, execution gate, input prompts, engine dictionary and output queues. Switching visibility leaves workers running. One command per client can run concurrently with commands in other clients. The window collects close decisions before shutting down workers.

A stable identifier associates a DPAPI recovery file with each client. The initial client inherits the original single-window draft path. Standard and administrator profiles use separate files. The saved ClientLayout contains only profile metadata. Workspace trust and live processes are recreated explicitly. The optional connection script accepts typed GUIDs, requests process-scoped Microsoft contexts and checks the target before dispatch. This guards against accidental context changes between runs. Scripts themselves can still switch tenants, start other tools or use Windows credentials.

## Execution boundary

The UI must not load the PowerShell 7 SDK and Windows PowerShell 5.1 runtime into the same process. A selected engine is launched from an absolute discovered path. A persistent worker maintains the execution runspace and communicates with the app through a controlled protocol.

The initial bridge is an execution foundation. It is not yet a PSES language/debug adapter. PSES remains the planned implementation for state-aware completion, navigation, analysis and debugging; that integration must preserve the selected-engine/session model and pass its own PS5.1 compatibility tests.

Process separation helps lifecycle and fault handling. It does not prevent scripts from accessing the user's files, network, credentials or APIs. A workspace trust label does not sandbox a runspace.

## UI and data boundaries

The UI owns documents and dirty state. Switching engines must not destroy document contents. Closing or changing a workspace disposes prior sessions rather than implying that client connections have safely transferred.

Long-running process and HTTP work is asynchronous. UI updates are marshalled to the dispatcher and output retention is bounded. Explorer traversal must not follow arbitrary reparse points recursively.

## Git boundary

ProcessStartInfo.ArgumentList carries each Git argument separately. No user-controlled string is evaluated through cmd.exe, PowerShell, or a shell. External diff/text conversion, repository hooks and file-system monitor execution are disabled for app-invoked operations. Workspace trust is still needed because Git configuration and attributes can affect behavior, especially on writes and network operations.

Git Credential Manager handles existing Git authentication. The app does not store GitHub passwords or distribute a shared access token. Remote display text is sanitized to avoid exposing embedded credentials.

## AI boundary

The provider receives a task, explicit code context, engine name and configured model. It has no shell/file-system tool authority. A response is text or a proposed replacement, never a command queue.

The UI retains the original document/range snapshot. Applying a proposal requires an explicit user action and a check that the source text still matches. API credentials remain outside workspaces and are protected by Windows user-scoped encryption.

## Release boundary

The build workflow uses read-only repository permissions. It does not deploy services, access client tenants, or publish a stable release. Portable artifacts are development output. Signed release publishing and update verification are separate later milestones.
