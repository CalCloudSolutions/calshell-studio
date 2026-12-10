#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$PowerShell7Path,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$Msix,
    [string]$MakeAppxPath,
    [switch]$AdministratorVmTest
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($env:OS -ne 'Windows_NT') {
    throw 'This build validates a native Windows application and requires Windows x64.'
}

$dotnetPath = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnetPath -PathType Leaf)) {
    throw 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 before building.'
}
if ([string]::IsNullOrWhiteSpace($PowerShell7Path)) {
    $PowerShell7Path = Join-Path $env:ProgramFiles 'PowerShell\7\pwsh.exe'
}
if (-not [IO.Path]::IsPathRooted($PowerShell7Path) -or
    -not (Test-Path -LiteralPath $PowerShell7Path -PathType Leaf)) {
    throw 'A stable PowerShell 7 installation is required. Pass its absolute pwsh.exe path using -PowerShell7Path when needed.'
}
$legacyPath = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
if (-not (Test-Path -LiteralPath $legacyPath -PathType Leaf)) {
    throw 'Windows PowerShell 5.1 is required for the legacy compatibility check.'
}

function Invoke-DotNetChecked {
    param([Parameter(Mandatory = $true)][string[]]$Arguments)
    & $dotnetPath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw ('dotnet failed with exit code {0}.' -f $LASTEXITCODE)
    }
}

Push-Location $PSScriptRoot
try {
    Write-Host 'CalShell Studio - build and synthetic engine validation'
    Write-Host 'No production scripts, credentials, elevation, or execution-policy changes are used.'
    Invoke-DotNetChecked -Arguments @('--info')
    Invoke-DotNetChecked -Arguments @('restore', 'CalShell.Studio.slnx')
    Invoke-DotNetChecked -Arguments @('build', 'CalShell.Studio.slnx', '-c', $Configuration, '--no-restore')

    Invoke-DotNetChecked -Arguments @('run', '--project', 'tests/CalShell.SmokeTests/CalShell.SmokeTests.csproj',
        '-c', $Configuration, '--no-build', '--', '--offline')

    foreach ($enginePath in @($PowerShell7Path, $legacyPath)) {
        Write-Host ('Validating engine: {0}' -f $enginePath)
        Invoke-DotNetChecked -Arguments @('run', '--project', 'tests/CalShell.SmokeTests/CalShell.SmokeTests.csproj',
            '-c', $Configuration, '--no-build', '--', '--engine', $enginePath)
    }

    # Use a fresh staging directory so a repeated build cannot ship stale files.
    $packageDirectory = Join-Path $PSScriptRoot ('artifacts\calshell-win-x64-{0}' -f [Guid]::NewGuid().ToString('N'))
    Invoke-DotNetChecked -Arguments @('publish', 'src/CalShell.App/CalShell.App.csproj', '-c', $Configuration,
        '-r', 'win-x64', '--self-contained', 'false', '-p:PublishTrimmed=false', '-o', $packageDirectory)

    foreach ($required in @('CalShell.exe', 'Runtime\CalShell.Bridge.ps1', 'Runtime\BridgeHost.cs.txt', 'Runtime\CalShell.Completion.ps1')) {
        if (-not (Test-Path -LiteralPath (Join-Path $packageDirectory $required) -PathType Leaf)) {
            throw ('Published package is incomplete: {0}' -f $required)
        }
    }
    Copy-Item -LiteralPath 'THIRD-PARTY-NOTICES.md', 'LICENSING.md' -Destination $packageDirectory -Force
    $appVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $packageDirectory 'CalShell.dll')).Version.ToString(4)
    $startHere = @'
CalShell Studio @BUILD_VERSION@ - Windows x64 framework-dependent portable build

Requires .NET 10 Desktop Runtime and a separately installed PowerShell engine.
Extract the entire ZIP to a local folder. Run CalShell.exe as a standard user.
Keep the Runtime directory alongside the executable.

This development build is unsigned and is not a production-supported release.
It does not bypass execution policy or application-control rules.
Do not weaken your security policy to run it.

Source, validation status and limitations:
https://github.com/CalCloudSolutions/calshell-studio
'@
    $startHere.Replace('@BUILD_VERSION@', $appVersion) |
        Set-Content -LiteralPath (Join-Path $packageDirectory 'START-HERE.txt') -Encoding UTF8

    $archivePath = Join-Path $PSScriptRoot ('artifacts\CalShellStudio-{0}-win-x64-framework-dependent.zip' -f $appVersion)
    Compress-Archive -Path (Join-Path $packageDirectory '*') -DestinationPath $archivePath -Force
    $digest = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    ('{0}  {1}' -f $digest, [IO.Path]::GetFileName($archivePath)) |
        Set-Content -LiteralPath (Join-Path $PSScriptRoot 'artifacts\SHA256SUMS.txt') -Encoding ASCII
    Write-Host ('Build and engine checks completed. Package: {0}' -f $archivePath)
    Write-Host 'Manual Windows UI, Git authentication and live AI validation remain separate checks.'
    if ($Msix) {
        & (Join-Path $PSScriptRoot 'packaging\msix\Build-Msix.ps1') -Configuration $Configuration `
            -PowerShell7Path $PowerShell7Path -MakeAppxPath $MakeAppxPath -AdministratorVmTest:$AdministratorVmTest
    }
}
finally {
    Pop-Location
}
