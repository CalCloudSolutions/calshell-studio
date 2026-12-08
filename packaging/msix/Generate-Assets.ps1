#requires -Version 5.1
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# The geometry matches Assets/CalShell.svg. No fonts or external artwork are used.
function New-IconPng {
    param([int]$Size, [string]$Destination)
    $bitmap = New-Object System.Drawing.Bitmap ($Size, $Size)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $teal = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#196D83'))
    $navy = New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml('#202D3D'))
    $white = New-Object Drawing.Pen ([Drawing.Color]::White, 13)
    $orange = New-Object Drawing.Pen ([Drawing.ColorTranslator]::FromHtml('#F5A34A'), 13)
    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $terminal = New-Object Drawing.Drawing2D.GraphicsPath
    try {
        $graphics.Clear([Drawing.Color]::Transparent)
        $graphics.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.ScaleTransform(($Size / 256.0), ($Size / 256.0))
        foreach ($arc in @(@(8,8,96,96,180,90), @(152,8,96,96,270,90), @(152,152,96,96,0,90), @(8,152,96,96,90,90))) {
            $tile.AddArc($arc[0],$arc[1],$arc[2],$arc[3],$arc[4],$arc[5])
        }
        $tile.CloseFigure()
        foreach ($arc in @(@(44,69,36,36,180,90), @(176,69,36,36,270,90), @(176,159,36,36,0,90), @(44,159,36,36,90,90))) {
            $terminal.AddArc($arc[0],$arc[1],$arc[2],$arc[3],$arc[4],$arc[5])
        }
        $terminal.CloseFigure()
        $graphics.FillPath($teal, $tile)
        $graphics.FillPath($navy, $terminal)
        $white.StartCap = $white.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $white.LineJoin = [Drawing.Drawing2D.LineJoin]::Round
        $orange.StartCap = $orange.EndCap = [Drawing.Drawing2D.LineCap]::Round
        $graphics.DrawLines($white, [Drawing.PointF[]]@((New-Object Drawing.PointF (79,108)), (New-Object Drawing.PointF (107,132)), (New-Object Drawing.PointF (79,156))))
        $graphics.DrawLine($orange, 128,158,171,158)
        $bitmap.Save($Destination, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $terminal.Dispose(); $tile.Dispose(); $white.Dispose(); $orange.Dispose()
        $teal.Dispose(); $navy.Dispose(); $graphics.Dispose(); $bitmap.Dispose()
    }
}

$assets = Join-Path $PSScriptRoot 'Assets'
foreach ($entry in @(@('Square44x44Logo',44), @('Square150x150Logo',150), @('StoreLogo',50))) {
    foreach ($scale in @(1,2,4)) {
        $suffix = if ($scale -eq 1) { '' } else { '.scale-' + ($scale * 100) }
        New-IconPng -Size ($entry[1] * $scale) -Destination (Join-Path $assets ($entry[0] + $suffix + '.png'))
    }
}
foreach ($size in @(16,24,32,44,48,256)) {
    New-IconPng -Size $size -Destination (Join-Path $assets ('Square44x44Logo.targetsize-{0}_altform-unplated.png' -f $size))
}
New-IconPng -Size 300 -Destination (Join-Path $assets 'StoreListing-300.png')

# ICO embeds PNG frames and can be used by WPF/Win32 without a separate converter.
$stream = [IO.File]::Create((Join-Path $assets 'CalShell.ico'))
$writer = New-Object IO.BinaryWriter $stream
try {
    $frames = @(16,24,32,48,256)
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($size in $frames) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $assets ('Square44x44Logo.targetsize-{0}_altform-unplated.png' -f $size)))
        $dimension = if ($size -eq 256) { 0 } else { $size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0)
        $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$bytes.Length); $writer.Write([uint32]$offset)
        $offset += $bytes.Length
    }
    foreach ($size in $frames) {
        $writer.Write([IO.File]::ReadAllBytes((Join-Path $assets ('Square44x44Logo.targetsize-{0}_altform-unplated.png' -f $size))))
    }
}
finally { $writer.Dispose(); $stream.Dispose() }
Write-Host 'Generated CalShell package logos, target-size icons, ICO and optional Store listing icon.'
