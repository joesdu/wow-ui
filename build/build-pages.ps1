#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the complete WowUI GitHub Pages static site (HTML, catalog, 24 Markdown
    documentation pages, docs-manifest.json, search-index.json, llms.txt, llms-full.txt,
    and optional /playground/ WASM bundle) directly from the single source of truth on main.

.DESCRIPTION
    Eliminates manual gh-pages drift by reading all metadata dynamically from the repository:
      - Lockstep version       : -Version parameter or Directory.Build.props <Version>
      - Release date           : CHANGELOG.md "## [<Version>] - YYYY-MM-DD" (fallback UTC date)
      - Packable NuGet count   : src/**/*.csproj (excluding WowUI.LanguageServer), auto-appending
                                 any newly added packable project to catalog-data.js
      - IDE extension versions : tooling/vscode-wowui/package.json & tooling/vs-wowui/*.vsixmanifest
      - Native AOT baselines   : build/aot-budgets.json
      - Live documentation     : README.md, CHANGELOG.md, AGENTS.md, docs/**, tooling/*/README.md

    This script is intentionally pure ASCII (no BOM) so it runs identically on Windows
    PowerShell 5.1 and cross-platform PowerShell 7+ (pwsh) in GitHub Actions.

.PARAMETER OutputDir
    Target directory for the assembled static site. Defaults to artifacts/pages.

.PARAMETER Version
    Optional SemVer 2.0 version override (e.g. from a GitHub Release tag). Defaults to
    <Version> in Directory.Build.props.

.PARAMETER PlaygroundDir
    Optional directory containing published browser-wasm wwwroot assets to copy into
    <OutputDir>/playground/.

.PARAMETER PreservePlayground
    Preserves an existing <OutputDir>/playground/ directory (and any .git worktree metadata)
    when refreshing static pages and docs locally without rebuilding browser-wasm.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = '',
    [string]$Version = '',
    [string]$PlaygroundDir = '',
    [switch]$PreservePlayground
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
$siteSrcDir = Join-Path $repoRoot 'site'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if (-not (Test-Path $siteSrcDir)) {
    throw "Site template directory not found: $siteSrcDir"
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot (Join-Path 'artifacts' 'pages')
} elseif (-not [System.IO.Path]::IsPathRooted($OutputDir)) {
    $OutputDir = Join-Path $repoRoot $OutputDir
}

# 1. Resolve version from parameter or Directory.Build.props
$propsPath = Join-Path $repoRoot 'Directory.Build.props'
$propsRaw = [System.IO.File]::ReadAllText($propsPath, [System.Text.Encoding]::UTF8)

if ([string]::IsNullOrWhiteSpace($Version)) {
    $verMatch = [regex]::Match($propsRaw, '<Version>([^<]+)</Version>')
    if (-not $verMatch.Success) {
        throw 'Could not read <Version> from Directory.Build.props.'
    }
    $Version = $verMatch.Groups[1].Value.Trim()
} else {
    $Version = ($Version.Trim() -replace '^v', '')
}

if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "Invalid SemVer 2.0 version '$Version'."
}

# 2. Discover all packable NuGet projects under src/
$srcDir = Join-Path $repoRoot 'src'
$packableCsprojs = @(
    Get-ChildItem -Path $srcDir -Recurse -Filter '*.csproj' |
        Where-Object { $_.BaseName -ne 'WowUI.LanguageServer' } |
        Sort-Object BaseName
)
if ($packableCsprojs.Count -eq 0) {
    throw "No packable projects discovered under $srcDir."
}

$packageCount = $packableCsprojs.Count
$snupkgCount = 0
$projectDescriptions = @{}

# Extract fallback descriptions stored in Directory.Build.props
$propsDescMatches = [regex]::Matches(
    $propsRaw,
    '\$\(MSBuildProjectName\)''\s*==\s*''(?<id>[^'']+)''[^>]*>\s*<Description>(?<desc>[^<]+)</Description>')
foreach ($pm in $propsDescMatches) {
    $projectDescriptions[$pm.Groups['id'].Value] = $pm.Groups['desc'].Value.Trim()
}

foreach ($proj in $packableCsprojs) {
    $projXmlText = [System.IO.File]::ReadAllText($proj.FullName, [System.Text.Encoding]::UTF8)
    if ($projXmlText -notmatch '<IncludeSymbols>\s*false\s*</IncludeSymbols>') {
        $snupkgCount++
    }
    $dm = [regex]::Match($projXmlText, '<Description>([^<]+)</Description>')
    if ($dm.Success) {
        $projectDescriptions[$proj.BaseName] = $dm.Groups[1].Value.Trim()
    }
}

# 3. Resolve VS Code & Visual Studio extension versions
$vscodePkgPath = Join-Path $repoRoot (Join-Path 'tooling' (Join-Path 'vscode-wowui' 'package.json'))
$vscodePkg = [System.IO.File]::ReadAllText($vscodePkgPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$vscodeVsixVersion = ([string]$vscodePkg.version).Trim()

$vsManifestPath = Join-Path $repoRoot (Join-Path 'tooling' (Join-Path 'vs-wowui' 'source.extension.vsixmanifest'))
[xml]$vsManifestXml = [System.IO.File]::ReadAllText($vsManifestPath, [System.Text.Encoding]::UTF8)
$vsNs = New-Object System.Xml.XmlNamespaceManager($vsManifestXml.NameTable)
$vsNs.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')
$vsVsixVersion = $vsManifestXml.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity/@Version', $vsNs).Value.Trim()

# 4. Resolve Native AOT budget baselines
$aotBudgetsPath = Join-Path $repoRoot (Join-Path 'build' 'aot-budgets.json')
$aotBudgets = [System.IO.File]::ReadAllText($aotBudgetsPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$budgetMap = @{}
foreach ($t in $aotBudgets.targets) {
    $budgetMap[$t.id] = $t
}

function Format-Metric([double]$value, [string]$fmt) {
    return $value.ToString($fmt, [System.Globalization.CultureInfo]::InvariantCulture)
}

$lspMb = Format-Metric ([double]$budgetMap['wowui-lsp'].baselineDeployableMb) '0.00'
$lspRttMs = Format-Metric ([double]$budgetMap['wowui-lsp'].baselineColdStartMedianMs) '0.#'
$desktopAotMb = Format-Metric ([double]$budgetMap['demo-desktop'].baselineDeployableMb) '0.00'
$galleryAotMb = Format-Metric ([double]$budgetMap['demo-gallery'].baselineDeployableMb) '0.00'
$hotreloadAotMb = Format-Metric ([double]$budgetMap['demo-hotreload'].baselineDeployableMb) '0.00'

# 5. Resolve release date from CHANGELOG.md
$changelogPath = Join-Path $repoRoot 'CHANGELOG.md'
$changelogRaw = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8)
$escapedVer = [regex]::Escape($Version)
$dateMatch = [regex]::Match($changelogRaw, "(?m)^## \[$escapedVer\]\s*-\s*(\d{4}-\d{2}-\d{2})")
if (-not $dateMatch.Success) {
    $dateMatch = [regex]::Match($changelogRaw, '(?m)^## \[[^\]]+\]\s*-\s*(\d{4}-\d{2}-\d{2})')
}
$updatedDate = if ($dateMatch.Success) {
    $dateMatch.Groups[1].Value
} else {
    [DateTime]::UtcNow.ToString('yyyy-MM-dd', [System.Globalization.CultureInfo]::InvariantCulture)
}

$tokenValues = @{
    'WOWUI_VERSION'       = $Version
    'PACKAGE_COUNT'       = [string]$packageCount
    'SNUPKG_COUNT'        = [string]$snupkgCount
    'VS_VSIX_VERSION'     = $vsVsixVersion
    'VSCODE_VSIX_VERSION' = $vscodeVsixVersion
    'LSP_AOT_MB'          = $lspMb
    'LSP_RTT_MS'          = $lspRttMs
    'DEMO_DESKTOP_AOT_MB' = $desktopAotMb
    'DEMO_GALLERY_AOT_MB' = $galleryAotMb
    'DEMO_HOTRELOAD_AOT_MB' = $hotreloadAotMb
    'UPDATED_DATE'        = $updatedDate
}

function Expand-SiteTokens([string]$text) {
    if ([string]::IsNullOrEmpty($text)) {
        return $text
    }
    $result = $text
    foreach ($key in $tokenValues.Keys) {
        $result = $result.Replace("{{$key}}", $tokenValues[$key])
    }
    return $result
}

function Write-Utf8Lf([string]$path, [string]$content) {
    $parent = Split-Path -Parent $path
    if (-not (Test-Path $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $normalized = $content.Replace("`r`n", "`n").Replace("`r", "`n")
    [System.IO.File]::WriteAllText($path, $normalized, $utf8NoBom)
}

function Infer-PackageTier([string]$pkgId) {
    if ($pkgId -match 'Compiler|DevTools|HotReload|Templates') { return 'tooling' }
    if ($pkgId -match 'Platform|Hosting|^WowUI\.(Desktop|Mobile|Browser)$') { return 'platform' }
    if ($pkgId -match 'Style|Layout|Rendering') { return 'engine' }
    if ($pkgId -match '^WowUI$|Core|Reactive|Mvvm') { return 'core' }
    return 'ui'
}

function Escape-JsSingleQuoted([string]$s) {
    if ([string]::IsNullOrEmpty($s)) { return '' }
    return $s.Replace('\', '\\').Replace("'", "\'").Replace("`r", '').Replace("`n", ' ')
}

# 6. Prepare output directory (preserving .git and optionally playground/)
if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
} else {
    $keepNames = @('.git')
    if ($PreservePlayground -and [string]::IsNullOrWhiteSpace($PlaygroundDir)) {
        $keepNames += 'playground'
    }
    Get-ChildItem -Path $OutputDir -Force | Where-Object { $keepNames -notcontains $_.Name } | ForEach-Object {
        Remove-Item -Path $_.FullName -Recurse -Force
    }
}

$outAssetsDir = Join-Path $OutputDir 'assets'
$outDocsDir = Join-Path $OutputDir (Join-Path 'content' 'docs')
New-Item -ItemType Directory -Path $outAssetsDir -Force | Out-Null
New-Item -ItemType Directory -Path $outDocsDir -Force | Out-Null

# 7. Copy & stamp root site files and assets
Write-Utf8Lf (Join-Path $OutputDir '.nojekyll') ''
$ghPagesGitignore = [System.IO.File]::ReadAllText((Join-Path $siteSrcDir 'gh-pages.gitignore'), [System.Text.Encoding]::UTF8)
Write-Utf8Lf (Join-Path $OutputDir '.gitignore') $ghPagesGitignore

foreach ($rootFile in @('index.html', 'docs.html', 'components.html', 'samples.html', 'ecosystem.html', 'tour.html', 'site.css', 'layers.svg')) {
    $raw = [System.IO.File]::ReadAllText((Join-Path $siteSrcDir $rootFile), [System.Text.Encoding]::UTF8)
    Write-Utf8Lf (Join-Path $OutputDir $rootFile) (Expand-SiteTokens $raw)
}

foreach ($assetTextFile in @('docs.css', 'home-fx.js', 'site-core.js', 'docs-app.js')) {
    $raw = [System.IO.File]::ReadAllText((Join-Path (Join-Path $siteSrcDir 'assets') $assetTextFile), [System.Text.Encoding]::UTF8)
    Write-Utf8Lf (Join-Path $outAssetsDir $assetTextFile) (Expand-SiteTokens $raw)
}

Copy-Item -Path (Join-Path (Join-Path $siteSrcDir 'assets') 'hero-engine.png') -Destination (Join-Path $outAssetsDir 'hero-engine.png') -Force

$readmeAssetsSrc = Join-Path $repoRoot (Join-Path 'docs' (Join-Path 'assets' 'readme'))
if (Test-Path $readmeAssetsSrc) {
    $outReadmeAssetsDir = Join-Path $outAssetsDir 'readme'
    New-Item -ItemType Directory -Path $outReadmeAssetsDir -Force | Out-Null
    Copy-Item -Path (Join-Path $readmeAssetsSrc '*') -Destination $outReadmeAssetsDir -Recurse -Force
}

# 8. Stamp catalog-data.js and auto-register any newly added packable src/ projects
$catalogRaw = [System.IO.File]::ReadAllText((Join-Path (Join-Path $siteSrcDir 'assets') 'catalog-data.js'), [System.Text.Encoding]::UTF8)
$catalogExpanded = Expand-SiteTokens $catalogRaw

$catalogPkgIds = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($m in [regex]::Matches($catalogExpanded, "\{\s*id:\s*'(?<id>WowUI(?:\.[^']+)?)'\s*,\s*tier:\s*'")) {
    [void]$catalogPkgIds.Add($m.Groups['id'].Value)
}

$autoAppendedLines = New-Object System.Collections.Generic.List[string]
foreach ($proj in $packableCsprojs) {
    if (-not $catalogPkgIds.Contains($proj.BaseName)) {
        $inferredTier = Infer-PackageTier $proj.BaseName
        $desc = if ($projectDescriptions.ContainsKey($proj.BaseName)) { $projectDescriptions[$proj.BaseName] } else { "$($proj.BaseName) NuGet package (v$Version)" }
        $escDesc = Escape-JsSingleQuoted $desc
        $autoAppendedLines.Add("    { id: '$($proj.BaseName)', tier: '$inferredTier', desc: '$escDesc', descEn: '$escDesc' }")
    }
}

if ($autoAppendedLines.Count -gt 0) {
    $insertion = ",`n" + ($autoAppendedLines -join ",`n")
    $catalogExpanded = [regex]::Replace(
        $catalogExpanded,
        '(\n  \],\s*\n\s*quickSearch:)',
        ($insertion + '$1'),
        1)
}

Write-Utf8Lf (Join-Path $outAssetsDir 'catalog-data.js') $catalogExpanded

# 9. Build all 24 documentation Markdown files, headings TOC, docs-manifest.json, search-index.json, and llms*.txt
$docsConfigPath = Join-Path $siteSrcDir 'docs-config.json'
$docsConfig = [System.IO.File]::ReadAllText($docsConfigPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json

function Get-MarkdownHeadings([string]$md) {
    $headings = New-Object System.Collections.Generic.List[object]
    $lines = $md.Replace("`r`n", "`n").Replace("`r", "`n").Split("`n")
    $inFence = $false
    $fenceChar = ''
    $fenceLen = 0

    foreach ($line in $lines) {
        $trimmed = $line.Trim()
        $fm = [regex]::Match($trimmed, '^(`{3,}|~{3,})')
        if ($fm.Success) {
            $ch = $fm.Groups[1].Value[0]
            $len = $fm.Groups[1].Value.Length
            if (-not $inFence) {
                $inFence = $true
                $fenceChar = $ch
                $fenceLen = $len
            } elseif ($ch -eq $fenceChar -and $len -ge $fenceLen -and $trimmed -match "^[$fenceChar]{$fenceLen,}\s*$") {
                $inFence = $false
            }
            continue
        }
        if ($inFence) {
            continue
        }

        $hm = [regex]::Match($trimmed, '^(#{2,3})\s+(.+?)\s*#*$')
        if ($hm.Success) {
            $lvl = $hm.Groups[1].Value.Length
            $rawH = $hm.Groups[2].Value
            $plainH = $rawH
            $plainH = [regex]::Replace($plainH, '`([^`]+)`', '$1')
            $plainH = [regex]::Replace($plainH, '\[([^\]]+)\]\([^)]+\)', '$1')
            $plainH = [regex]::Replace($plainH, '\*\*([^*]+)\*\*', '$1')
            $headings.Add([ordered]@{
                text  = $plainH.Trim()
                level = $lvl
            })
        }
    }
    return $headings.ToArray()
}

$manifestCategories = New-Object System.Collections.Generic.List[object]
foreach ($cat in $docsConfig.categories) {
    $manifestCategories.Add([ordered]@{
        id      = [string]$cat.id
        channel = [string]$cat.channel
        icon    = [string]$cat.icon
        title   = Expand-SiteTokens ([string]$cat.title)
        titleEn = Expand-SiteTokens ([string]$cat.titleEn)
    })
}

$manifestDocs = New-Object System.Collections.Generic.List[object]
$searchItems = New-Object System.Collections.Generic.List[object]
$llmsDocLines = New-Object System.Collections.Generic.List[string]
$llmsFullSections = New-Object System.Collections.Generic.List[string]

foreach ($st in $docsConfig.staticSearchItems) {
    $searchItems.Add([ordered]@{
        url      = [string]$st.url
        type     = [string]$st.type
        group    = Expand-SiteTokens ([string]$st.group)
        groupEn  = Expand-SiteTokens ([string]$st.groupEn)
        title    = Expand-SiteTokens ([string]$st.title)
        titleEn  = Expand-SiteTokens ([string]$st.titleEn)
        desc     = Expand-SiteTokens ([string]$st.desc)
        descEn   = Expand-SiteTokens ([string]$st.descEn)
        keywords = Expand-SiteTokens ([string]$st.keywords)
    })
}

foreach ($docDef in $docsConfig.docs) {
    $slug = [string]$docDef.slug
    $parts = New-Object System.Collections.Generic.List[string]
    foreach ($srcRel in $docDef.sources) {
        $srcPath = Join-Path $repoRoot ($srcRel.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
        if (-not (Test-Path $srcPath)) {
            throw "Documentation source file '$srcRel' for slug '$slug' does not exist."
        }
        $partRaw = [System.IO.File]::ReadAllText($srcPath, [System.Text.Encoding]::UTF8)
        if ($srcRel.StartsWith('site/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $partRaw = Expand-SiteTokens $partRaw
        }
        $parts.Add($partRaw.TrimEnd())
    }

    $sep = if ($null -ne $docDef.PSObject.Properties['separator']) { [string]$docDef.separator } else { "`n`n" }
    $combinedMd = ($parts -join $sep) + "`n"
    $relDocFile = "content/docs/$slug.md"
    Write-Utf8Lf (Join-Path $OutputDir ($relDocFile.Replace('/', [System.IO.Path]::DirectorySeparatorChar))) $combinedMd

    $headings = @(Get-MarkdownHeadings $combinedMd)
    $readMin = [Math]::Max(2, [int][Math]::Ceiling($combinedMd.Length / 900.0))

    $titleZh = Expand-SiteTokens ([string]$docDef.title)
    $titleEn = Expand-SiteTokens ([string]$docDef.titleEn)
    $sumZh = Expand-SiteTokens ([string]$docDef.summary)
    $sumEn = Expand-SiteTokens ([string]$docDef.summaryEn)
    $badge = Expand-SiteTokens ([string]$docDef.badge)
    $status = Expand-SiteTokens ([string]$docDef.status)
    $githubRel = [string]$docDef.github

    $manifestDocs.Add([ordered]@{
        slug      = $slug
        category  = [string]$docDef.category
        channel   = [string]$docDef.channel
        title     = $titleZh
        titleEn   = $titleEn
        summary   = $sumZh
        summaryEn = $sumEn
        badge     = $badge
        status    = $status
        github    = $githubRel
        file      = $relDocFile
        readMin   = $readMin
        headings  = $headings
    })

    $headingTrail = ($headings | ForEach-Object { $_.text }) -join ' - '
    $kw = "$slug $titleZh $titleEn $sumZh $headingTrail".Trim()
    $isTut = $slug -like 'tutorial*'
    $searchItems.Add([ordered]@{
        type     = 'doc'
        group    = $(if ($isTut) { [string]$docsConfig.tutorialGroup } else { [string]$docsConfig.docGroup })
        groupEn  = $(if ($isTut) { 'Tutorial' } else { 'Docs' })
        title    = $titleZh
        titleEn  = $titleEn
        desc     = $sumZh
        descEn   = $sumEn
        url      = "docs.html#/$slug"
        keywords = $kw
    })

    $siteBase = ([string]$docsConfig.siteUrl).TrimEnd('/')
    $llmsDocLines.Add("- [$titleZh ($titleEn)]($siteBase/docs.html#/$slug): $sumZh")

    if ([bool]$docDef.includeInLlmsFull) {
        $llmsFullSections.Add("# DOC: $titleZh ($githubRel)`n`n$combinedMd")
    }
}

$linkMapOrdered = [ordered]@{}
foreach ($prop in $docsConfig.linkMap.PSObject.Properties) {
    $linkMapOrdered[$prop.Name] = [string]$prop.Value
}

$manifestObj = [ordered]@{
    version    = $Version
    updatedAt  = $updatedDate
    repo       = [string]$docsConfig.repo
    categories = $manifestCategories.ToArray()
    docs       = $manifestDocs.ToArray()
    linkMap    = $linkMapOrdered
}

$manifestJson = $manifestObj | ConvertTo-Json -Depth 10
Write-Utf8Lf (Join-Path $outAssetsDir 'docs-manifest.json') $manifestJson

$searchJson = $searchItems.ToArray() | ConvertTo-Json -Depth 6
Write-Utf8Lf (Join-Path $outAssetsDir 'search-index.json') $searchJson

# 10. Generate llms.txt & llms-full.txt
$siteRootUrl = ([string]$docsConfig.siteUrl).TrimEnd('/')
$llmsTxt = @(
    '# WowUI'
    ''
    '> Native GPU declarative UI framework for .NET 11 / C# 15 with compile-time .wowui SFCs, zero Virtual DOM diffing, zero-reflection Native AOT, unified 6-platform hardware GPU rendering (WowUI.Rendering.Gpu default D3D11/Metal/GLES3/WebGL2 + pluggable Avalonia.NImpeller & Skwasm), and Ant Design / Arc Design ecosystems.'
    ''
    "- Version: v$Version ($packageCount lockstep NuGet packages, VS & VS Code extensions v$vscodeVsixVersion, MIT License)"
    "- Updated: $updatedDate"
    "- Website: $siteRootUrl/"
    "- Live Skwasm Playground: $siteRootUrl/playground/"
    "- Repository: $($docsConfig.repo)"
    "- Full Documentation Bundle: $siteRootUrl/llms-full.txt"
    ''
    '## Quick Commands'
    ''
    '```powershell'
    "dotnet new install WowUI.Templates::$Version"
    'dotnet new wowui-antd -n MyWowApp --fps 120'
    'cd MyWowApp'
    'dotnet run'
    '```'
    ''
    '## Core Architectural Rules'
    ''
    '- Zero runtime reflection, zero Reflection.Emit, zero dynamic: 100% Native AOT compatible (0 IL2xxx/IL3xxx warnings).'
    '- .wowui files compile at build time via Roslyn incremental source generator (WowUI.Compiler) into Retained UI Tree + Fine-Grained Signal Effect Slots + Typed CSS-in-C# StyleSheetBuilder.'
    '- Installing any single WowUI package (e.g. WowUI, WowUI.Desktop, WowUI.Mobile, WowUI.Browser, WowUI.AntDesign, WowUI.ArcDesign) automatically flows compile-time .wowui, [DesignToken], and CommunityToolkit.Mvvm source generators.'
    '- WowUI.Desktop.DevTools and WowUI.Mobile.DevTools enable Debug F12 DevTools v2 & Hot Reload and automatically strip 100% of dev/compiler DLLs in Release builds & publishes.'
    '- Default layout uses box-sizing: border-box and column-first Flexbox/Grid/Positioned pure C# layout engine (NodeArena SoA).'
    '- Three-tier Ant Design Token system: SeedToken -> Algorithm (Default/Dark/Compact) -> MapToken -> AliasToken -> ComponentToken (*TokenPatch).'
    '- Pluggable 6-platform GPU rendering over 19-command DisplayList IR: default WowUI.Rendering.Gpu (D3D11 / Metal / GLES 3.0 / WebGL 2.0), optional WowUI.Rendering.Impeller (UseImpeller()), and optional WowUI.Rendering.Web (UseSkiaWasm(), isolated from desktop AOT).'
    '- Reactive adapters: Glitch-Free Signal DAG core + WowUI.Reactive.R3 (UseR3(), primary for AOT/WASM) + WowUI.Reactive.Rx + CommunityToolkit.Mvvm.'
    ''
    '## Documentation'
    ''
    ($llmsDocLines -join "`n")
    ''
    '## Interactive & Catalog Pages'
    ''
    "- [Component Directory]($siteRootUrl/components.html): AntDesign (70), ArcDesign (276), Mobile (69), Charts (42), AI X (16), Web3 (12), LiveMarkdown (27-lang streaming), Controls, Lucide (2,199 icons)."
    "- [Sample Apps]($siteRootUrl/samples.html): QuickStart, Desktop, Gallery, ArcGallery, R3Arc, HotReload, Mobile, Browser, NoteDesk."
    "- [IDE & Ecosystem]($siteRootUrl/ecosystem.html): Visual Studio 2022/2026 VSIX (v$vsVsixVersion), VS Code VSIX (v$vscodeVsixVersion), wowui-lsp ($lspMb MB AOT), PreviewHost, F12 DevTools v2, $packageCount NuGet packages."
    "- [Engine Tour]($siteRootUrl/tour.html): Interactive Signal DAG, Token-CSS, and 6-stage GPU pipeline explorer."
    ''
) -join "`n"

Write-Utf8Lf (Join-Path $OutputDir 'llms.txt') $llmsTxt

$llmsFullHeader = @(
    "# WowUI - Full Documentation Context (v$Version)"
    ''
    "> Generated on $updatedDate from $($docsConfig.repo) ($packageCount lockstep NuGet packages, VS/VS Code extensions v$vscodeVsixVersion)."
    ''
    '================================================================================'
    ''
) -join "`n"

$llmsFullBody = $llmsFullHeader + ($llmsFullSections -join "`n`n================================================================================`n`n")
Write-Utf8Lf (Join-Path $OutputDir 'llms-full.txt') $llmsFullBody

# 11. Optional browser-wasm /playground/ copy & verification
if (-not [string]::IsNullOrWhiteSpace($PlaygroundDir)) {
    if (-not [System.IO.Path]::IsPathRooted($PlaygroundDir)) {
        $PlaygroundDir = Join-Path $repoRoot $PlaygroundDir
    }
    if (-not (Test-Path $PlaygroundDir)) {
        throw "PlaygroundDir does not exist: $PlaygroundDir"
    }

    $outPlaygroundDir = Join-Path $OutputDir 'playground'
    if (Test-Path $outPlaygroundDir) {
        Remove-Item -Path $outPlaygroundDir -Recurse -Force
    }
    New-Item -ItemType Directory -Path $outPlaygroundDir -Force | Out-Null
    Copy-Item -Path (Join-Path $PlaygroundDir '*') -Destination $outPlaygroundDir -Recurse -Force

    foreach ($reqPg in @(
        (Join-Path $outPlaygroundDir 'index.html'),
        (Join-Path $outPlaygroundDir 'wowui-skwasm.js'),
        (Join-Path (Join-Path $outPlaygroundDir '_framework') 'dotnet.js'),
        (Join-Path (Join-Path $outPlaygroundDir 'fonts') 'CascadiaCode.ttf')
    )) {
        if (-not (Test-Path $reqPg)) {
            throw "Missing required Playground asset after copy: $reqPg"
        }
    }
    $wasmBins = @(Get-ChildItem -Path (Join-Path $outPlaygroundDir '_framework') -Filter 'dotnet.native*.wasm' -ErrorAction SilentlyContinue)
    if ($wasmBins.Count -eq 0) {
        throw "No dotnet.native*.wasm found in $(Join-Path $outPlaygroundDir '_framework')."
    }
}

# 12. Integrity audit: verify required files exist and zero unreplaced {{TOKEN}} remain
$checkFiles = @(
    'index.html', 'docs.html', 'components.html', 'samples.html', 'ecosystem.html', 'tour.html',
    'site.css', 'layers.svg', 'llms.txt', 'llms-full.txt',
    'assets/catalog-data.js', 'assets/docs-manifest.json', 'assets/search-index.json',
    'assets/site-core.js', 'assets/docs-app.js', 'content/docs/ai-guide.md', 'content/docs/ide-toolchain.md'
)
foreach ($rel in $checkFiles) {
    $fp = Join-Path $OutputDir ($rel.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
    if (-not (Test-Path $fp)) {
        throw "Generated site verification failed: missing $rel"
    }
    $txt = [System.IO.File]::ReadAllText($fp, [System.Text.Encoding]::UTF8)
    $leftover = [regex]::Match($txt, '\{\{[A-Z0-9_]+\}\}')
    if ($leftover.Success) {
        throw "Unreplaced template token '$($leftover.Value)' found in generated file '$rel'."
    }
}

Write-Host "[build-pages] Built WowUI Pages v$Version ($updatedDate | $packageCount packages | VS $vsVsixVersion | VSCode $vscodeVsixVersion | $($manifestDocs.Count) docs) -> $OutputDir" -ForegroundColor Green
exit 0
