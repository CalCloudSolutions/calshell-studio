#requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')][string]$Configuration = 'Release',
    [string]$MakeAppxPath,
    [Parameter(Mandatory = $true)][string]$PowerShell7Path
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$dotnetPath = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
if ($env:OS -ne 'Windows_NT' -or -not [Environment]::Is64BitProcess) { throw 'MSIX packaging requires a Windows x64 process.' }
if (-not $MakeAppxPath) {
    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $MakeAppxPath = Get-ChildItem -LiteralPath $sdkRoot -Directory -ErrorAction Stop |
        Where-Object { $_.Name -match '^10\.0\.\d+\.0$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64\makeappx.exe' } |
        Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
}
if (-not $MakeAppxPath -or -not [IO.Path]::IsPathRooted($MakeAppxPath) -or
    -not (Test-Path -LiteralPath $MakeAppxPath -PathType Leaf)) { throw 'Install the Windows SDK packaging tools or provide an absolute -MakeAppxPath.' }
function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw ('{0} failed with exit code {1}.' -f [IO.Path]::GetFileName($Executable), $LASTEXITCODE) }
}
Push-Location $repoRoot
try {
    & (Join-Path $PSScriptRoot 'Test-Msix.ps1')
    $work = Join-Path $repoRoot ('artifacts\msix-' + [guid]::NewGuid().ToString('N'))
    $payload = Join-Path $work 'payload'
    $unpacked = Join-Path $work 'unpacked'
    Invoke-Checked $dotnetPath @('publish','src/CalShell.App/CalShell.App.csproj','-c',$Configuration,'-r','win-x64',
        '--self-contained','true','-p:PublishTrimmed=false','-p:PublishSingleFile=false','-p:DebugType=None','-p:DebugSymbols=false','-o',$payload)
    Copy-Item -LiteralPath 'THIRD-PARTY-NOTICES.md','LICENSING.md' -Destination $payload
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Package.appxmanifest') -Destination (Join-Path $payload 'AppxManifest.xml')
    $assets = Join-Path $payload 'Assets'
    New-Item -ItemType Directory -Path $assets | Out-Null
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Assets') -Filter '*.png' |
        Where-Object { $_.Name -ne 'StoreListing-300.png' } | Copy-Item -Destination $assets

    # Self-contained runtime licenses are not assumed to be copied by dotnet publish.
    $packageRoot = & $dotnetPath msbuild src/CalShell.App/CalShell.App.csproj -nologo -getProperty:NuGetPackageRoot
    if ($LASTEXITCODE -ne 0) { throw 'Could not locate NuGet runtime packs.' }
    $packageRoot = ($packageRoot | Out-String).Trim()
    $deps = Get-Content -LiteralPath (Join-Path $payload 'CalShell.deps.json') -Raw | ConvertFrom-Json
    $notices = Join-Path $payload 'RuntimeNotices'
    New-Item -ItemType Directory -Path $notices | Out-Null
    foreach ($runtime in @('NETCore','WindowsDesktop')) {
        $prefix = 'runtimepack.Microsoft.' + $runtime + '.App.Runtime.win-x64/'
        $pack = @($deps.libraries.PSObject.Properties.Name | Where-Object { $_.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) })
        if ($pack.Count -ne 1) { throw ('Expected one self-contained runtime pack for ' + $runtime) }
        $directory = Join-Path $packageRoot ($pack[0].Substring('runtimepack.'.Length).ToLowerInvariant().Replace('/', [IO.Path]::DirectorySeparatorChar))
        foreach ($notice in @('LICENSE','THIRD-PARTY-NOTICES')) {
            $source = @(Get-ChildItem -LiteralPath $directory -File | Where-Object {
                $_.Name -ieq $notice -or $_.Name -ieq ($notice + '.txt')
            })
            # WindowsDesktop packs supply LICENSE without an extension and may
            # have no separate third-party notice. Preserve any notice supplied.
            if ($runtime -eq 'WindowsDesktop' -and $notice -eq 'THIRD-PARTY-NOTICES' -and $source.Count -eq 0) { continue }
            if ($source.Count -ne 1) { throw ('Expected runtime notice ' + $notice + ' in ' + $directory) }
            Copy-Item -LiteralPath $source[0].FullName -Destination (Join-Path $notices ($runtime + '-' + $notice + '.txt'))
        }
    }
    & (Join-Path $PSScriptRoot 'Test-Msix.ps1') -ManifestPath (Join-Path $payload 'AppxManifest.xml') -PackageDirectory $payload
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $payload 'AppxManifest.xml') -Raw
    $output = Join-Path $repoRoot ('artifacts\CalShellStudio-' + $manifest.Package.Identity.Version + '-x64-unsigned.msix')
    # Full MakeAppx semantic validation stays enabled: never add /nv.
    Invoke-Checked $MakeAppxPath @('pack','/d',$payload,'/p',$output,'/o','/h','SHA256')
    Invoke-Checked $MakeAppxPath @('unpack','/p',$output,'/d',$unpacked,'/o')
    & (Join-Path $PSScriptRoot 'Test-Msix.ps1') -ManifestPath (Join-Path $unpacked 'AppxManifest.xml') -PackageDirectory $unpacked
    foreach ($file in Get-ChildItem -LiteralPath $payload -Recurse -File) {
        $relative = $file.FullName.Substring($payload.Length + 1)
        $extracted = Join-Path $unpacked $relative
        if (-not (Test-Path -LiteralPath $extracted -PathType Leaf) -or
            (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $extracted -Algorithm SHA256).Hash) {
            throw ('MSIX round-trip changed or omitted payload file: ' + $relative)
        }
    }

    # Use the existing harness with Core + bridge files taken from the actual MSIX.
    # The harness runs outside package identity; installed-app behavior remains manual.
    $harness = Join-Path $work 'engine-checks'
    New-Item -ItemType Directory -Path $harness | Out-Null
    Copy-Item -Path ('tests\CalShell.SmokeTests\bin\' + $Configuration + '\net10.0\*') -Destination $harness -Recurse
    Copy-Item -LiteralPath (Join-Path $unpacked 'CalShell.Core.dll') -Destination $harness -Force
    Copy-Item -Path (Join-Path $unpacked 'Runtime\*') -Destination (Join-Path $harness 'Runtime') -Force
    foreach ($engine in @($PowerShell7Path, (Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'))) {
        Invoke-Checked $dotnetPath @((Join-Path $harness 'CalShell.SmokeTests.dll'),'--engine',$engine)
    }
    $hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
    ('{0}  {1}' -f $hash, [IO.Path]::GetFileName($output)) |
        Set-Content -LiteralPath (Join-Path $repoRoot 'artifacts\MSIX-SHA256SUMS.txt') -Encoding ASCII
    Write-Host ('PASS: unsigned MSIX created, semantically validated, round-trip verified and payload checked against both engines: ' + $output)
    Write-Host 'No package installation, signing, Store upload, release publication or policy change was performed.'
}
finally { Pop-Location }
