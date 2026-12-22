#Requires -Version 5.1
<#
.SYNOPSIS
    Packs all packable WowUI libraries into NuGet packages and runs an end-to-end
    out-of-repo consumer smoke test against the generated .nupkg artifacts.

.DESCRIPTION
    Steps executed in order (stops on first failure, returns exit code 0 on pass / 1 on fail):
      1. Pack         - runs dotnet pack across WowUI.slnx (-warnaserror) into artifacts/nupkgs/.
      2. Verify nupkg - checks every packable src/ library produced a .nupkg (and .snupkg where
                        applicable), no sample/test/CLI project was packed, and WowUI.Compiler
                        contains analyzers/dotnet/cs/WowUI.Compiler.dll plus
                        buildTransitive/WowUI.Compiler.props.
      3. Smoke test   - creates an isolated .NET 11 console project in a temp directory outside
                        the repository referencing ONLY local WowUI .nupkg packages, compiles a
                        real .wowui component (<style scoped lang="less" token="AliasToken"> +
                        <AntButton> + ConfigProvider) without manual <AdditionalFiles>, builds
                        with -warnaserror, runs it, and verifies layout, events, theming, and
                        [DesignToken] source generation.
      4. Desktop smoke - creates a second isolated consumer referencing ONLY WowUI.Desktop + WowUI.AntDesign
                        (no WowUI.Compiler reference), compiles a .wowui root component with constructor
                        injection, and runs it headless through WowUIDesktopApplication + UseAntDesign().
      5. Templates smoke - installs WowUI.Templates.<ver>.nupkg into an isolated dotnet new custom hive,
                        generates all 5 templates (wowui-desktop, wowui-antd, wowui-arc, wowui-mobile,
                        wowui-wasm) outside the repo, builds each with -warnaserror against local .nupkgs,
                        and runs each headless.

    This file is intentionally ASCII-only for Windows PowerShell 5.1 compatibility.

.PARAMETER Configuration
    Build configuration for dotnet pack and the smoke test. Default Release.

.PARAMETER OutputDir
    Output directory relative to repository root (or absolute path). Default artifacts/nupkgs.

.PARAMETER SkipSmokeTest
    Skip the external NuGet consumer smoke test (only pack and inspect .nupkg layout).

.PARAMETER KeepTempDir
    Preserve the temporary consumer smoke-test directory for diagnostics.

.EXAMPLE
    .\build\pack.ps1

.EXAMPLE
    .\build\pack.ps1 -Configuration Release -OutputDir artifacts\nupkgs
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$OutputDir = 'artifacts/nupkgs',
    [switch]$SkipSmokeTest,
    [switch]$KeepTempDir
)

$ErrorActionPreference = 'Continue'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot
$outputFullPath = if ([System.IO.Path]::IsPathRooted($OutputDir)) {
    [System.IO.Path]::GetFullPath($OutputDir)
} else {
    [System.IO.Path]::GetFullPath((Join-Path $repoRoot $OutputDir))
}

$results = New-Object System.Collections.Generic.List[object]

function Invoke-Native {
    param([string]$File, [string[]]$Arguments)
    $output = & $File @Arguments 2>&1 | ForEach-Object { "$_" }
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
}

function Write-Tail {
    param([string[]]$Lines, [int]$Count = 45)
    Write-Host '    ---- last output lines ----' -ForegroundColor DarkGray
    $Lines | Select-Object -Last $Count | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
}

function New-StepResult {
    param([bool]$Ok, [string]$Detail, [string[]]$Output)
    if (-not $Ok -and $Output) { Write-Tail -Lines $Output }
    return [pscustomobject]@{ Ok = $Ok; Detail = $Detail }
}

function Get-RepoPackageVersion {
    param([string]$Root)
    $propsPath = Join-Path $Root 'Directory.Build.props'
    [xml]$xml = Get-Content -Path $propsPath -Raw
    $node = $xml.SelectSingleNode('/Project/PropertyGroup/Version')
    if (-not $node -or [string]::IsNullOrWhiteSpace($node.InnerText)) {
        throw "Could not read <Version> from $propsPath"
    }
    return $node.InnerText.Trim()
}

function Get-ExpectedPackableIds {
    param([string]$Root)
    $srcDir = Join-Path $Root 'src'
    $projects = Get-ChildItem -Path $srcDir -Recurse -Filter '*.csproj' |
        Where-Object { $_.BaseName -ne 'WowUI.LanguageServer' } |
        Sort-Object BaseName
    return @($projects | ForEach-Object { $_.BaseName })
}

function Get-CentralPackageProperty {
    param([string]$Root, [string]$Name)
    [xml]$xml = Get-Content -Path (Join-Path $Root 'Directory.Packages.props') -Raw
    $node = $xml.SelectSingleNode("/Project/PropertyGroup/$Name")
    if (-not $node) { throw "Could not read <$Name> from Directory.Packages.props" }
    return $node.InnerText.Trim()
}

# Creates the isolated consumer feed: seeds cached third-party packages (never WowUI.*) from the host global
# cache so smoke tests run in seconds, and writes a nuget.config resolving every WowUI.* package strictly from
# the freshly packed output. Each seed is @(idPrefix, version); a $null version copies all cached versions.
function Initialize-SmokeWorkspace {
    param([string]$TempRoot, [string]$PackagesDir, [object[]]$Seeds)

    $globalCacheRun = Invoke-Native 'dotnet' @('nuget', 'locals', 'global-packages', '--list')
    $globalCacheDir = $null
    if ($globalCacheRun.ExitCode -eq 0) {
        $cacheLine = ($globalCacheRun.Output | Select-Object -First 1)
        if ($cacheLine -match 'global-packages:\s*(.+)$') {
            $candidateDir = $Matches[1].Trim()
            if (Test-Path $candidateDir) { $globalCacheDir = $candidateDir }
        }
    }
    if ($globalCacheDir) {
        Get-ChildItem -Path $globalCacheDir -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $dirName = $_.Name.ToLowerInvariant()
            foreach ($seed in $Seeds) {
                $prefix = $seed[0]
                $seedVersion = $seed[1]
                if ($dirName -ne $prefix -and -not $dirName.StartsWith($prefix, [System.StringComparison]::Ordinal)) { continue }
                if ($null -eq $seedVersion) {
                    Copy-Item -Path $_.FullName -Destination (Join-Path $PackagesDir $_.Name) -Recurse -Force
                }
                else {
                    $versionDir = Join-Path $_.FullName $seedVersion
                    if (Test-Path $versionDir) {
                        $targetDir = Join-Path $PackagesDir $_.Name
                        New-Item -Path $targetDir -ItemType Directory -Force | Out-Null
                        Copy-Item -Path $versionDir -Destination (Join-Path $targetDir $seedVersion) -Recurse -Force
                    }
                }
                break
            }
        }
    }

    $nugetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local-wowui" value="$outputFullPath" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local-wowui">
      <package pattern="WowUI.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@
    [System.IO.File]::WriteAllText((Join-Path $TempRoot 'nuget.config'), $nugetConfig, [System.Text.UTF8Encoding]::new($false))
}

$version = Get-RepoPackageVersion -Root $repoRoot
$expectedIds = Get-ExpectedPackableIds -Root $repoRoot

$steps = New-Object System.Collections.Generic.List[object]

$steps.Add(@{ Name = 'Pack'; Action = {
    if (Test-Path $outputFullPath) {
        Remove-Item -Path $outputFullPath -Recurse -Force
    }
    New-Item -Path $outputFullPath -ItemType Directory -Force | Out-Null

    $run = Invoke-Native 'dotnet' @(
        'pack', 'WowUI.slnx',
        '-c', $Configuration,
        '-p:EnableAndroidTarget=false',
        '-o', $outputFullPath,
        '-warnaserror',
        '-nologo',
        '-v', 'q'
    )
    if ($run.ExitCode -ne 0) {
        return New-StepResult $false "dotnet pack failed (exit $($run.ExitCode))" $run.Output
    }

    $nupkgs = @(Get-ChildItem -Path $outputFullPath -Filter '*.nupkg')
    $snupkgs = @(Get-ChildItem -Path $outputFullPath -Filter '*.snupkg')
    return New-StepResult $true "$($nupkgs.Count) .nupkg, $($snupkgs.Count) .snupkg ($Configuration, v$version)" $null
} })

$steps.Add(@{ Name = 'Verify nupkg layout'; Action = {
    $actualNupkgs = @(Get-ChildItem -Path $outputFullPath -Filter '*.nupkg' | Select-Object -ExpandProperty Name)
    $expectedNupkgs = @($expectedIds | ForEach-Object { "$($_).$version.nupkg" })

    $missing = @($expectedNupkgs | Where-Object { $actualNupkgs -notcontains $_ })
    if ($missing.Count -gt 0) {
        return New-StepResult $false ("Missing expected .nupkg(s): " + ($missing -join ', ')) $actualNupkgs
    }

    $unexpected = @($actualNupkgs | Where-Object { $expectedNupkgs -notcontains $_ })
    if ($unexpected.Count -gt 0) {
        return New-StepResult $false ("Unexpected non-library .nupkg(s): " + ($unexpected -join ', ')) $actualNupkgs
    }

    foreach ($id in $expectedIds) {
        $nupkgPath = Join-Path $outputFullPath "$id.$version.nupkg"
        $snupkgPath = Join-Path $outputFullPath "$id.$version.snupkg"

        if ($id -ne 'WowUI.Compiler' -and $id -ne 'WowUI.Templates' -and -not (Test-Path $snupkgPath)) {
            return New-StepResult $false "Missing symbol package: $id.$version.snupkg" $null
        }

        $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkgPath)
        try {
            $entries = @($zip.Entries | ForEach-Object { $_.FullName -replace '\\', '/' })
            if ($entries -notcontains 'README.md') {
                return New-StepResult $false "$id.$version.nupkg is missing README.md" $entries
            }

            $nuspecEntry = $zip.Entries | Where-Object { $_.FullName -like '*.nuspec' } | Select-Object -First 1
            if (-not $nuspecEntry) {
                return New-StepResult $false "$id.$version.nupkg is missing .nuspec" $entries
            }

            $sr = New-Object System.IO.StreamReader($nuspecEntry.Open())
            try { $nuspecText = $sr.ReadToEnd() } finally { $sr.Dispose() }

            if ($nuspecText -notmatch '<license type="expression">MIT</license>') {
                return New-StepResult $false "$id.$version.nupkg missing MIT license expression in nuspec" @($nuspecText)
            }
            if ($nuspecText -notmatch '<readme>README\.md</readme>') {
                return New-StepResult $false "$id.$version.nupkg missing <readme>README.md</readme> in nuspec" @($nuspecText)
            }

            if ($id -eq 'WowUI.Compiler') {
                $analyzerPath = 'analyzers/dotnet/cs/WowUI.Compiler.dll'
                $propsEntryPath = 'buildTransitive/WowUI.Compiler.props'
                if ($entries -notcontains $analyzerPath) {
                    return New-StepResult $false "WowUI.Compiler.$version.nupkg missing $analyzerPath" $entries
                }
                if ($entries -notcontains $propsEntryPath) {
                    return New-StepResult $false "WowUI.Compiler.$version.nupkg missing $propsEntryPath" $entries
                }
                $hasLib = @($entries | Where-Object { $_ -like 'lib/*' }).Count -gt 0
                if ($hasLib) {
                    return New-StepResult $false "WowUI.Compiler.$version.nupkg should not ship lib/ assemblies" $entries
                }

                $propsEntry = $zip.Entries | Where-Object { ($_.FullName -replace '\\', '/') -eq $propsEntryPath } | Select-Object -First 1
                $psr = New-Object System.IO.StreamReader($propsEntry.Open())
                try { $propsText = $psr.ReadToEnd() } finally { $psr.Dispose() }
                if ($propsText -notmatch 'AdditionalFiles' -or $propsText -notmatch 'Watch' -or $propsText -notmatch '\*\.wowui') {
                    return New-StepResult $false 'buildTransitive/WowUI.Compiler.props missing AdditionalFiles/Watch globs for *.wowui' @($propsText)
                }
            }

            # WowUI.Desktop, WowUI.Mobile, and WowUI.Browser must flow the .wowui source generator (analyzers + buildTransitive) to consumers.
            if ($id -eq 'WowUI.Desktop' -or $id -eq 'WowUI.Mobile' -or $id -eq 'WowUI.Browser') {
                if ($nuspecText -notmatch '<dependency id="WowUI\.Compiler" version="[^"]+" include="All"') {
                    return New-StepResult $false "$id nuspec must depend on WowUI.Compiler with include=`"All`"" @($nuspecText)
                }
                if ($nuspecText -notmatch '<dependency id="Microsoft\.Extensions\.Hosting"') {
                    return New-StepResult $false "$id nuspec must depend on Microsoft.Extensions.Hosting" @($nuspecText)
                }
            }

            # WowUI.Templates must declare PackageType=Template, ship zero lib/ assemblies, and contain all 5 template.json manifests.
            if ($id -eq 'WowUI.Templates') {
                if ($nuspecText -notmatch '<packageType\s+name="Template"') {
                    return New-StepResult $false 'WowUI.Templates nuspec must declare <packageType name="Template" />' @($nuspecText)
                }
                $hasLib = @($entries | Where-Object { $_ -like 'lib/*' }).Count -gt 0
                if ($hasLib) {
                    return New-StepResult $false "WowUI.Templates.$version.nupkg should not ship lib/ assemblies" $entries
                }
                foreach ($tpl in @('wowui-desktop', 'wowui-antd', 'wowui-arc', 'wowui-mobile', 'wowui-wasm')) {
                    $manifest = "content/$tpl/.template.config/template.json"
                    if ($entries -notcontains $manifest) {
                        return New-StepResult $false "WowUI.Templates.$version.nupkg missing $manifest" $entries
                    }
                }
            }
        }
        finally {
            $zip.Dispose()
        }
    }

    return New-StepResult $true "all $($expectedIds.Count) packages verified (analyzer + buildTransitive props + MIT + README + snupkg)" $null
} })

if (-not $SkipSmokeTest) {
    $steps.Add(@{ Name = 'Consumer smoke test'; Action = {
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('wowui-nuget-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        $projectDir = Join-Path $tempRoot 'ConsumerSmoke'
        $packagesDir = Join-Path $tempRoot 'packages'
        New-Item -Path $projectDir -ItemType Directory -Force | Out-Null
        New-Item -Path $packagesDir -ItemType Directory -Force | Out-Null

        try {
            Initialize-SmokeWorkspace -TempRoot $tempRoot -PackagesDir $packagesDir -Seeds @(
                @('communitytoolkit.mvvm', $null),
                @('sdcb.simdcodecs.', $null))

            # Intentionally omits <AdditionalFiles Include="**\*.wowui" /> to verify buildTransitive/WowUI.Compiler.props.
            $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>preview</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WowUI.AntDesign" Version="$version" />
    <PackageReference Include="WowUI.Compiler" Version="$version" />
  </ItemGroup>
</Project>
"@
            $csprojPath = Join-Path $projectDir 'ConsumerSmoke.csproj'
            [System.IO.File]::WriteAllText($csprojPath, $csproj, [System.Text.UTF8Encoding]::new($false))

            $wowui = @'
@namespace ConsumerSmoke
@using WowUI.AntDesign
@using WowUI.Reactive

@param ConfigProvider? ThemeConfig

<script>
public Signal<int> ClickCount { get; } = new(0);
public AntButton? ActionButtonRef { get; private set; }

public void Increment()
{
    ClickCount.Value++;
}
</script>

<template>
  <div class="smoke-card">
    <text class="smoke-title">Clicks: {ClickCount.Value}</text>
    <AntButton ref={ActionButtonRef}
               Config={ThemeConfig}
               Type={AntButtonType.Primary}
               Text="Boost"
               OnClick={Increment} />
  </div>
</template>

<style scoped lang="less" token="AliasToken">
@pad: 12px;

.smoke-card {
  flex-direction: column;
  width: 320px;
  padding: @pad;
  gap: @pad / 2;
  background: {token.ColorBgContainer};
  border: 1px solid {token.ColorBorder};
  border-radius: {token.BorderRadiusLG};
}

.smoke-title {
  font-size: {token.FontSizeLG};
  color: {token.ColorText};
}
</style>
'@
            [System.IO.File]::WriteAllText((Join-Path $projectDir 'SmokeCard.wowui'), $wowui, [System.Text.UTF8Encoding]::new($false))

            $tokenCs = @'
using WowUI.Style;

namespace ConsumerSmoke;

[DesignToken]
public readonly record struct ConsumerBadgeToken(
    AliasToken Alias,
    float PillHeight) : IComponentToken<ConsumerBadgeToken>
{
    static ConsumerBadgeToken IComponentToken<ConsumerBadgeToken>.FromAlias(in AliasToken alias)
        => FromAlias(in alias, default);

    public static ConsumerBadgeToken FromAlias(in AliasToken alias, in ConsumerBadgeTokenPatch patch = default)
    {
        var defaults = new ConsumerBadgeToken(alias, alias.ControlHeightSM);
        return patch.HasAnyOverride ? patch.ApplyTo(in defaults) : defaults;
    }
}
'@
            [System.IO.File]::WriteAllText((Join-Path $projectDir 'ConsumerBadgeToken.cs'), $tokenCs, [System.Text.UTF8Encoding]::new($false))

            $programCs = @'
using System;
using System.Globalization;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;
using ConsumerSmoke;

var arena = new NodeArena();
var scheduler = new ReactiveScheduler();
var layout = new FlexLayoutEngine();

using var scope = scheduler.EnterScope();

var config = new ConfigProvider(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Default],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#1677FF") }
});

var root = arena.CreateNode(ElementTag.Root, "SmokeRoot");
using var card = new SmokeCard { ThemeConfig = config };
card.Mount(arena, root);
card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
scheduler.FlushFrame();

if (card.ActionButtonRef is null || card.ActionButtonRef.RootNode.IsNone)
{
    Console.Error.WriteLine("AntButton ref was not mounted.");
    return 1;
}

var lightBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(arena, card.RootNode).BackgroundRgba);
var lightBtnBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(arena, card.ActionButtonRef.RootNode).BackgroundRgba);
if (lightBtnBg != config.Theme.Value.Alias.ColorPrimary)
{
    Console.Error.WriteLine($"Expected AntButton primary bg {config.Theme.Value.Alias.ColorPrimary.ToHex()}, got {lightBtnBg.ToHex()}.");
    return 1;
}

layout.ComputeLayout(arena, root, 640f, 480f);
var cardBox = arena.GetBoxModel(card.RootNode).BorderBox;
if (cardBox.Width < 319f || cardBox.Height <= 0f)
{
    Console.Error.WriteLine($"Unexpected card layout box: {cardBox.Width}x{cardBox.Height}.");
    return 1;
}

arena.DispatchEvent(card.ActionButtonRef.RootNode, EventKind.Click);
scheduler.FlushFrame();

if (card.ClickCount.Peek() != 1)
{
    Console.Error.WriteLine($"Expected ClickCount=1 after AntButton click, got {card.ClickCount.Peek()}.");
    return 1;
}

var titleNode = arena.GetTopology(card.RootNode).FirstChild;
var titleText = arena.GetText(titleNode);
if (!string.Equals(titleText, "Clicks: 1", StringComparison.Ordinal))
{
    Console.Error.WriteLine($"Expected reactive text 'Clicks: 1', got '{titleText}'.");
    return 1;
}

config.UpdateTheme(new ThemeConfig
{
    Algorithms = [ThemeAlgorithm.Dark],
    Token = new SeedTokenPatch { ColorPrimary = ColorRgba.FromHex("#722ED1") }
});
card.ApplyTheme(arena, config.Theme.Value, config.StyleCache);
scheduler.FlushFrame();

var darkBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(arena, card.RootNode).BackgroundRgba);
if (darkBg == lightBg)
{
    Console.Error.WriteLine("Dark theme did not update scoped LESS component background.");
    return 1;
}

var badgePatch = new ConsumerBadgeTokenPatch { PillHeight = 28f };
var badgeToken = ConsumerBadgeToken.FromAlias(config.Theme.Value.Alias, in badgePatch);
if (MathF.Abs(badgeToken.PillHeight - 28f) > 0.01f)
{
    Console.Error.WriteLine($"Expected generated ConsumerBadgeTokenPatch PillHeight=28, got {badgeToken.PillHeight}.");
    return 1;
}

card.Unmount(arena);
if (arena.ActiveCount != 1)
{
    Console.Error.WriteLine($"Expected clean unmount leaving only root node (ActiveCount=1), got {arena.ActiveCount}.");
    return 1;
}

Console.WriteLine(string.Format(
    CultureInfo.InvariantCulture,
    "[NuGetSmoke] PASS | Clicks={0} | LightBg={1} | DarkBg={2} | Layout={3:F0}x{4:F0} | PatchHeight={5:F0}",
    card.ClickCount.Peek(),
    lightBg.ToHex(),
    darkBg.ToHex(),
    cardBox.Width,
    cardBox.Height,
    badgeToken.PillHeight));
return 0;
'@
            [System.IO.File]::WriteAllText((Join-Path $projectDir 'Program.cs'), $programCs, [System.Text.UTF8Encoding]::new($false))

            Push-Location $projectDir
            try {
                $buildRun = Invoke-Native 'dotnet' @(
                    'build', $csprojPath,
                    '-c', $Configuration,
                    "-p:RestorePackagesPath=$packagesDir",
                    '-warnaserror',
                    '-nologo',
                    '-v', 'q'
                )
                if ($buildRun.ExitCode -ne 0) {
                    return New-StepResult $false "consumer dotnet build failed (exit $($buildRun.ExitCode))" $buildRun.Output
                }

                # Confirm buildTransitive/WowUI.Compiler.props populated Watch items for *.wowui too.
                $watchRun = Invoke-Native 'dotnet' @(
                    'msbuild', $csprojPath,
                    '-nologo',
                    '-getItem:Watch',
                    "-p:RestorePackagesPath=$packagesDir"
                )
                if ($watchRun.ExitCode -ne 0 -or (($watchRun.Output -join "`n") -notmatch 'SmokeCard\.wowui')) {
                    return New-StepResult $false 'buildTransitive/WowUI.Compiler.props did not inject Watch item for SmokeCard.wowui' $watchRun.Output
                }

                $execRun = Invoke-Native 'dotnet' @(
                    'run', '--project', $csprojPath,
                    '-c', $Configuration,
                    '--no-build'
                )
                if ($execRun.ExitCode -ne 0) {
                    return New-StepResult $false "consumer app exited with code $($execRun.ExitCode)" $execRun.Output
                }

                $passLine = ($execRun.Output | Where-Object { $_ -match '^\[NuGetSmoke\] PASS' } | Select-Object -Last 1)
                if (-not $passLine) {
                    return New-StepResult $false 'missing [NuGetSmoke] PASS marker in consumer output' $execRun.Output
                }

                return New-StepResult $true $passLine.Trim() $null
            }
            finally {
                Pop-Location
            }
        }
        finally {
            if (-not $KeepTempDir -and (Test-Path $tempRoot)) {
                Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    } })

    # Single-package desktop consumer: only WowUI.Desktop + WowUI.AntDesign, no WowUI.Compiler reference and no
    # <AdditionalFiles>, proving the source generator flows through WowUI.Desktop. Runs headless (no GPU).
    $steps.Add(@{ Name = 'Desktop consumer smoke test'; Action = {
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('wowui-desktop-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        $projectDir = Join-Path $tempRoot 'DesktopSmoke'
        $packagesDir = Join-Path $tempRoot 'packages'
        New-Item -Path $projectDir -ItemType Directory -Force | Out-Null
        New-Item -Path $packagesDir -ItemType Directory -Force | Out-Null

        try {
            $nimpellerVersion = Get-CentralPackageProperty -Root $repoRoot -Name 'AvaloniaNImpellerVersion'
            Initialize-SmokeWorkspace -TempRoot $tempRoot -PackagesDir $packagesDir -Seeds @(
                @('communitytoolkit.mvvm', $null),
                @('sdcb.simdcodecs.', $null),
                @('avalonia.nimpeller', $nimpellerVersion))

            $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <LangVersion>preview</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WowUI.Desktop" Version="$version" />
    <PackageReference Include="WowUI.AntDesign" Version="$version" />
  </ItemGroup>
</Project>
"@
            $csprojPath = Join-Path $projectDir 'DesktopSmoke.csproj'
            [System.IO.File]::WriteAllText($csprojPath, $csproj, [System.Text.UTF8Encoding]::new($false))

            $wowui = @'
@namespace DesktopSmoke
@using WowUI.AntDesign
@using WowUI.Reactive

<script>
private readonly CounterService _counter;

public MainView(CounterService counter)
{
    _counter = counter;
}

public AntButton? ActionButtonRef { get; private set; }
public Signal<int> Clicks { get; } = new(0);

public void Increment()
{
    Clicks.Value = _counter.Next();
}
</script>

<template>
  <div class="page">
    <text class="title">Clicks: {Clicks.Value}</text>
    <AntButton ref={ActionButtonRef} Type={AntButtonType.Primary} Text="Go" OnClick={Increment} />
  </div>
</template>

<style scoped lang="less" token="AliasToken">
.page {
  flex-direction: column;
  padding: 16px;
  gap: 8px;
  background: {token.ColorBgContainer};
}

.title {
  font-size: {token.FontSizeLG};
  color: {token.ColorText};
}
</style>
'@
            [System.IO.File]::WriteAllText((Join-Path $projectDir 'MainView.wowui'), $wowui, [System.Text.UTF8Encoding]::new($false))

            $programCs = @'
using DesktopSmoke;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Desktop;
using WowUI.Style;

var builder = WowUIDesktopApplication.CreateBuilder(["--headless", "--smoke-test", "5"]);
builder.Logging.ClearProviders();
builder.Services.AddSingleton<CounterService>();
builder.UseAntDesign();
using var app = builder.Build();

string buttonBg;
using (var session = app.CreateSession<MainView>())
{
    var view = (MainView)session.RootComponent!;
    _ = session.RenderFrame(16.0);
    var button = view.ActionButtonRef!.RootNode;
    var primary = app.Services.GetRequiredService<ConfigProvider>().Theme.Value.Alias.ColorPrimary;
    var bg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(session.Arena, button).BackgroundRgba);
    if (bg != primary)
    {
        Console.Error.WriteLine($"Expected UseAntDesign() primary button background {primary.ToHex()}, got {bg.ToHex()}.");
        return 1;
    }
    buttonBg = bg.ToHex();

    var rect = OverlayPositioner.ComputeNodeViewportRect(session.Arena, button);
    ((HeadlessDesktopWindow)session.Window).SimulateClick(rect.X + rect.Width * 0.5f, rect.Y + rect.Height * 0.5f);
    _ = session.RenderFrame(16.0);
    if (view.Clicks.Peek() != 1)
    {
        Console.Error.WriteLine($"Expected 1 routed click through the injected CounterService, got {view.Clicks.Peek()}.");
        return 1;
    }
}

var runExit = app.Run<MainView>();
if (runExit != 0)
{
    Console.Error.WriteLine($"Headless Run<MainView>() returned {runExit}.");
    return 1;
}

Console.WriteLine($"[DesktopNuGetSmoke] PASS | Clicks=1 | ButtonBg={buttonBg} | RunFrames={app.Options.AutoExitAfterFrames} | RunExit={runExit}");
return 0;

namespace DesktopSmoke
{
    public sealed class CounterService
    {
        private int _count;
        public int Next() => ++_count;
    }
}
'@
            [System.IO.File]::WriteAllText((Join-Path $projectDir 'Program.cs'), $programCs, [System.Text.UTF8Encoding]::new($false))

            $buildRun = Invoke-Native 'dotnet' @(
                'build', $csprojPath,
                '-c', $Configuration,
                "-p:RestorePackagesPath=$packagesDir",
                '-warnaserror',
                '-nologo',
                '-v', 'q'
            )
            if ($buildRun.ExitCode -ne 0) {
                return New-StepResult $false "desktop consumer dotnet build failed (exit $($buildRun.ExitCode))" $buildRun.Output
            }

            $execRun = Invoke-Native 'dotnet' @('run', '--project', $csprojPath, '-c', $Configuration, '--no-build')
            if ($execRun.ExitCode -ne 0) {
                return New-StepResult $false "desktop consumer app exited with code $($execRun.ExitCode)" $execRun.Output
            }

            $passLine = ($execRun.Output | Where-Object { $_ -match '^\[DesktopNuGetSmoke\] PASS' } | Select-Object -Last 1)
            if (-not $passLine) {
                return New-StepResult $false 'missing [DesktopNuGetSmoke] PASS marker in desktop consumer output' $execRun.Output
            }
            return New-StepResult $true $passLine.Trim() $null
        }
        finally {
            if (-not $KeepTempDir -and (Test-Path $tempRoot)) {
                Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    } })

    # Official dotnet new templates smoke test: install WowUI.Templates into an isolated custom hive,
    # instantiate all 5 templates outside the repo, build with -warnaserror, and run headless.
    $steps.Add(@{ Name = 'Templates smoke test'; Action = {
        $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('wowui-templates-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
        $hiveDir = Join-Path $tempRoot 'hive'
        $packagesDir = Join-Path $tempRoot 'packages'
        New-Item -Path $hiveDir -ItemType Directory -Force | Out-Null
        New-Item -Path $packagesDir -ItemType Directory -Force | Out-Null

        try {
            $nimpellerVersion = Get-CentralPackageProperty -Root $repoRoot -Name 'AvaloniaNImpellerVersion'
            Initialize-SmokeWorkspace -TempRoot $tempRoot -PackagesDir $packagesDir -Seeds @(
                @('communitytoolkit.mvvm', $null),
                @('sdcb.simdcodecs.', $null),
                @('avalonia.nimpeller', $nimpellerVersion),
                @('skiasharp', $null),
                @('microsoft.extensions.', $null))

            $templatesNupkg = Join-Path $outputFullPath "WowUI.Templates.$version.nupkg"
            $installRun = Invoke-Native 'dotnet' @('new', 'install', $templatesNupkg, '--debug:custom-hive', $hiveDir)
            if ($installRun.ExitCode -ne 0) {
                return New-StepResult $false "dotnet new install WowUI.Templates failed (exit $($installRun.ExitCode))" $installRun.Output
            }

            $listRun = Invoke-Native 'dotnet' @('new', 'list', '--debug:custom-hive', $hiveDir)
            $listText = $listRun.Output -join "`n"
            $templateCases = @(
                @{ ShortName = 'wowui-desktop'; AppName = 'SmokeDesktopApp'; NewArgs = @('--fps', '60');  ExpectedFpsToken = '60';    UiFile = 'MainView.wowui';           RunArgs = @('--', '--headless', '--fps', '120') },
                @{ ShortName = 'wowui-antd';    AppName = 'SmokeAntdApp';    NewArgs = @('--fps', '144'); ExpectedFpsToken = '144';   UiFile = 'Pages\SettingsPage.wowui'; RunArgs = @('--', '--headless') },
                @{ ShortName = 'wowui-arc';     AppName = 'SmokeArcApp';     NewArgs = @();               ExpectedFpsToken = 'vsync'; UiFile = 'MainView.wowui';           RunArgs = @('--', '--headless') },
                @{ ShortName = 'wowui-mobile';  AppName = 'SmokeMobileApp';  NewArgs = @();               ExpectedFpsToken = $null;   UiFile = $null;                      RunArgs = @() },
                @{ ShortName = 'wowui-wasm';    AppName = 'SmokeWasmApp';    NewArgs = @();               ExpectedFpsToken = $null;   UiFile = $null;                      RunArgs = @() }
            )

            foreach ($tc in $templateCases) {
                if ($listText -notmatch [regex]::Escape($tc.ShortName)) {
                    return New-StepResult $false "dotnet new list missing template '$($tc.ShortName)'" $listRun.Output
                }
            }

            foreach ($tc in $templateCases) {
                $shortName = $tc.ShortName
                $appName = $tc.AppName
                $appDir = Join-Path $tempRoot $appName

                $newCmdArgs = @('new', $shortName, '-n', $appName, '-o', $appDir, '--debug:custom-hive', $hiveDir) + $tc.NewArgs
                $newRun = Invoke-Native 'dotnet' $newCmdArgs
                if ($newRun.ExitCode -ne 0) {
                    return New-StepResult $false "dotnet new $shortName failed (exit $($newRun.ExitCode))" $newRun.Output
                }

                if ($tc.ExpectedFpsToken) {
                    $programText = [System.IO.File]::ReadAllText((Join-Path $appDir 'Program.cs'))
                    $expectedSnippet = 'TryParseTargetFps("' + $tc.ExpectedFpsToken + '"'
                    if ($programText -notmatch [regex]::Escape($expectedSnippet)) {
                        return New-StepResult $false "template $shortName Program.cs missing expected FPS token '$expectedSnippet'" @($programText)
                    }
                    $uiText = [System.IO.File]::ReadAllText((Join-Path $appDir $tc.UiFile))
                    if ($uiText -notmatch 'VSync') {
                        return New-StepResult $false "template $shortName UI file '$($tc.UiFile)' lost its VSync label after --fps replacement" @($uiText)
                    }
                }

                $csprojPath = Join-Path $appDir "$appName.csproj"
                if (-not (Test-Path $csprojPath)) {
                    return New-StepResult $false "dotnet new $shortName did not produce $appName.csproj" $newRun.Output
                }

                $buildCmdArgs = @(
                    'build', $csprojPath,
                    '-c', $Configuration,
                    "-p:RestorePackagesPath=$packagesDir",
                    '-warnaserror',
                    '-nologo',
                    '-v', 'q'
                )
                $runExtraProps = @()
                if ($shortName -eq 'wowui-mobile') {
                    $buildCmdArgs += '-p:EnableAndroidTarget=false'
                    $runExtraProps += '-p:EnableAndroidTarget=false'
                }
                $buildRun = Invoke-Native 'dotnet' $buildCmdArgs
                if ($buildRun.ExitCode -ne 0) {
                    return New-StepResult $false "template $shortName dotnet build failed (exit $($buildRun.ExitCode))" $buildRun.Output
                }

                $runArgs = @('run', '--project', $csprojPath, '-c', $Configuration, '--no-build') + $runExtraProps + $tc.RunArgs
                $execRun = Invoke-Native 'dotnet' $runArgs
                if ($execRun.ExitCode -ne 0) {
                    return New-StepResult $false "template $shortName headless run failed (exit $($execRun.ExitCode))" $execRun.Output
                }
            }

            return New-StepResult $true "[TemplatesSmoke] PASS | 5/5 templates (wowui-desktop, wowui-antd, wowui-arc, wowui-mobile, wowui-wasm) generated, built (-warnaserror), and ran headless" $null
        }
        finally {
            if (-not $KeepTempDir -and (Test-Path $tempRoot)) {
                Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    } })
}

Push-Location $repoRoot
$failed = $false
try {
    Write-Host "WowUI pack | repo: $repoRoot | version: $version | configuration: $Configuration | out: $outputFullPath" -ForegroundColor Cyan
    Write-Host ('dotnet SDK ' + (& dotnet --version))

    foreach ($step in $steps) {
        if ($failed) {
            $results.Add([pscustomobject]@{ Step = $step.Name; Result = 'SKIP'; Seconds = 0; Detail = 'previous step failed' })
            continue
        }

        Write-Host ''
        Write-Host "==> $($step.Name)" -ForegroundColor Cyan
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        try {
            $outcome = & $step.Action
        }
        catch {
            $outcome = [pscustomobject]@{ Ok = $false; Detail = $_.Exception.Message }
        }
        $sw.Stop()

        $ok = [bool]$outcome.Ok
        $results.Add([pscustomobject]@{
            Step    = $step.Name
            Result  = $(if ($ok) { 'PASS' } else { 'FAIL' })
            Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
            Detail  = $outcome.Detail
        })

        if ($ok) {
            Write-Host "    PASS - $($outcome.Detail)" -ForegroundColor Green
        }
        else {
            Write-Host "    FAIL - $($outcome.Detail)" -ForegroundColor Red
            $failed = $true
        }
    }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host '==== Summary ====' -ForegroundColor Cyan
$results | Format-Table -AutoSize -Wrap | Out-String -Width 200 | Write-Host

if ($failed) {
    Write-Host 'PACK FAILED' -ForegroundColor Red
    exit 1
}

Write-Host 'PACK PASSED' -ForegroundColor Green
exit 0
