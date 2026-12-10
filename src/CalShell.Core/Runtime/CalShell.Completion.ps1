#requires -Version 7.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$env:PSModulePath = [IO.Path]::Combine($PSHOME, 'Modules')
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

[Console]::WriteLine('{"Ready":true}')
while ($null -ne ($line = [Console]::ReadLine())) {
    try {
        $request = ConvertFrom-Json -InputObject $line
        if ($request.WorkingDirectory -and (Get-Location).Path -ne $request.WorkingDirectory) {
            Set-Location -LiteralPath $request.WorkingDirectory
        }
        # PowerShell receives editor text as input to its completion API, never as a command to run.
        $completion = [System.Management.Automation.CommandCompletion]::CompleteInput(
            [string]$request.Text, [int]$request.Cursor, $null)
        $items = @(
            foreach ($match in $completion.CompletionMatches | Select-Object -First 120) {
                @{
                    Text = $match.CompletionText
                    Label = $match.ListItemText
                    Description = if ($match.ToolTip.Length -gt 1500) { $match.ToolTip.Substring(0, 1500) } else { $match.ToolTip }
                }
            }
        )
        [Console]::WriteLine((ConvertTo-Json -Compress -Depth 4 -InputObject @{
            Start = $completion.ReplacementIndex
            Length = $completion.ReplacementLength
            Items = $items
        }))
    }
    catch {
        [Console]::WriteLine('{"Error":true}')
    }
}
