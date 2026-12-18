#requires -Version 5.1
[CmdletBinding()]
param(
    [string]$ManifestPath = (Join-Path $PSScriptRoot 'Package.appxmanifest'),
    [string]$PackageDirectory,
    [switch]$AdministratorVmTest
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
function Assert-Package([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
$identity = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'StoreIdentity.json') -Raw | ConvertFrom-Json
if ($AdministratorVmTest) {
    $vmIdentity = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VMTestIdentity.json') -Raw | ConvertFrom-Json
    $identity.Name = $vmIdentity.Name
    $identity.Publisher = $vmIdentity.Publisher
    $identity.PackageFamilyName = $vmIdentity.PackageFamilyName
}
[xml]$manifest = Get-Content -LiteralPath $ManifestPath -Raw
$ns = New-Object Xml.XmlNamespaceManager $manifest.NameTable
$ns.AddNamespace('p', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
$ns.AddNamespace('uap', 'http://schemas.microsoft.com/appx/manifest/uap/windows10')
$ns.AddNamespace('r', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities')
$packageId = $manifest.SelectSingleNode('/p:Package/p:Identity', $ns)
Assert-Package ($packageId.Name -ceq $identity.Name) 'Package Name differs from the expected identity.'
Assert-Package ($packageId.Publisher -ceq $identity.Publisher) 'Package Publisher differs from the expected identity.'
Assert-Package ($manifest.Package.Properties.PublisherDisplayName -ceq $identity.PublisherDisplayName) 'PublisherDisplayName differs from the supplied Store identity.'
Assert-Package ($packageId.ProcessorArchitecture -ceq 'x64') 'Only the validated x64 package is supported.'
$version = [version]$packageId.Version
Assert-Package ($packageId.Version -match '^\d+\.\d+\.\d+\.0$' -and $version.Major -gt 0 -and
    $version.Major -le 65535 -and $version.Minor -le 65535 -and $version.Build -le 65535) 'Store version must have four parts, a positive major and revision zero, within UInt16 limits.'
$dependencies = $manifest.SelectNodes('/p:Package/p:Dependencies/*', $ns)
Assert-Package ($dependencies.Count -eq 1 -and $dependencies[0].LocalName -eq 'TargetDeviceFamily' -and
    $dependencies[0].Name -eq 'Windows.Desktop' -and [version]$dependencies[0].MinVersion -ge [version]'10.0.19041.0') 'Expected Windows.Desktop only; this self-contained package has no framework package dependency.'
$caps = $manifest.SelectNodes('/p:Package/p:Capabilities/*', $ns)
$restrictedNamespace = $ns.LookupNamespace('r')
$expectedCapabilities = if ($AdministratorVmTest) { 'allowElevation,runFullTrust' } else { 'runFullTrust' }
$actualCapabilities = ($caps | Where-Object NamespaceURI -eq $restrictedNamespace | ForEach-Object Name | Sort-Object) -join ','
Assert-Package ($actualCapabilities -ceq $expectedCapabilities -and
    $caps.Count -eq $expectedCapabilities.Split(',').Count) 'Unexpected package capabilities.'
$app = $manifest.SelectSingleNode('/p:Package/p:Applications/p:Application', $ns)
Assert-Package ($app.Executable -ceq 'CalShell.exe' -and $app.Id -ceq 'CalShellStudio' -and
    $app.GetAttribute('RuntimeBehavior', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/10') -eq 'packagedClassicApp' -and
    $app.GetAttribute('TrustLevel', 'http://schemas.microsoft.com/appx/manifest/uap/windows10/10') -eq 'mediumIL') 'Expected a standard-user packaged classic desktop app.'

# Ask Windows to derive the PFN from Name + Publisher; PFN is not a manifest attribute.
if (-not ('CalShell.Packaging.Identity' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
namespace CalShell.Packaging {
    public static class Identity {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        private struct PackageId {
            public uint reserved, architecture;
            public ulong version;
            [MarshalAs(UnmanagedType.LPWStr)] public string name;
            [MarshalAs(UnmanagedType.LPWStr)] public string publisher;
            [MarshalAs(UnmanagedType.LPWStr)] public string resourceId;
            [MarshalAs(UnmanagedType.LPWStr)] public string publisherId;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern int PackageFamilyNameFromId(ref PackageId id, ref uint length, StringBuilder family);
        public static string Family(string name, string publisher) {
            var id = new PackageId { architecture=9, version=1UL<<48, name=name, publisher=publisher, resourceId="" };
            uint length = 0;
            int result = PackageFamilyNameFromId(ref id, ref length, null);
            if (result != 122) throw new Win32Exception(result);
            var family = new StringBuilder((int)length);
            result = PackageFamilyNameFromId(ref id, ref length, family);
            if (result != 0) throw new Win32Exception(result);
            return family.ToString();
        }
    }
}
'@
}
$family = [CalShell.Packaging.Identity]::Family($packageId.Name, $packageId.Publisher)
Assert-Package ($family -ceq $identity.PackageFamilyName) ('Derived PFN differs from supplied PFN: ' + $family)

Add-Type -AssemblyName System.Drawing
$assetRoot = if ($PackageDirectory) { $PackageDirectory } else { $PSScriptRoot }
foreach ($asset in @(@('StoreLogo',50), @('Square44x44Logo',44), @('Square150x150Logo',150))) {
    foreach ($scale in @(1,2,4)) {
        $suffix = if ($scale -eq 1) { '' } else { '.scale-' + ($scale * 100) }
        $file = Join-Path $assetRoot ('Assets\' + $asset[0] + $suffix + '.png')
        $image = [Drawing.Image]::FromFile($file)
        try { Assert-Package ($image.Width -eq $asset[1] * $scale -and $image.Height -eq $image.Width) ('Incorrect logo dimensions: ' + $file) }
        finally { $image.Dispose() }
    }
}
foreach ($logo in @($manifest.Package.Properties.Logo,
    $app.SelectSingleNode('uap:VisualElements', $ns).Square44x44Logo,
    $app.SelectSingleNode('uap:VisualElements', $ns).Square150x150Logo)) {
    Assert-Package (Test-Path -LiteralPath (Join-Path $assetRoot $logo) -PathType Leaf) ('Manifest asset missing: ' + $logo)
}
if ($PackageDirectory) {
    foreach ($file in @('CalShell.exe','CalShell.dll','CalShell.Core.dll','Runtime\CalShell.Bridge.ps1','Runtime\BridgeHost.cs.txt','Runtime\CalShell.Completion.ps1',
        'coreclr.dll','clrjit.dll','hostfxr.dll','hostpolicy.dll','System.Private.CoreLib.dll','PresentationFramework.dll',
        'THIRD-PARTY-NOTICES.md','LICENSING.md','RuntimeNotices\NETCore-LICENSE.txt','RuntimeNotices\NETCore-THIRD-PARTY-NOTICES.txt',
        'RuntimeNotices\WindowsDesktop-LICENSE.txt')) {
        Assert-Package (Test-Path -LiteralPath (Join-Path $PackageDirectory $file) -PathType Leaf) ('Missing self-contained payload: ' + $file)
    }
    $assemblyVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $PackageDirectory 'CalShell.dll')).Version
    Assert-Package ($assemblyVersion -eq $version) 'The version displayed by CalShell must match the MSIX manifest.'
    $config = Get-Content -LiteralPath (Join-Path $PackageDirectory 'CalShell.runtimeconfig.json') -Raw | ConvertFrom-Json
    Assert-Package (@($config.runtimeOptions.includedFrameworks).Count -eq 2 -and
        -not $config.runtimeOptions.PSObject.Properties['framework'] -and -not $config.runtimeOptions.PSObject.Properties['frameworks']) 'The Store payload must be self-contained, with both NETCore and WindowsDesktop runtimes included.'
    Assert-Package (-not (Test-Path -LiteralPath (Join-Path $PackageDirectory 'AppxSignature.p7x'))) 'This milestone must not sign packages.'
}
Write-Host ('PASS: Package identity, derived PFN ({0}), manifest contract, logo sizes and requested payload checks.' -f $family)
Write-Host 'This is not an installed-package, Windows App Certification Kit or Microsoft Store certification test.'
