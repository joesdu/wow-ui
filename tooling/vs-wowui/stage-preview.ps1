#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes framework-dependent win-x64 WowUI.PreviewHost (excluding PDBs) into tooling/vs-wowui/preview
    for bundling inside WowUI.VisualStudio.vsix so Live Preview works out-of-the-box in any solution.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$vsDir = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $vsDir)
$previewProj = Join-Path $repoRoot 'tooling\WowUI.PreviewHost\WowUI.PreviewHost.csproj'
$stageDir = Join-Path $vsDir 'preview'

if (Test-Path $stageDir) {
    Remove-Item $stageDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

Write-Host "==> Staging win-x64 WowUI.PreviewHost -> $stageDir" -ForegroundColor Cyan
$env:MSBUILDDISABLENODEREUSE = '1'
& dotnet publish $previewProj -c Release -r win-x64 --self-contained false -o $stageDir -warnaserror -nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet publish WowUI.PreviewHost failed with exit code $LASTEXITCODE."
    exit 1
}

# Strip debug PDB files (notably 80 MB libSkiaSharp.pdb) to keep VSIX compact (~8 MB total).
Get-ChildItem $stageDir -Recurse -Filter '*.pdb' -File | Remove-Item -Force -ErrorAction SilentlyContinue

$exePath = Join-Path $stageDir 'wowui-preview-host.exe'
if (-not (Test-Path $exePath)) {
    Write-Error "Expected staged executable not found at $exePath."
    exit 1
}

$stats = Get-ChildItem $stageDir -Recurse -File | Measure-Object -Property Length -Sum
Write-Host ('    PASS - Staged {0} files ({1:N2} MB raw) including wowui-preview-host.exe' -f $stats.Count, ($stats.Sum / 1MB)) -ForegroundColor Green
exit 0
