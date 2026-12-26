#Requires -Version 5.1
<#
.SYNOPSIS
    Synchronizes the lockstep WowUI NuGet package version across Directory.Build.props
    and all 5 official dotnet new templates (or verifies consistency with -Check).

.DESCRIPTION
    Updates (or checks) all lockstep version locations in the repository using
    context-anchored patterns (preserving existing file encoding/BOM):
      1. Directory.Build.props (<Version> and <PackageReleaseNotes>)
      2. templates/*/.template.config/template.json (WowUIVersion defaultValue & replaces)
      3. templates/*/*.csproj (<PackageReference Include="WowUI.*" Version="..." />)

    Invoked by .github/workflows/release.yml right after resolving the GitHub Release tag
    so every packed .nupkg and template references the exact Release version even if the
    branch default version has not been bumped yet.

    This file is intentionally pure ASCII for Windows PowerShell 5.1 compatibility.

.PARAMETER Version
    Target SemVer 2.0 version (e.g. 0.1.0 or 0.2.0-preview.1). If omitted with -Check,
    reads <Version> from Directory.Build.props.

.PARAMETER Check
    Read-only consistency audit; exits with code 1 if any file diverges from -Version.

.EXAMPLE
    .\build\set-version.ps1 0.1.0

.EXAMPLE
    .\build\set-version.ps1 -Check
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Version = '',
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot 'Directory.Build.props'

if ([string]::IsNullOrWhiteSpace($Version)) {
    if (-not $Check) {
        throw 'Specify -Version <SemVer> (e.g. 0.1.0) or pass -Check to validate against Directory.Build.props.'
    }
    $propsRaw = [System.IO.File]::ReadAllText($propsPath)
    $m = [regex]::Match($propsRaw, '<Version>([^<]+)</Version>')
    if (-not $m.Success) {
        throw 'Could not read <Version> from Directory.Build.props.'
    }
    $Version = $m.Groups[1].Value.Trim()
}

$Version = $Version.Trim()
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "Invalid SemVer 2.0 version '$Version'. Expected e.g. 0.1.0 or 0.1.0-preview.1."
}

$templateSpecs = @(
    @{ Dir = 'wowui-desktop'; Csproj = 'WowUIApp.csproj' },
    @{ Dir = 'wowui-antd';    Csproj = 'WowUIAntdApp.csproj' },
    @{ Dir = 'wowui-arc';     Csproj = 'WowUIArcApp.csproj' },
    @{ Dir = 'wowui-mobile';  Csproj = 'WowUIMobileApp.csproj' },
    @{ Dir = 'wowui-wasm';    Csproj = 'WowUIWasmApp.csproj' }
)

$edits = New-Object System.Collections.Generic.List[hashtable]

$edits.Add(@{
    RelPath = 'Directory.Build.props'
    What    = 'Directory.Build.props <Version>'
    Pattern = '(?<pre><Version>)(?<val>[^<]+)(?<post></Version>)'
})
$edits.Add(@{
    RelPath = 'Directory.Build.props'
    What    = 'Directory.Build.props <PackageReleaseNotes>'
    Pattern = '(?<pre><PackageReleaseNotes>See CHANGELOG\.md for )(?<val>[^<\s]+)(?<post> release notes\.</PackageReleaseNotes>)'
})

foreach ($tpl in $templateSpecs) {
    $manifestRel = "templates/$($tpl.Dir)/.template.config/template.json"
    $csprojRel = "templates/$($tpl.Dir)/$($tpl.Csproj)"

    $edits.Add(@{
        RelPath = $manifestRel
        What    = "$($tpl.Dir) WowUIVersion defaultValue"
        Pattern = '(?<pre>"WowUIVersion"\s*:\s*\{[\s\S]*?"defaultValue"\s*:\s*")(?<val>[^"]+)(?<post>")'
    })
    $edits.Add(@{
        RelPath = $manifestRel
        What    = "$($tpl.Dir) WowUIVersion replaces"
        Pattern = '(?<pre>"WowUIVersion"\s*:\s*\{[\s\S]*?"replaces"\s*:\s*")(?<val>[^"]+)(?<post>")'
    })
    $edits.Add(@{
        RelPath = $csprojRel
        What    = "$($tpl.Dir) WowUI/WowUI.* SDK/PackageReference"
        Pattern = '(?<pre><(?:PackageReference\s+Include|Sdk\s+Name)="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>"\s*/>)'
    })
}

$changed = New-Object System.Collections.Generic.List[object]

foreach ($edit in $edits) {
    $fullPath = Join-Path $repoRoot ($edit.RelPath -replace '/', [System.IO.Path]::DirectorySeparatorChar)
    if (-not (Test-Path $fullPath)) {
        throw "Version target file not found: $($edit.RelPath)"
    }

    $text = [System.IO.File]::ReadAllText($fullPath)
    $matchesFound = [regex]::Matches($text, $edit.Pattern)
    if ($matchesFound.Count -eq 0) {
        throw "Pattern did not match '$($edit.What)' in $($edit.RelPath). Update build/set-version.ps1."
    }

    $stale = @($matchesFound | Where-Object { $_.Groups['val'].Value -cne $Version })
    if ($stale.Count -eq 0) {
        continue
    }

    $fromValues = @($stale | ForEach-Object { $_.Groups['val'].Value } | Select-Object -Unique)
    $changed.Add([pscustomobject]@{
        File = $edit.RelPath
        What = $edit.What
        From = ($fromValues -join ', ')
        To   = $Version
    })

    if ($Check) {
        continue
    }

    $updated = [regex]::Replace($text, $edit.Pattern, {
        param($match)
        return $match.Groups['pre'].Value + $Version + $match.Groups['post'].Value
    })

    $bytes = [System.IO.File]::ReadAllBytes($fullPath)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    [System.IO.File]::WriteAllText($fullPath, $updated, [System.Text.UTF8Encoding]::new($hasBom))
}

if ($changed.Count -eq 0) {
    Write-Host "All WowUI version targets are already synchronized at $Version." -ForegroundColor Green
    exit 0
}

$changed | Format-Table -AutoSize | Out-String | Write-Host

if ($Check) {
    Write-Host "ERROR: Repository version targets are out of sync with $Version. Run .\build\set-version.ps1 $Version" -ForegroundColor Red
    exit 1
}

Write-Host "Updated $($changed.Count) version target(s) to $Version." -ForegroundColor Green
exit 0
