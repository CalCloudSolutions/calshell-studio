param(
    [Parameter(Mandatory = $true)]
    [string]$WorkingDirectory,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^CalShell-[0-9a-f]{32}$')]
    [string]$ProtocolToken
)

# This bootstrap deliberately uses the machine's existing execution policy.
# It does not load profiles, install modules, or lower application-control settings.
$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)

try {
    $sourcePath = Join-Path -Path $PSScriptRoot -ChildPath 'BridgeHost.cs.txt'
    $source = [System.IO.File]::ReadAllText($sourcePath)
    Add-Type -TypeDefinition $source -Language CSharp -ErrorAction Stop
    [CalShell.Bridge.Server]::Run($WorkingDirectory, $ExecutionContext.SessionState.LanguageMode, $ProtocolToken)
}
catch {
    $message = 'CalShell could not start its PowerShell host: ' + $_.Exception.Message +
        ' Existing execution policy and application control are respected. Use an external PowerShell terminal if this host is blocked.'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($message))
    [Console]::Out.WriteLine("$ProtocolToken`tfatal`t$encoded")
    [Console]::Out.Flush()
    exit 1
}
