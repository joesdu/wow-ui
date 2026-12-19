#Requires -Version 5.1
<#
.SYNOPSIS
    Deterministic headless visual regression gate using Demo.Browser (SkiaSharp) and build/visual-diff.ps1.
.DESCRIPTION
    Renders Light and Dark core-component showcase BMPs using the bundled CascadiaCode.ttf font
    (zero OS-font drift, zero GPU requirement), compares them against compressed .bmp.gz golden
    baselines via build/visual-diff.ps1, and verifies a negative Light-vs-Dark regression probe.
    Exit code 0 on pass, 1 on visual regression or error. Pure ASCII for PowerShell 5.1.
.PARAMETER UpdateBaselines
    Regenerate tests/visual-baselines/showcase-{light,dark}.bmp.gz instead of comparing.
.PARAMETER Configuration
    Build configuration for Demo.Browser (Debug or Release). Default Release.
.PARAMETER NoBuild
    Pass --no-build when running Demo.Browser.
.PARAMETER ChannelTolerance
    Per-channel RGB tolerance passed to visual-diff.ps1. Default 4.
.PARAMETER MaxMismatchPercent
    Maximum mismatched pixel percentage passed to visual-diff.ps1. Default 0.2.
.PARAMETER SkipNegativeProbe
    Skip the Light-vs-Dark negative regression check.
#>
[CmdletBinding()]
param(
    [switch]$UpdateBaselines,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$NoBuild,
    [ValidateRange(0, 255)]
    [int]$ChannelTolerance = 4,
    [ValidateRange(0, 100)]
    [decimal]$MaxMismatchPercent = 0.2,
    [switch]$SkipNegativeProbe
)

$ErrorActionPreference = 'Continue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$baselineDir = Join-Path $repoRoot 'tests/visual-baselines'
$workDir = Join-Path $repoRoot 'artifacts/visual-regression'
$visualDiffScript = Join-Path $PSScriptRoot 'visual-diff.ps1'

New-Item -Path $workDir -ItemType Directory -Force | Out-Null

function Expand-GzipFile {
    param([string]$SourceGz, [string]$Destination)
    $inStream = [System.IO.File]::OpenRead($SourceGz)
    try {
        $gz = New-Object System.IO.Compression.GZipStream($inStream, [System.IO.Compression.CompressionMode]::Decompress)
        try {
            $outStream = [System.IO.File]::Create($Destination)
            try { $gz.CopyTo($outStream) } finally { $outStream.Dispose() }
        } finally { $gz.Dispose() }
    } finally { $inStream.Dispose() }
}

function Compress-GzipFile {
    param([string]$Source, [string]$DestinationGz)
    $inStream = [System.IO.File]::OpenRead($Source)
    try {
        $outStream = [System.IO.File]::Create($DestinationGz)
        try {
            $gz = New-Object System.IO.Compression.GZipStream($outStream, [System.IO.Compression.CompressionLevel]::Optimal)
            try { $inStream.CopyTo($gz) } finally { $gz.Dispose() }
        } finally { $outStream.Dispose() }
    } finally { $inStream.Dispose() }
}

$actualLight = Join-Path $workDir 'actual-showcase-light.bmp'
$actualDark = Join-Path $workDir 'actual-showcase-dark.bmp'

$runArgs = @('run', '--project', (Join-Path $repoRoot 'samples/WowUI.Demo.Browser'), '-c', $Configuration)
if ($NoBuild) { $runArgs += '--no-build' }
$runArgs += @('--', '--deterministic', '--width', '960', '--height', '540', '--scale', '1', '--clicks', '3', '--theme', 'light', '--render-skia-snapshot', $actualLight, '--dark-snapshot', $actualDark)

Write-Host "WowUI visual regression gate | config: $Configuration | tolerance: $ChannelTolerance | maxMismatch: $MaxMismatchPercent%" -ForegroundColor Cyan
$renderOut = & dotnet @runArgs 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $actualLight) -or -not (Test-Path $actualDark)) {
    Write-Host 'FAIL - Demo.Browser deterministic snapshot render failed.' -ForegroundColor Red
    $renderOut | Select-Object -Last 30 | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
    exit 1
}
$renderOut | Select-Object -Last 3 | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }

$lightGz = Join-Path $baselineDir 'showcase-light.bmp.gz'
$darkGz = Join-Path $baselineDir 'showcase-dark.bmp.gz'

if ($UpdateBaselines) {
    New-Item -Path $baselineDir -ItemType Directory -Force | Out-Null
    Compress-GzipFile -Source $actualLight -DestinationGz $lightGz
    Compress-GzipFile -Source $actualDark -DestinationGz $darkGz
    $lightKb = [math]::Round((Get-Item $lightGz).Length / 1KB, 1)
    $darkKb = [math]::Round((Get-Item $darkGz).Length / 1KB, 1)
    Write-Host "Updated baselines: showcase-light.bmp.gz ($lightKb KB), showcase-dark.bmp.gz ($darkKb KB)" -ForegroundColor Green
    exit 0
}

if (-not (Test-Path $lightGz) -or -not (Test-Path $darkGz)) {
    Write-Host "FAIL - Missing baseline(s) in $baselineDir. Run with -UpdateBaselines first." -ForegroundColor Red
    exit 1
}

$baseLight = Join-Path $workDir 'baseline-showcase-light.bmp'
$baseDark = Join-Path $workDir 'baseline-showcase-dark.bmp'
$diffLight = Join-Path $workDir 'diff-showcase-light.bmp'
$diffDark = Join-Path $workDir 'diff-showcase-dark.bmp'

Expand-GzipFile -SourceGz $lightGz -Destination $baseLight
Expand-GzipFile -SourceGz $darkGz -Destination $baseDark

$failed = $false
$pairs = @(
    @{ Name = 'Showcase Light'; Base = $baseLight; Actual = $actualLight; Diff = $diffLight },
    @{ Name = 'Showcase Dark';  Base = $baseDark;  Actual = $actualDark;  Diff = $diffDark }
)

foreach ($pair in $pairs) {
    $out = & $visualDiffScript -Baseline $pair.Base -Actual $pair.Actual -DiffOut $pair.Diff -ChannelTolerance $ChannelTolerance -MaxMismatchPercent $MaxMismatchPercent 2>&1 | ForEach-Object { "$_" }
    $verdict = ($out | Select-Object -Last 1)
    if ($LASTEXITCODE -eq 0) {
        Write-Host "    PASS [$($pair.Name)] $verdict" -ForegroundColor Green
    }
    else {
        Write-Host "    FAIL [$($pair.Name)] $verdict" -ForegroundColor Red
        $out | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkGray }
        $failed = $true
    }
}

if (-not $SkipNegativeProbe) {
    $probeOut = & $visualDiffScript -Baseline $baseLight -Actual $actualDark -ChannelTolerance $ChannelTolerance -MaxMismatchPercent $MaxMismatchPercent 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -eq 0) {
        Write-Host '    FAIL [Negative Probe] Light vs Dark unexpectedly matched!' -ForegroundColor Red
        $failed = $true
    }
    else {
        Write-Host "    PASS [Negative Probe] Light vs Dark rejected as expected ($($probeOut | Select-Object -Last 1))" -ForegroundColor Green
    }
}

if ($failed) {
    Write-Host 'VISUAL REGRESSION GATE FAILED' -ForegroundColor Red
    exit 1
}

Write-Host '[VisualRegressionGate] PASS' -ForegroundColor Green
exit 0
