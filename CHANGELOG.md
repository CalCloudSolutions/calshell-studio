# Changelog

## 1.2.0.0

- Add sessions with + beside the tabs in Studio and Console. Keep Variables and Script Assist in the sidebar.
- Allow manual runs in ordinary local folders while retaining Git and network-folder trust prompts.

- Preserve PowerShell output colours and line breaks, highlight table headings and improve editor syntax colours.
- Use browser authentication for embedded Exchange Online sign-in when the module supports DisableWAM.
- Start in Studio and remember the last selected layout, including Client desk and Focus.
- Match the gallery with a compact Studio toolbar, Client desk script shortcuts and Focus controls beside the file tabs.
- Add Evergreen and Violet themes, an inline command shelf and a way to defer and resume subscription selection.
- Add a live session dashboard, client colours, target indicators and a searchable command palette.
- Expand one console or compare two running sessions with separate command and prompt controls.
- Show recognized subscription choices when connecting to Azure and retain manual input for other prompts.
- Review Script Assist edits before applying them, reject stale edits and undo a replacement in one step.

## 1.1.4.0 - VM testing

- Use translucent selection highlighting in text boxes and theme the input window heading.
- Route Graph device instructions to the session window even when the sign-in URL changes.

## 1.1.3.0 - VM testing

- Display Microsoft Graph device sign-in instructions that were previously discarded while waiting for authentication.
- Move script prompts and sign-in instructions to the requesting session's window. Disable console command entry while the session is busy.

## 1.1.2.0 - 2026-12-18

- Added a restart prompt when CalShell detects a working, newer PowerShell 7 installation. Choose Later to keep working and use Help > Restart CalShell when ready.
- Restart checks all tabs for unsaved work and saves the session layout before closing.

## 1.1.1.0 - Preview

- Replaced the WinGet upgrade path with a verified PowerShell MSIX download and Windows App Installer confirmation.
- Added a device code retry for account pickers that require a window handle. Each session still checks its Microsoft tenant and optional pinned subscription.
- Wrapped console output and added Copy all and UTF-8 text export for the selected session and engine.

## 1.1.0.0 - Preview

- Added approval-based PowerShell 7 update checks at launch and in Help, with per-version dismissal.
- Added numbered session names, a tenant-only connection option, automatic provider detection and session disconnect. Improved dark mode in the connection and rename dialogs.
- Moved the client tabs below the main menu, reduced the header and toolbar height, and added independent sidebar and console toggles in View.
- Added renameable client tabs with independent PowerShell workers, concurrent commands and tab-specific prompts, variables, output and trust.
- Added encrypted tab profiles, per-client draft recovery and optional Microsoft Graph and Azure reconnection with target checks.
- Preserved the separate standard and administrator profiles. Closing the app remembers open tabs, and closing an individual client forgets its profile.

## 0.1.0-alpha.1 - 2026-12-03

Initial CalShell Studio foundation: native Windows project, independent PowerShell engine sessions, script editing, local workspace explorer, optional Git/AI integrations, themes, protected local settings/recovery, and Windows validation workflow.

This entry describes source scope, not a claim that a production release or signed binary has been published. See the current build results and feature-status document for validation status and remaining work.
