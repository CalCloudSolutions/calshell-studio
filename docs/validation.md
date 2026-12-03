# Validation record

Recorded 2026-12-03 for the initial 0.1.0-alpha.1 source snapshot.

## Observed Windows CI result

[Windows build and engine checks, run 1](https://github.com/CalCloudSolutions/calshell-studio/actions/runs/47160950956) completed successfully for source commit `f1fd98c655d0d2a635844aee71417e48236f75e4` on 2026-12-03.

| Check | Observed result |
| --- | --- |
| Runner | GitHub-hosted Windows Server 2025 x64 |
| SDK | .NET 10.0.404 |
| Restore and compilation | Succeeded, 0 errors; 2 NU1510 warnings for explicit references already supplied by the framework |
| Offline Git/AI boundary checks | Passed |
| PowerShell 7.7.0 | Release archive checksum verified; real-engine smoke checks passed |
| Windows PowerShell 5.1 | OS-provided engine smoke checks passed |
| Publish | Framework-dependent Windows x64 package created, including required runtime bridge assets |
| Artifact upload | Portable alpha ZIP and SHA256SUMS.txt uploaded successfully |

The two compiler-step warnings concern redundant `System.Security.Cryptography.ProtectedData` and `System.Text.Encoding.CodePages` package references. The upload Action also emitted Node deprecation warnings; these did not fail the run. This result does not claim a manual GUI, authenticated Git, live AI, enterprise-policy or production workflow test.

The [development artifact](https://github.com/CalCloudSolutions/calshell-studio/actions/runs/47160950956/artifacts/15754175956) is unsigned and subject to the workflow's 14-day artifact retention. Later commits and artifacts must be assessed using their own runs.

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

There was no available .NET SDK, PowerShell runtime or Windows desktop in the local authoring environment. Local static checks alone therefore did not establish compilation or runtime correctness. The successful Windows compilation and smoke-test results above were observed separately in GitHub Actions. A Windows GUI test, live AI request, Git Credential Manager login and production acceptance test remain unperformed.

## Automated gate for subsequent changes

The committed Windows workflow restores dependencies, builds all projects, runs the offline harness, checks a checksum-pinned PowerShell 7.7.0 runtime and OS-provided Windows PowerShell 5.1, and packages the app only after those checks succeed. Review the [Actions run for the relevant commit](https://github.com/CalCloudSolutions/calshell-studio/actions) for observed results.

## Required manual gate

Before daily administrative use, validate the actual Windows UI, document/recovery behavior, themes/accessibility, target-engine prompts and Stop/Restart behavior, Git authentication and repository operations, explicit AI context/Apply flow, enterprise application-control compatibility and realistic resource usage on a nonproduction workstation.

Artifacts are unsigned development builds. Supported distribution and a compatibility matrix remain roadmap work.
