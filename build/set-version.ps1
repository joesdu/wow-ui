#Requires -Version 5.1
<#
.SYNOPSIS
    Synchronizes the lockstep WowUI NuGet package version across Directory.Build.props,
    all 5 official dotnet new templates, Demo.Browser workspace badge, release workflow
    defaults, and root/getting-started documentation (or verifies consistency with -Check).

.DESCRIPTION
    Updates (or checks) all lockstep version locations in the repository using
    context-anchored patterns (preserving existing file encoding/BOM):
      1. Directory.Build.props (<Version> and <PackageReleaseNotes>)
      2. templates/*/.template.config/template.json (WowUIVersion defaultValue & replaces)
      3. templates/*/*.csproj (<PackageReference Include="WowUI.*" Version="..." />)
      4. samples/WowUI.Demo.Browser/ResponsiveWorkspaceApp.cs ("Skwasm . v<Version>")
      5. .github/workflows/release.yml (workflow_dispatch default tag 'v<Version>')
      6. README.md, README.en.md, docs/GETTING_STARTED.md, docs/VERSIONING.md, and
         docs/tutorial/{README,01-*,02-*,08-*}.md version badges & package snippets

    Invoked by .github/workflows/release.yml and .github/workflows/pages.yml right after
    resolving a GitHub Release tag so every packed .nupkg, template, WASM Playground build,
    and published documentation page reflects the exact Release version even if the branch
    default version was not bumped separately.

    This file is intentionally pure ASCII for Windows PowerShell 5.1 compatibility.

.PARAMETER Version
    Target SemVer 2.0 version (e.g. 0.2.1 or 0.3.0-preview.1). If omitted with -Check,
    reads <Version> from Directory.Build.props.

.PARAMETER Check
    Read-only consistency audit; exits with code 1 if any file diverges from -Version.

.EXAMPLE
    .\build\set-version.ps1 0.2.1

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
        throw 'Specify -Version <SemVer> (e.g. 0.2.1) or pass -Check to validate against Directory.Build.props.'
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
    throw "Invalid SemVer 2.0 version '$Version'. Expected e.g. 0.2.1 or 0.3.0-preview.1."
}

$shieldsBadgeVersion = $Version.Replace('-', '--')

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
        What    = "$($tpl.Dir) WowUI/WowUI.* PackageReference"
        Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>"\s*/>)'
    })
    if ($tpl.Dir -eq 'wowui-mobile') {
        $edits.Add(@{
            RelPath = $csprojRel
            What    = 'wowui-mobile <ApplicationDisplayVersion>'
            Pattern = '(?<pre><ApplicationDisplayVersion>)(?<val>[^<]+)(?<post></ApplicationDisplayVersion>)'
        })
    }
}

$edits.Add(@{
    RelPath = 'samples/WowUI.Demo.Browser/ResponsiveWorkspaceApp.cs'
    What    = 'Demo.Browser ResponsiveWorkspaceApp Skwasm version badge'
    Pattern = '(?<pre>"Skwasm \u00B7 v)(?<val>[^"]+)(?<post>")'
})
$edits.Add(@{
    RelPath = '.github/workflows/release.yml'
    What    = 'release.yml workflow_dispatch default tag'
    Pattern = '(?<pre>tag:\s*\r?\n(?:\s+[^\r\n]+\r?\n)*?\s+default:\s*''v)(?<val>[^'']+)(?<post>'')'
})

foreach ($readmeRel in @('README.md', 'README.en.md')) {
    $edits.Add(@{
        RelPath = $readmeRel
        What    = "$readmeRel shields version badge"
        Pattern = '(?<pre>https://img\.shields\.io/badge/version-)(?<val>[^-?]+(?:--[^-?]+)*)(?<post>-1677FF)'
        Target  = $shieldsBadgeVersion
    })
    $edits.Add(@{
        RelPath = $readmeRel
        What    = "$readmeRel WowUI.Templates::<Version>"
        Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
    })
    $edits.Add(@{
        RelPath = $readmeRel
        What    = "$readmeRel WowUI PackageReference Version"
        Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>")'
    })
}

$edits.Add(@{
    RelPath = 'docs/GETTING_STARTED.md'
    What    = 'docs/GETTING_STARTED.md WowUI.Templates::<Version>'
    Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/GETTING_STARTED.md'
    What    = 'docs/GETTING_STARTED.md WowUI.Templates.<Version>.nupkg'
    Pattern = '(?<pre>WowUI\.Templates\.)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>\.nupkg)'
})
$edits.Add(@{
    RelPath = 'docs/GETTING_STARTED.md'
    What    = 'docs/GETTING_STARTED.md WowUI PackageReference Version'
    Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>")'
})

$edits.Add(@{
    RelPath = 'docs/VERSIONING.md'
    What    = 'docs/VERSIONING.md WowUI.Templates::<Version>'
    Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/VERSIONING.md'
    What    = 'docs/VERSIONING.md WowUI PackageReference Version'
    Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>")'
})

$edits.Add(@{
    RelPath = 'docs/tutorial/README.md'
    What    = 'docs/tutorial/README.md WowUI.Templates::<Version>'
    Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/01-overview-and-architecture.md'
    What    = 'docs/tutorial/01 WowUI.Templates::<Version>'
    Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/02-environment-and-packages.md'
    What    = 'docs/tutorial/02 WowUI.Templates::<Version>'
    Pattern = '(?<pre>WowUI\.Templates::)(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/02-environment-and-packages.md'
    What    = 'docs/tutorial/02 WowUI*.<Version>.nupkg'
    Pattern = '(?<pre>WowUI(?:\.[A-Za-z0-9]+)*\.)(?<val>\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)(?<post>\.nupkg)'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/02-environment-and-packages.md'
    What    = 'docs/tutorial/02 WowUI PackageReference Version'
    Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>")'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/02-environment-and-packages.md'
    What    = 'docs/tutorial/02 dotnet add package --version'
    Pattern = '(?<pre>dotnet add package WowUI(?:\.\S+)? --version )(?<val>[0-9][0-9A-Za-z.+-]*)(?<post>)'
})
$edits.Add(@{
    RelPath = 'docs/tutorial/08-component-libraries-and-composition.md'
    What    = 'docs/tutorial/08 WowUI PackageReference Version'
    Pattern = '(?<pre><PackageReference\s+Include="WowUI(?:\.[^"]+)?"\s+Version=")(?<val>[^"]+)(?<post>")'
})

$changed = New-Object System.Collections.Generic.List[object]

foreach ($edit in $edits) {
    $fullPath = Join-Path $repoRoot ($edit.RelPath -replace '/', [System.IO.Path]::DirectorySeparatorChar)
    if (-not (Test-Path $fullPath)) {
        throw "Version target file not found: $($edit.RelPath)"
    }

    $targetVal = if ($edit.ContainsKey('Target') -and -not [string]::IsNullOrWhiteSpace($edit.Target)) { $edit.Target } else { $Version }
    $text = [System.IO.File]::ReadAllText($fullPath)
    $matchesFound = [regex]::Matches($text, $edit.Pattern)
    if ($matchesFound.Count -eq 0) {
        throw "Pattern did not match '$($edit.What)' in $($edit.RelPath). Update build/set-version.ps1."
    }

    $stale = @($matchesFound | Where-Object { $_.Groups['val'].Value -cne $targetVal })
    if ($stale.Count -eq 0) {
        continue
    }

    $fromValues = @($stale | ForEach-Object { $_.Groups['val'].Value } | Select-Object -Unique)
    $changed.Add([pscustomobject]@{
        File = $edit.RelPath
        What = $edit.What
        From = ($fromValues -join ', ')
        To   = $targetVal
    })

    if ($Check) {
        continue
    }

    $updated = [regex]::Replace($text, $edit.Pattern, {
        param($match)
        return $match.Groups['pre'].Value + $targetVal + $match.Groups['post'].Value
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
