# Building and validation

## Prerequisites

Build on Windows x64 with the .NET 10 SDK, stable PowerShell 7, and Windows PowerShell 5.1. The project uses WPF, so a Linux source-review environment cannot establish native UI behavior.

The framework-dependent ZIP needs the .NET 10 Desktop Runtime on the user's computer. The optional MSIX contains its own .NET runtime. PowerShell and Git remain separate installations in both distributions. See [MSIX packaging](msix-packaging.md) for Windows SDK prerequisites, identity checks, CI coverage and outstanding installed-package tests. No download-size or memory benchmark is claimed yet.

## Build entry point

Run `build.ps1` from a reviewed local checkout. It restores NuGet dependencies, builds the solution, runs synthetic smoke tests against each engine, publishes the Windows app, verifies required runtime files, and creates a ZIP with a SHA-256 checksum.

```powershell
# CHANGE: local dependency restore, build/test output and portable ZIP.
.\build.ps1
```

Add `-Msix` to build and validate an unsigned, self-contained x64 Store packaging candidate after the existing ZIP and dual-engine checks. This does not sign, install or submit the package.

For an explicitly installed portable PowerShell runtime, provide its absolute path:

```powershell
.\build.ps1 -PowerShell7Path 'C:\Tools\PowerShell\7\pwsh.exe'
```

The script does not install runtimes, elevate, alter execution policy or contact client environments. Operating-system application-control and execution-policy decisions are respected. If a policy blocks the unsigned bootstrap, treat that as a release/signing requirement rather than changing the policy automatically.

## Continuous integration

The Windows workflow uses pinned GitHub Action commits and .NET 10's current stable SDK feature band. It downloads the reviewed official PowerShell 7.7.0 x64 artifact and checks its exact SHA-256 before running tests. Windows PowerShell 5.1 is provided by the Windows runner.

The test runtime version and checksum must be deliberately updated together when the compatibility target changes. The app's runtime selector is not hard-coded to that CI version.

CI uses read-only repository permissions and publishes a development artifact only after successful checks. It does not publish a stable GitHub Release, deploy anything, or use AI credentials. `persist-credentials: false` prevents retaining the checkout token in Git configuration.

## Coverage and limits

Real-engine smoke tests establish only the specific execution behaviors they exercise. They do not certify arbitrary module compatibility, production scripts, complete terminal emulation, GUI usability or security isolation.

Manual acceptance must cover keyboard navigation, themes, saving/encoding/recovery, trust transitions, engine switching, prompt dialogs, Git Credential Manager sign-in, conflict handling, and an explicitly approved AI request. Test in a disposable environment with synthetic data first.

Advanced PSES completion/debugging, remoting, signed distribution and an automatic updater are not part of the foundation validation.

## Output

- `artifacts/calshell-win-x64/`: extracted portable application files.
- `artifacts/CalShellStudio-0.1.0-alpha.1-win-x64-framework-dependent.zip`: distributable development package after checks pass.
- `artifacts/SHA256SUMS.txt`: package checksum.

No binary is considered produced merely because source files or a workflow exist. Check the completed workflow result and its actual artifacts.
