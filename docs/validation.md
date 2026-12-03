# Initial validation record

Recorded 2026-12-03 for the initial 0.1.0-alpha.1 source snapshot.

## Performed during authoring

- Parsed all project, solution, XAML, theme and application-manifest XML files.
- Parsed the JSON configuration and both GitHub YAML configuration files.
- Confirmed that the solution's project paths and relative Markdown links resolve.
- Confirmed that all 44 XAML event-handler references have corresponding C# methods.
- Checked Light/Dark resource-key parity and references, assembly/resource URI consistency, and expected package entry points.
- Verified that third-party workflow Actions use full 40-character commit pins and the PowerShell runtime pin is a 64-character SHA-256 value.
- Scanned project files for common embedded private-key, GitHub-token and OpenAI-key formats. No matching credentials were found. Pattern scanning is not a guarantee that arbitrary confidential data is absent.
- Independently reviewed execution/session contracts, cancellation, prompt handling, file-save behavior, Git subprocess arguments and AI context/edit boundaries.
- Exercised selected Git command behavior using isolated Linux Git fixtures during service development. This did not execute the C# Git service, Windows Git Credential Manager, or live GitHub operations.

The source review fixed save/run and Git/run overlap, stale diff responses, hidden clone warnings, stale AI engine context, bounded-output handling and repeated-build packaging concerns.

## Not performed in the authoring environment

There was no available .NET SDK, PowerShell runtime or Windows desktop in that environment. Consequently, this record does **not** claim a successful compilation, smoke-test run, Windows GUI test, live AI request, Git Credential Manager login or production acceptance test.

## Required automated gate

The committed Windows workflow restores dependencies, builds all projects, runs the offline harness, checks a checksum-pinned PowerShell 7.7.0 runtime and OS-provided Windows PowerShell 5.1, and packages the app only after those checks succeed. Review the [Actions run for the relevant commit](https://github.com/CalCloudSolutions/calshell-studio/actions) for observed results. The presence of a workflow file does not establish that it has run or passed.

## Required manual gate

Before daily administrative use, validate the actual Windows UI, document/recovery behavior, themes/accessibility, target-engine prompts and Stop/Restart behavior, Git authentication and repository operations, explicit AI context/Apply flow, enterprise application-control compatibility and realistic resource usage on a nonproduction workstation.

Artifacts are unsigned development builds. Supported distribution and a compatibility matrix remain roadmap work.
