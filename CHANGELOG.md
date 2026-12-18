# Changelog

## 1.1.2.0 - VM testing

- Added a restart prompt when CalShell detects a working, newer PowerShell 7 installation. Choose Later to keep working and use Help > Restart CalShell when ready.
- Restart checks all tabs for unsaved work and saves the session layout before closing.

## 1.1.1.0 - VM testing

- Replaced the WinGet upgrade path with a verified PowerShell MSIX download and Windows App Installer confirmation.
- Added a device code retry for account pickers that require a window handle. Each session still checks its Microsoft tenant and optional pinned subscription.
- Wrapped console output and added Copy all and UTF-8 text export for the selected session and engine.

## 1.1.0.0 - Development

- Added approval-based PowerShell 7 update checks at launch and in Help, with per-version dismissal.
- Added numbered session names, a tenant-only connection option, automatic provider detection and session disconnect. Improved dark mode in the connection and rename dialogs.
- Moved the client tabs below the main menu, reduced the header and toolbar height, and added independent sidebar and console toggles in View.
- Added renameable client tabs with independent PowerShell workers, concurrent commands and tab-specific prompts, variables, output and trust.
- Added encrypted tab profiles, per-client draft recovery and optional Microsoft Graph and Azure reconnection with target checks.
- Preserved the separate standard and administrator profiles. Closing the app remembers open tabs, and closing an individual client forgets its profile.

## 0.1.0-alpha.1 - 2026-12-03

Initial CalShell Studio foundation: native Windows project, independent PowerShell engine sessions, script editing, local workspace explorer, optional Git/AI integrations, themes, protected local settings/recovery, and Windows validation workflow.

This entry describes source scope, not a claim that a production release or signed binary has been published. See the current build results and feature-status document for validation status and remaining work.
