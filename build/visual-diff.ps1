#Requires -Version 5.1
<#
.SYNOPSIS
    Compare two uncompressed 24-bit or 32-bit BMP screenshots with the WowUI test engine.
.DESCRIPTION
    Exit 0 when the percentage of pixels exceeding ChannelTolerance in any RGB
    channel is at most MaxMismatchPercent. Exit 1 on regression or invalid input.
    DiffOut keeps the actual image with over-tolerance pixels marked magenta.
.EXAMPLE
    .\build\visual-diff.ps1 -Baseline reference.bmp -Actual artifacts\verify\gpu.bmp -DiffOut artifacts\verify\diff.bmp
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Baseline,
    [Parameter(Mandatory = $true)]
    [string]$Actual,
    [string]$DiffOut,
    [ValidateRange(0, 255)]
    [int]$ChannelTolerance = 4,
    [ValidateRange(0, 100)]
    [decimal]$MaxMismatchPercent = 0.2
)

$ErrorActionPreference = 'Stop'
try {
    $source = Join-Path (Split-Path -Parent $PSScriptRoot) 'tests/WowUI.Tests/VisualRegressionComparer.cs'
    $paths = $ExecutionContext.SessionState.Path
    $expected = $paths.GetUnresolvedProviderPathFromPSPath($Baseline)
    $observed = $paths.GetUnresolvedProviderPathFromPSPath($Actual)
    $ratio = ($MaxMismatchPercent / 100).ToString([Globalization.CultureInfo]::InvariantCulture)
    $compareArgs = @($expected, $observed, $ChannelTolerance, $ratio)
    if ($DiffOut) {
        $outputPath = $paths.GetUnresolvedProviderPathFromPSPath($DiffOut)
        if ($outputPath -eq $expected -or $outputPath -eq $observed) {
            throw 'DiffOut must not overwrite either input screenshot.'
        }
        $compareArgs += $outputPath
    }

    # Run the same source as xUnit using the repo SDK's file-based app support.
    # Let dotnet report native stderr and check its process exit code explicitly.
    $ErrorActionPreference = 'Continue'
    & dotnet run '-p:DefineConstants=VISUAL_DIFF_CLI' --file $source -- @compareArgs
    if ($LASTEXITCODE -eq 0) { exit 0 }
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
}
exit 1
