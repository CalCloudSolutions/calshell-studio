# Microsoft Store MSIX packaging

## Scope and identity

This milestone adds an **unsigned x64 Store packaging candidate**, alongside the existing framework-dependent portable ZIP. It does not publish a GitHub Release, install a package, submit to Partner Center, or establish Store certification.

| Property | Value |
| --- | --- |
| Name | `CalCloud.CalShellStudio` |
| Publisher | `CN=D6A21D45-BC53-46D8-83C4-65FAA5376E28` |
| PublisherDisplayName | `Cal Cloud` |
| Package family name | `CalCloud.CalShellStudio_n3hgpwaa4xhb8` |
| Store ID | `9PJ5JX65220H` |

These values are the owner's supplied transcription, also recorded in the earlier project chat. The original Partner Center screenshot was not available in the implementation environment: **visual comparison against that screenshot is still required before submission**. Do not commit account screenshots or unrelated personal identifiers. `Test-Msix.ps1` derives the PFN from Name and Publisher through Windows `PackageFamilyNameFromId`; that checks internal consistency, not Partner Center ownership. The Store ID is listing metadata, not a manifest identity attribute.

MSIX package version starts at `1.0.0.0`, independently of the application's `0.1.0-alpha.1` version. The Store requires a positive major, UInt16 components, and a zero fourth component. This does not make the alpha a stable release. Increment the first three components deliberately before future submissions; never reuse a published version for different payloads.

## Runtime and security design

| Distribution | .NET | PowerShell engines | Signing |
| --- | --- | --- | --- |
| Existing portable ZIP | Separately installed .NET 10 Desktop Runtime | External installations | Unsigned development artifact |
| New x64 MSIX | Self-contained .NET 10, WPF and app dependencies | External installations | Unsigned packaging candidate |

MSIX publish explicitly disables trimming and single-file output. WPF, the bridge's relative `Runtime` paths, and separately launched engine processes are retained. The build requires the NETCore and WindowsDesktop runtime files and copies the license/notice files supplied by the exact restored runtime packs into `RuntimeNotices`. Self-contained .NET increases package size and requires rebuilding and releasing the app to deliver runtime security updates. The Store is not assumed to install the .NET Desktop Runtime for this application.

The package uses `packagedClassicApp`, `mediumIL`, and the restricted `runFullTrust` capability. The Win32 application manifest remains `asInvoker`. Full trust allows this desktop workspace to launch its selected external PowerShell worker and Git processes with the user's permissions. It is not an isolated script sandbox or automatic administrator elevation. No `allowElevation`, services, startup task, file associations or execution aliases are added. Store review of the declared capability and application behavior remains necessary.

PowerShell 7 is **not bundled**. Current discovery probes stable installations under `%ProgramFiles%\PowerShell` and Windows PowerShell 5.1 under the OS system directory. It does not search workspace/PATH executables or discover the PowerShell Microsoft Store execution alias. Users need a supported classic PowerShell 7 installation to use that engine; Windows PowerShell must also be present and permitted for 5.1 sessions. The UI lists only discovered engines. Do not advertise both engines as included in the MSIX.

The bridge still launches with `-NoProfile -NonInteractive -File`, without `-ExecutionPolicy`, and compiles its existing host using `Add-Type`. WDAC/AppLocker, constrained language and execution policy can block it. An outer MSIX signature does not independently Authenticode-sign the bootstrap script or guarantee its acceptance under AllSigned. Policy compatibility must be tested without weakening the machine's controls.

The manifest's Windows.Desktop minimum `10.0.19041.0` permits the selected packaged-classic attributes; `MaxVersionTested` is manifest compatibility metadata, not evidence of a completed test. Actual supported OS editions also depend on the .NET 10 and external PowerShell support matrices. This milestone does not claim Windows 10, ARM64 or x86 acceptance testing.

## Build and automated checks

Prerequisites: Windows x64, 64-bit PowerShell 5.1 or 7, .NET 10 SDK, classic stable PowerShell 7, Windows PowerShell 5.1, and a Windows SDK containing x64 `MakeAppx.exe`. Run from a reviewed checkout as a standard user:

```powershell
# MODIFY: local restore/build outputs and development artifacts only.
.\build.ps1 -Msix

# Optional explicit tool paths. No tool installation or policy change is performed.
.\build.ps1 -Msix -PowerShell7Path 'C:\Tools\PowerShell\7\pwsh.exe' `
    -MakeAppxPath 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x64\makeappx.exe'
```

Plain `build.ps1` continues to produce only the portable ZIP. `Build-Msix.ps1` is an internal second stage that expects the solution and smoke harness to have been built by `build.ps1`. Both distributions use fresh staging directories and separate checksum files.

CI retains its pinned Actions, read-only token, verified official PowerShell 7 test download, offline boundary checks, and real-engine smoke tests against PowerShell 7 and Windows PowerShell 5.1. It then:

1. Checks exact supplied identity, Windows-derived PFN, Store version constraints, manifest runtime/capability/dependency contract, and PNG dimensions.
2. Publishes self-contained x64 output and verifies required .NET/WPF, application, bridge and notice files.
3. Runs MakeAppx with semantic validation enabled (no `/nv`), SHA-256 block maps, and no signing step.
4. Unpacks the actual MSIX, validates it again, and compares every original payload file by SHA-256.
5. Runs the existing smoke harness with Core and bridge files copied from the unpacked MSIX, against **both** engines. These tests verify the requested engine actually executes, persistent and isolated sessions, streams, Unicode/file paths, prompts, stop and cancellation.
6. Uploads separate ZIP and unsigned MSIX development artifacts only after all steps succeed. It does not create releases or Store submissions.

The extracted-payload harness runs **without package identity** and uses the build machine's .NET runtime. It does not prove installed-package engine discovery, child-process behavior, UI activation, or independence from a machine-wide .NET installation. Those are manual tests below.

Outputs:

- `artifacts/CalShellStudio-0.1.0-alpha.1-win-x64-framework-dependent.zip` and `SHA256SUMS.txt`.
- `artifacts/CalShellStudio-1.0.0.0-x64-unsigned.msix` and `MSIX-SHA256SUMS.txt`.
- Unique `artifacts/msix-*/` staging/unpacked/harness folders for local diagnosis. These are ignored and are not uploaded by CI.

## Branding assets

`packaging/msix/Assets/CalShell.svg` is the editable source for an original terminal symbol using the app's teal/navy palette and an orange cursor. The checked-in PNGs cover 100%, 200% and 400% manifest scales and common unplated target sizes. `CalShell.ico` embeds 16/24/32/48/256-pixel frames for the desktop executable. `StoreListing-300.png` is an optional listing icon and is not packaged. No Microsoft or PowerShell trademark artwork is used.

To regenerate on Windows, run `packaging/msix/Generate-Assets.ps1` and review the changed images. CI consumes the checked-in assets; it does not regenerate them implicitly.

## Manual Windows/MSIX checks - outstanding

Use a disposable Windows test VM and synthetic data. Installation is a later, separately authorized step. This repository does not create/import certificates, configure trust, enable Developer Mode, change signing credentials, or disable security controls. The unsigned Store-identity candidate cannot simply be installed as a normally trusted package. Do not add the special unsigned-testing publisher OID to the Store manifest: that changes identity/PFN.

Once an approved signing/test-distribution route is available:

- Verify the original Product identity screenshot, then install using the approved route and read the installed identity with `Get-AppxPackage -Name 'CalCloud.CalShellStudio'`. Check Name, Publisher, Version, Architecture and PackageFamilyName.
- Activate from Start, check icon/taskbar/DPI/keyboard behavior, and confirm standard-user execution.
- On a clean VM without a machine-wide .NET Desktop Runtime, confirm WPF startup. Check both-engine discovery and actual execution from the installed package, including a missing PowerShell 7 installation.
- Exercise bridge startup from the read-only WindowsApps package folder, file open/save/encoding/recovery outside the package, Unicode paths, module imports, prompts, stop/restart and policy-blocked errors. Test Git/module visibility and local settings/credential persistence without placing secrets in evidence.
- Test upgrade, uninstall/reinstall and expected settings/recovery behavior under MSIX filesystem virtualization. Do not assume portable settings migrate automatically.
- Run Windows App Certification Kit against the final installed/signed candidate and retain its report. Build validation is not WACK or Store certification.
- Before eventual submission, complete licensing decisions, a public privacy policy, accurate Store prerequisites/listing/screenshots, restricted-capability justification, and Partner Center certification review. None is completed by generating this package.

## Official references

- [Generate MSIX package components](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-manual-conversion)
- [MakeAppx packaging and semantic validation](https://learn.microsoft.com/en-us/windows/msix/package/create-app-package-with-makeappx-tool)
- [Microsoft Store MSIX package and signing requirements](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/msix/app-package-requirements)
- [Store package version rules](https://learn.microsoft.com/en-us/windows/apps/publish/publish-your-app/package-version-numbering?pivots=store-installer-msix)
- [.NET deployment modes](https://learn.microsoft.com/en-us/dotnet/core/deploying/)
- [.NET Windows support](https://learn.microsoft.com/en-us/dotnet/core/install/windows)
- [Windows-derived package family name](https://learn.microsoft.com/en-us/windows/win32/api/appmodel/nf-appmodel-packagefamilynamefromid)
- [App icon sizes](https://learn.microsoft.com/en-us/windows/apps/design/iconography/app-icon-construction)
- [Unsigned testing changes package identity](https://learn.microsoft.com/en-us/windows/msix/package/unsigned-package)
