#Requires -Version 5.1
<#
.SYNOPSIS
    Pushes packed WowUI NuGet packages (.nupkg + .snupkg) to a NuGet v3 feed (default: the BaGetter test feed)
    and verifies the feed serves them.

.DESCRIPTION
    Steps executed in order (stops on first failure, exit code 0 on pass / 1 on fail):
      1. Push          - dotnet nuget push for every WowUI.*.<version>.nupkg in -PackagesDir (--skip-duplicate);
                         matching .snupkg symbol packages are pushed automatically when the feed supports them.
      2. Verify feed   - queries <feed>/v3/package/<id>/index.json and checks each pushed version is listed.
      3. Remote install (unless -SkipInstallCheck) - restores a clean consumer referencing WowUI.Desktop +
                         WowUI.AntDesign with WowUI.* mapped ONLY to the remote feed, builds it with -warnaserror
                         and runs it headless.

    Run build/pack.ps1 first. The API key is read from -ApiKey, the WOWUI_NUGET_API_KEY environment variable
    (process, then user scope) or NUGET_API_KEY in the git-ignored repository .env file, and is never printed;
    feeds without an API key need none of them.

    This file is intentionally ASCII-only for Windows PowerShell 5.1 compatibility.

.EXAMPLE
    .\build\pack.ps1
    .\build\push.ps1

.EXAMPLE
    .\build\push.ps1 -Source https://bagetter.easilynet.top/v3/index.json -SkipInstallCheck
#>
[CmdletBinding()]
param(
    [string]$Source = 'https://bagetter.easilynet.top/v3/index.json',
    [string]$PackagesDir = 'artifacts/nupkgs',
    [string]$ApiKey = $env:WOWUI_NUGET_API_KEY,
    [switch]$SkipInstallCheck,
    [switch]$KeepTempDir
)

$ErrorActionPreference = 'Continue'

# Fall back to the user-level variable so a key saved with
# [Environment]::SetEnvironmentVariable('WOWUI_NUGET_API_KEY', '<key>', 'User') works without restarting the shell.
if ([string]::IsNullOrWhiteSpace($ApiKey)) {
    $ApiKey = [Environment]::GetEnvironmentVariable('WOWUI_NUGET_API_KEY', 'User')
}

$repoRoot = Split-Path -Parent $PSScriptRoot

# Last fallback: NUGET_API_KEY / WOWUI_NUGET_API_KEY in the git-ignored repository .env file.
$envFile = Join-Path $repoRoot '.env'
if ([string]::IsNullOrWhiteSpace($ApiKey) -and (Test-Path $envFile)) {
    $keyLine = Get-Content -Path $envFile | Where-Object { $_ -match '^\s*(WOWUI_)?NUGET_API_KEY\s*=' } | Select-Object -First 1
    if ($keyLine) {
        $ApiKey = ($keyLine -split '=', 2)[1].Trim().Trim('"').Trim("'")
    }
}
$packagesFullPath = if ([System.IO.Path]::IsPathRooted($PackagesDir)) {
    [System.IO.Path]::GetFullPath($PackagesDir)
} else {
    [System.IO.Path]::GetFullPath((Join-Path $repoRoot $PackagesDir))
}

function Invoke-Native {
    param([string]$File, [string[]]$Arguments)
    $output = & $File @Arguments 2>&1 | ForEach-Object { "$_" }
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
}

function Write-Tail {
    param([string[]]$Lines, [int]$Count = 40)
    $Lines | Select-Object -Last $Count | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
}

function Get-RepoPackageVersion {
    [xml]$xml = Get-Content -Path (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $node = $xml.SelectSingleNode('/Project/PropertyGroup/Version')
    if (-not $node) { throw 'Could not read <Version> from Directory.Build.props' }
    return $node.InnerText.Trim()
}

function Get-PackageBaseAddress {
    param([string]$IndexUrl)
    $index = Invoke-RestMethod -Uri $IndexUrl -UseBasicParsing -TimeoutSec 60
    $resource = $index.resources | Where-Object { $_.'@type' -like 'PackageBaseAddress/*' } | Select-Object -First 1
    if (-not $resource) { throw "Feed $IndexUrl exposes no PackageBaseAddress resource." }
    return $resource.'@id'.TrimEnd('/')
}

function Fail {
    param([string]$Message, [string[]]$Output)
    Write-Host "FAIL - $Message" -ForegroundColor Red
    if ($Output) { Write-Tail -Lines $Output }
    exit 1
}

$version = Get-RepoPackageVersion
$nupkgs = @(Get-ChildItem -Path $packagesFullPath -Filter "WowUI*.$version.nupkg" -ErrorAction SilentlyContinue | Sort-Object Name)
if ($nupkgs.Count -eq 0) {
    Fail "No WowUI*.$version.nupkg found in $packagesFullPath. Run .\build\pack.ps1 first."
}

Write-Host "WowUI push | feed: $Source | version: $version | packages: $($nupkgs.Count)" -ForegroundColor Cyan

# 1. Push
Write-Host ''
Write-Host '==> Push' -ForegroundColor Cyan
foreach ($nupkg in $nupkgs) {
    $arguments = @('nuget', 'push', $nupkg.FullName, '--source', $Source, '--skip-duplicate', '--timeout', '600')
    if (-not [string]::IsNullOrWhiteSpace($ApiKey)) { $arguments += @('--api-key', $ApiKey) }
    $run = Invoke-Native 'dotnet' $arguments
    if ($run.ExitCode -ne 0) {
        Fail "dotnet nuget push failed for $($nupkg.Name) (exit $($run.ExitCode))" $run.Output
    }
    $hasSymbols = Test-Path ([System.IO.Path]::ChangeExtension($nupkg.FullName, '.snupkg'))
    Write-Host ("    pushed {0}{1}" -f $nupkg.Name, $(if ($hasSymbols) { ' (+ .snupkg)' } else { '' })) -ForegroundColor Green
}

# 2. Verify feed
Write-Host ''
Write-Host '==> Verify feed' -ForegroundColor Cyan
try {
    $baseAddress = Get-PackageBaseAddress -IndexUrl $Source
}
catch {
    Fail $_.Exception.Message
}
$suffix = ".$version.nupkg"
foreach ($nupkg in $nupkgs) {
    $id = $nupkg.Name.Substring(0, $nupkg.Name.Length - $suffix.Length)
    $url = "$baseAddress/$($id.ToLowerInvariant())/index.json"
    try {
        $versions = @((Invoke-RestMethod -Uri $url -UseBasicParsing -TimeoutSec 60).versions)
    }
    catch {
        Fail "Feed does not list $id ($url): $($_.Exception.Message)"
    }
    if ($versions -notcontains $version.ToLowerInvariant()) {
        Fail "Feed lists $id but not version $version (has: $($versions -join ', '))"
    }
}
Write-Host "    PASS - all $($nupkgs.Count) packages listed at $baseAddress" -ForegroundColor Green

if ($SkipInstallCheck) {
    Write-Host ''
    Write-Host 'PUSH PASSED (install check skipped)' -ForegroundColor Green
    exit 0
}

# 3. Remote install
Write-Host ''
Write-Host '==> Remote install' -ForegroundColor Cyan
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('wowui-remote-smoke-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$projectDir = Join-Path $tempRoot 'RemoteSmoke'
$packagesCache = Join-Path $tempRoot 'packages'
New-Item -Path $projectDir -ItemType Directory -Force | Out-Null
New-Item -Path $packagesCache -ItemType Directory -Force | Out-Null
try {
    $nugetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="wowui-remote" value="$Source" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="wowui-remote">
      <package pattern="WowUI" />
      <package pattern="WowUI.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@
    [System.IO.File]::WriteAllText((Join-Path $tempRoot 'nuget.config'), $nugetConfig, [System.Text.UTF8Encoding]::new($false))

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
    $csprojPath = Join-Path $projectDir 'RemoteSmoke.csproj'
    [System.IO.File]::WriteAllText($csprojPath, $csproj, [System.Text.UTF8Encoding]::new($false))

    $wowui = @'
@namespace RemoteSmoke
@using WowUI.AntDesign

<template>
  <div class="page">
    <text class="title">Installed from the remote feed</text>
    <AntButton Type={AntButtonType.Primary} Text="OK" />
  </div>
</template>

<style scoped lang="less" token="AliasToken">
.page { flex-direction: column; padding: 16px; gap: 8px; }
.title { font-size: {token.FontSizeLG}; color: {token.ColorText}; }
</style>
'@
    [System.IO.File]::WriteAllText((Join-Path $projectDir 'MainView.wowui'), $wowui, [System.Text.UTF8Encoding]::new($false))

    $programCs = @'
using Microsoft.Extensions.Logging;
using RemoteSmoke;
using WowUI.AntDesign;
using WowUI.Desktop;

var builder = WowUIDesktopApplication.CreateBuilder(["--headless", "--smoke-test", "3"]);
builder.Logging.ClearProviders();
builder.UseAntDesign();
using var app = builder.Build();
var exit = app.Run<MainView>();
Console.WriteLine($"[RemoteNuGetSmoke] {(exit == 0 ? "PASS" : "FAIL")} | Exit={exit}");
return exit;
'@
    [System.IO.File]::WriteAllText((Join-Path $projectDir 'Program.cs'), $programCs, [System.Text.UTF8Encoding]::new($false))

    $build = Invoke-Native 'dotnet' @('build', $csprojPath, '-c', 'Release', "-p:RestorePackagesPath=$packagesCache", '-p:RestoreNoHttpCache=true', '-warnaserror', '-nologo', '-v', 'q')
    if ($build.ExitCode -ne 0) { Fail "remote consumer build failed (exit $($build.ExitCode))" $build.Output }

    $run = Invoke-Native 'dotnet' @('run', '--project', $csprojPath, '-c', 'Release', '--no-build')
    $passLine = $run.Output | Where-Object { $_ -match '^\[RemoteNuGetSmoke\] PASS' } | Select-Object -Last 1
    if ($run.ExitCode -ne 0 -or -not $passLine) { Fail "remote consumer run failed (exit $($run.ExitCode))" $run.Output }

    $restored = @(Get-ChildItem -Path $packagesCache -Directory | Where-Object { $_.Name -eq 'wowui' -or $_.Name -like 'wowui.*' } | Select-Object -ExpandProperty Name)
    Write-Host "    PASS - $($passLine.Trim()) | WowUI packages restored from feed: $($restored.Count)" -ForegroundColor Green
}
finally {
    if (-not $KeepTempDir -and (Test-Path $tempRoot)) {
        Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ''
Write-Host 'PUSH PASSED' -ForegroundColor Green
exit 0
