#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes the Native AOT wowui-lsp.exe language server into tooling/vs-wowui/server/
    so WowUI.VisualStudio.csproj bundles it inside the Visual Studio VSIX package.

.DESCRIPTION
    ASCII-only Windows PowerShell 5.1 staging script for M8-02.
    Steps:
      1. Publishes src/WowUI.LanguageServer (-c Release -r win-x64 -warnaserror) into server/.
      2. Verifies server/wowui-lsp.exe exists and reports binary size.
      3. Runs a live stdio LSP v2 initialize/shutdown/exit smoke probe on the staged exe
         (unless -SkipSmoke is specified).

.PARAMETER RuntimeIdentifier
    Target RID for Native AOT publish. Default: win-x64.

.PARAMETER SkipSmoke
    Skip the live stdio LSP smoke probe after staging.

.EXAMPLE
    .\tooling\vs-wowui\stage-lsp.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$RuntimeIdentifier = 'win-x64',
    [switch]$SkipSmoke
)

$ErrorActionPreference = 'Continue'

$vsDir = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $vsDir)
$lspProject = Join-Path $repoRoot 'src\WowUI.LanguageServer\WowUI.LanguageServer.csproj'
$serverDir = Join-Path $vsDir 'server'
$stagedExe = Join-Path $serverDir 'wowui-lsp.exe'

if ($env:OS -ne 'Windows_NT') {
    Write-Error 'stage-lsp.ps1 requires Windows with MSVC C++ build tools for win-x64 Native AOT.'
    exit 1
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) {
    Write-Error "Visual Studio Installer's vswhere.exe not found at $vswhere."
    exit 1
}

$arch = $RuntimeIdentifier.Substring(4)
$suffix = if ($arch -eq 'arm64') { 'ARM64' } else { 'x86.x64' }
$vs = & $vswhere -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.$suffix -property installationPath
$publishArgs = @()
$oldPath, $oldLib, $oldInclude = $env:Path, $env:LIB, $env:INCLUDE
try {
    # Native AOT's default discovery requires both the generic component and vcvarsall.
    if (-not $vs -or -not (Test-Path "$vs\VC\Auxiliary\Build\vcvarsall.bat")) {
        $instances = & $vswhere -prerelease -products * -property installationPath
        $kits = Get-ItemPropertyValue 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' KitsRoot10 -ErrorAction Stop
        $tools = & "$vsDir\resolve-msvc.ps1" -Installations $instances -KitsRoot $kits -TargetArch $arch
        Write-Host "==> Using MSVC: $($tools.Bin)"
        $env:Path = "$($tools.Bin);$oldPath"
        $env:LIB = $tools.Lib
        $env:INCLUDE = $tools.Include
        $publishArgs += '-p:IlcUseEnvironmentalTools=true'
    }
    Write-Host "==> Staging Native AOT wowui-lsp ($RuntimeIdentifier) -> $serverDir" -ForegroundColor Cyan
    $env:MSBUILDDISABLENODEREUSE = '1'
    $publishOutput = & dotnet publish $lspProject -c Release -r $RuntimeIdentifier -o $serverDir -warnaserror -nologo @publishArgs 2>&1 | ForEach-Object { "$_" }
} catch {
    Write-Error $_
    exit 1
} finally {
    $env:Path, $env:LIB, $env:INCLUDE = $oldPath, $oldLib, $oldInclude
}
if ($LASTEXITCODE -ne 0) {
    $publishOutput | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
    Write-Error "dotnet publish failed with exit code $LASTEXITCODE."
    exit 1
}

if (-not (Test-Path $stagedExe)) {
    Write-Error "Expected staged binary not found at $stagedExe."
    exit 1
}

$sizeBytes = (Get-Item $stagedExe).Length
$sizeMb = $sizeBytes / 1MB
Write-Host ('    PASS - Staged {0} ({1:N2} MB, {2} bytes, 0 IL warnings)' -f $stagedExe, $sizeMb, $sizeBytes) -ForegroundColor Green

if (-not $SkipSmoke) {
    Write-Host '==> Live stdio LSP v2 smoke check on staged wowui-lsp.exe' -ForegroundColor Cyan
    $init = '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}'
    $shut = '{"jsonrpc":"2.0","id":2,"method":"shutdown","params":null}'
    $exitMsg = '{"jsonrpc":"2.0","method":"exit","params":null}'

    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $ms = New-Object System.IO.MemoryStream
    foreach ($msg in @($init, $shut, $exitMsg)) {
        $body = $utf8.GetBytes($msg)
        $hdr = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($body.Length)`r`n`r`n")
        $ms.Write($hdr, 0, $hdr.Length)
        $ms.Write($body, 0, $body.Length)
    }
    $payloadBytes = $ms.ToArray()
    $ms.Dispose()

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $stagedExe
    $psi.Arguments = '--stdio'
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    $proc.StandardInput.BaseStream.Write($payloadBytes, 0, $payloadBytes.Length)
    $proc.StandardInput.BaseStream.Flush()
    $proc.StandardInput.BaseStream.Close()

    $stdoutText = $proc.StandardOutput.ReadToEnd()
    $stderrText = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    $sw.Stop()

    if ($proc.ExitCode -ne 0 -or -not ($stdoutText -match '"textDocumentSync"\s*:\s*2')) {
        Write-Host "    STDERR: $stderrText" -ForegroundColor DarkGray
        Write-Host "    STDOUT: $stdoutText" -ForegroundColor DarkGray
        Write-Error "Staged wowui-lsp.exe smoke probe failed (exit=$($proc.ExitCode))."
        exit 1
    }

    Write-Host ('    PASS - Staged wowui-lsp.exe responded with textDocumentSync:2 (exit 0, {0:N1} ms)' -f $sw.Elapsed.TotalMilliseconds) -ForegroundColor Green
}

Write-Host 'STAGING COMPLETE' -ForegroundColor Green
exit 0
