# CalShell Studio

[![Get CalShell Studio from the Microsoft Store](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9PJ5JX65220H)

**[Download free from the Microsoft Store](https://apps.microsoft.com/detail/9PJ5JX65220H)** · Windows x64 · [Privacy policy](PRIVACY.md)

**A PowerShell workspace by CalCloud.**

A native Windows scripting workbench with separate PowerShell 7 and Windows PowerShell 5.1 sessions, a local script explorer, explicit Git workflows, optional Script Assist, and configurable themes and text size.

**[Source version 1.1.2.0](CHANGELOG.md)** adds independent session tabs, optional tenant connections, wrapped console output with copy and export, and a restart prompt after a verified PowerShell 7 upgrade. The Microsoft Store version can differ during certification and rollout. Check your installed version under **Help > About CalShell Studio**.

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
| Editing | Tabs, open/save, PowerShell highlighting and PowerShell 7 suggestions with Ctrl+Space, F5/F8 | PowerShell Editor Services navigation and diagnostics |
| Engines | Installed PowerShell 7 and OS-provided Windows PowerShell 5.1 | Additional explicitly configured installations |
| Sessions | Concurrent client tabs, variables, output streams, prompts, cancellation and restart | Full terminal/ConPTY support and remoting |
| Workspace | Local folders, bounded explorer, explicit trust, document recovery | Search and favourites |
| Git | Status, diff, explicit stage/commit/fetch/pull/push, HTTPS GitHub clone | Repository picker and pull-request integration |
| Script Assist | Optional OpenAI script and command drafting, selected-code explanation and review, and proposed edits | Approved Azure, Copilot SDK and local-model adapters |
| Appearance | Light, dark, and system themes | Accessibility audit and UI polish |
| Distribution | [Microsoft Store](https://apps.microsoft.com/detail/9PJ5JX65220H) and portable ZIP builds | Signed installer, verified updater and stable releases |

The [feature status](docs/feature-status.md), [product specification](docs/product-spec.md), and [roadmap](docs/roadmap.md) describe the current feature set and the planned language services.

## Requirements

- A supported Windows x64 desktop environment.
- .NET 10 SDK for building from source, or .NET 10 Desktop Runtime for the framework-dependent portable artifact.
- A separately installed, supported stable PowerShell 7 runtime for modern sessions.
- Windows PowerShell 5.1 for legacy sessions.
- Git for Windows with Git Credential Manager for GitHub operations.
- An OpenAI API account, model ID, and personal API key only if Script Assist is enabled.

CalShell uses separately installed PowerShell engines. Consult the [official PowerShell releases](https://github.com/PowerShell/PowerShell/releases) for current versions.

## PowerShell 7 updates

At launch CalShell checks the public PowerShell release feed on GitHub in the background. It compares the latest stable PowerShell 7 version with the newest supported engine found under Program Files or registered in the standard WindowsApps directory. Offline failures are silent at startup. Use **Help > Update PowerShell 7** for a manual check, including a version you previously ignored.

**Later** defers the prompt to the next launch. **Ignore this version** skips that release. In a standard window, **Update** downloads the official PowerShell MSIX bundle from GitHub and verifies its size and SHA-256 against the release metadata. Windows App Installer opens for your confirmation. Check the publisher is Microsoft Corporation. If CalShell cannot verify the download, it offers the official release page instead. Administrator windows use the release page directly.

Save your work and finish running commands before updating. Return to CalShell when the installer finishes. With CalShell active and all tabs idle, it checks for local installation changes every five seconds. Once a newer PowerShell 7 engine starts successfully, choose **Restart CalShell** or **Later**. If you defer, **Help > Restart CalShell** reopens the prompt. Cancelling the installer alone won't trigger a restart.

Restarting prompts you about unsaved scripts and restores saved tab profiles. It ends live sessions, clears their variables and output, and may require you to sign in again. An MSIX installation can coexist with an MSI installation. Check the **Engine** picker in each tab after restarting, especially if you previously selected an older engine. See [Microsoft's PowerShell installation guidance](https://learn.microsoft.com/en-us/powershell/scripting/install/install-powershell-on-windows).

## Console output

Long lines wrap to the available width. **Copy all** copies the current session and engine's entire displayed buffer, even if you selected just part of it. **Export** saves the same snapshot to a UTF-8 text file. Neither action inserts visual line breaks into the text. Earlier output removed by the console's size limits cannot be recovered by exporting. Use **Clear display** to empty the displayed buffer without ending the session. Review output for sensitive information before sharing.

## Appearance and Script Assist

Choose **View > Theme** to change the colour scheme. **Terminal Green** pairs green text with dark surfaces. Use **View > Text size** or press **Ctrl++**, **Ctrl+-**, or **Ctrl+0** to enlarge, reduce, or reset text across the editor, console, and app controls.

The client tabs sit directly below the menu. Use **Ctrl+B** to hide or restore the sidebar and **Ctrl+J** to hide or restore the console for the current client. Both options are in **View**. Hiding the console keeps the session running. Select **Variables** to open the sidebar again.

To connect Script Assist, open the panel and follow **Connect OpenAI**. Create an [OpenAI project API key](https://platform.openai.com/api-keys), check your [API billing](https://platform.openai.com/settings/organization/billing/overview), and enter a [Responses API model ID](https://platform.openai.com/docs/models) available to your project. Paste the key into the masked **API key** field. Choose **Draft command**, describe a task, select **Preview request**, then use **Send preview to OpenAI** when ready.

## Client sessions

1. Use **+ New Session** (Ctrl+T) to create Session_1, Session_2 and so on. Double-click a tab or choose **Rename** for a client label. Ctrl+Tab and Ctrl+Shift+Tab switch sessions. Each has its own document tabs.
2. Open a folder in each client. Review it before granting trust. Each client gets independent editor state, variables, prompts, console output and PowerShell processes. A command can run in each client at the same time. Within one client, run one command at a time. **Stop** and **Restart** affect the selected client and engine.
3. Open **Connection**, enter the tenant ID and select **Connect**. Enter an Azure subscription ID to pin it or leave it blank to switch subscriptions within the same tenant. CalShell detects Az.Accounts and Microsoft.Graph.Authentication in the selected engine and signs in through each installed provider. Install at least one separately. A pinned subscription requires Az.Accounts. Graph starts with User.Read. Other services and scopes may require their own login or consent.
4. Confirm workspace trust and complete any sign-in prompts. CalShell checks the connected providers' tenant IDs and any pinned subscription before F5, F8 or console execution. A failed check blocks that command and closes that engine session. A script can still change context during execution. Check the account and active subscription before changes. A provider may require fresh authentication even when a local context exists.
5. **Disconnect** ends this tab's PowerShell processes and clears variables and console output. It keeps the session name, IDs and open scripts. Use **Connection > Use local session** to remove the saved target.
6. Close the application to keep the tabs. On reopening, choose **Trust and connect** in a restored workspace. The Microsoft sign-in flow may reuse an available Windows sign-in or request authentication and MFA. Select **Close tab** (Ctrl+Shift+W) to end that client and forget its profile.

If a Microsoft account picker reports a missing parent window, CalShell retries that provider once using Microsoft's device code flow. Follow the temporary prompt in the requesting session only for a sign-in you started. Never share codes. If your organization blocks that flow, contact its administrator. Tenant checks and any pinned subscription still apply. See [Microsoft Graph authentication](https://learn.microsoft.com/en-us/powershell/microsoftgraph/authentication-commands) and [Azure PowerShell interactive sign-in](https://learn.microsoft.com/en-us/powershell/azure/authenticate-interactive).

The encrypted local profile remembers the display name, folder, engine, selected tab, and optional Microsoft targets. Variables, console output, trust decisions, live processes and authentication tokens are excluded. Network folders may require reopening manually. Renaming is cosmetic. Changing the Microsoft target resets that client's sessions. Leave both services unchecked for manual sign-in.

Client tabs share the Windows account and its access to files, credentials and provider caches. Use separate Windows accounts or VMs where a client requires a security boundary. The external native terminal has its own connection state and runs outside these checks.

## Session variables

Select **Variables** beside the engine selector to open the left sidebar. It lists variables from the selected session, including variables created by commands and scripts. Select a row to inspect its value, or enter a name such as `tenant` and choose **Set variable** in a trusted workspace. Reference `$tenant` in the console, an editor selection, or a saved script. Use the same name to replace or remove it. Long text is shown as a preview, and other value types are listed by name. Close the pane to return to Explorer. Separate clients, engines and windows have their own sessions. Restarting a session or changing the workspace clears its variables.

## Administrator scripts

In the portable edition or the administrator VM test package, choose **Open as administrator** and respond to the Windows UAC prompt. The new window displays **Administrator** in its title and status bar. It starts with a separate PowerShell session. Open the script and explicitly trust its workspace in that window before running it. Use **Close administrator window** to return to the original standard session.

The Store candidate runs with standard permissions. Windows CI builds a separate unsigned VM test package with the elevation capability so it can be tested under the existing VM test identity. Microsoft requires approval for that capability in any Store submission. [Microsoft capability documentation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations)

## Build

For development builds, see [Microsoft Store packaging](docs/msix-packaging.md) for the unsigned MSIX, portable ZIP and automated checks. CI does not publish to the Store.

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
