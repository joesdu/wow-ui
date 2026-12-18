#Requires -Version 5.1
<#
.SYNOPSIS
    Regression test for WowUI.VisualStudio VSIX automatic monotonic versioning.

.DESCRIPTION
    Verifies that:
      1. Default build stamps a 4-part System.Version strictly greater than source.extension.vsixmanifest
         and keeps extension.vsixmanifest, catalog.json, and manifest.json in sync without touching
         tracked source.extension.vsixmanifest.
      2. A consecutive incremental build (no --no-incremental) produces a strictly greater version
         so VSIXInstaller can always upgrade in-place without uninstalling the previous build.
      3. -p:VsixAutoRevision=false stamps the exact base version from source.extension.vsixmanifest.
      4. -p:VsixVersion=x.y.z.w overrides the VSIX version across all package manifests.
      5. Invalid non-numeric VsixVersion (e.g. SemVer prerelease 0.3.1-beta) fails the build.
#>
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression.FileSystem

$vsDir = $PSScriptRoot
$csprojPath = Join-Path $vsDir 'WowUI.VisualStudio.csproj'
$sourceManifestPath = Join-Path $vsDir 'source.extension.vsixmanifest'
$vsixPath = Join-Path $vsDir 'bin\Release\net472\WowUI.VisualStudio.vsix'

function Read-VsixVersions([string]$path) {
    if (-not (Test-Path $path)) {
        throw "VSIX not found at $path"
    }
    $zip = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        $readEntry = {
            param([string]$name)
            $entry = $zip.GetEntry($name)
            if ($null -eq $entry) { throw "Missing VSIX entry: $name" }
            $sr = New-Object System.IO.StreamReader($entry.Open())
            try { return $sr.ReadToEnd() } finally { $sr.Dispose() }
        }
        [xml]$mfDoc = & $readEntry 'extension.vsixmanifest'
        $ns = New-Object System.Xml.XmlNamespaceManager($mfDoc.NameTable)
        $ns.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')
        $mfVer = $mfDoc.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity/@Version', $ns).Value

        $catJson = (& $readEntry 'catalog.json') | ConvertFrom-Json
        $manJson = (& $readEntry 'manifest.json') | ConvertFrom-Json

        if ($manJson.version -ne $mfVer) {
            throw "manifest.json version '$($manJson.version)' != extension.vsixmanifest '$mfVer'"
        }
        foreach ($pkg in $catJson.packages) {
            if ($pkg.version -ne $mfVer) {
                throw "catalog.json package '$($pkg.id)' version '$($pkg.version)' != extension.vsixmanifest '$mfVer'"
            }
        }
        return [pscustomobject]@{
            Text    = $mfVer
            Version = [System.Version]::Parse($mfVer)
        }
    } finally {
        $zip.Dispose()
    }
}

$env:MSBUILDDISABLENODEREUSE = '1'

[xml]$srcDoc = Get-Content $sourceManifestPath -Raw
$srcNs = New-Object System.Xml.XmlNamespaceManager($srcDoc.NameTable)
$srcNs.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')
$baseText = $srcDoc.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity/@Version', $srcNs).Value
$baseVer = [System.Version]::Parse($baseText)
$srcBeforeBytes = [System.IO.File]::ReadAllBytes($sourceManifestPath)

& dotnet restore $csprojPath --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed ($LASTEXITCODE)." }

# 1. Default auto-revision build
& dotnet build $csprojPath -c Release -p:DeployExtension=false --no-restore -warnaserror -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Build 1 failed ($LASTEXITCODE)." }
$v1 = Read-VsixVersions $vsixPath
if ($v1.Version.Revision -le 0 -or $v1.Version -le $baseVer) {
    throw "Build 1 expected 4-part version > '$baseText', got '$($v1.Text)'."
}

# 2. Consecutive incremental build (>= 1.2s later) must advance version without --no-incremental
Start-Sleep -Milliseconds 1200
& dotnet build $csprojPath -c Release -p:DeployExtension=false --no-restore -warnaserror -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Build 2 (incremental) failed ($LASTEXITCODE)." }
$v2 = Read-VsixVersions $vsixPath
if ($v2.Version -le $v1.Version) {
    throw "Incremental Build 2 expected version > '$($v1.Text)', got '$($v2.Text)'."
}

# 3. Fixed release version (-p:VsixAutoRevision=false) must revert cleanly to base version
& dotnet build $csprojPath -c Release -p:DeployExtension=false -p:VsixAutoRevision=false --no-restore -warnaserror -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Build 3 (-p:VsixAutoRevision=false) failed ($LASTEXITCODE)." }
$v3 = Read-VsixVersions $vsixPath
if ($v3.Text -ne $baseText) {
    throw "Build 3 expected exact base version '$baseText', got '$($v3.Text)'."
}

# 4. Explicit override (-p:VsixVersion=0.3.9.42)
& dotnet build $csprojPath -c Release -p:DeployExtension=false -p:VsixVersion=0.3.9.42 --no-restore -warnaserror -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Build 4 (-p:VsixVersion=0.3.9.42) failed ($LASTEXITCODE)." }
$v4 = Read-VsixVersions $vsixPath
if ($v4.Text -ne '0.3.9.42') {
    throw "Build 4 expected explicit version '0.3.9.42', got '$($v4.Text)'."
}

# 5. Invalid SemVer prerelease VsixVersion must fail cleanly
$badOut = & dotnet build $csprojPath -c Release -p:DeployExtension=false -p:VsixVersion=0.3.1-beta --no-restore -nologo 2>&1
if ($LASTEXITCODE -eq 0) {
    throw 'Expected invalid VsixVersion=0.3.1-beta to fail build, but it succeeded.'
}

# 6. Restore default auto-revision build output and verify source.extension.vsixmanifest stayed untouched
Start-Sleep -Milliseconds 1200
& dotnet build $csprojPath -c Release -p:DeployExtension=false --no-restore -warnaserror -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Final restore build failed ($LASTEXITCODE)." }
$vFinal = Read-VsixVersions $vsixPath
if ($vFinal.Version -le $v2.Version) {
    throw "Final build expected version > '$($v2.Text)', got '$($vFinal.Text)'."
}

$srcAfterBytes = [System.IO.File]::ReadAllBytes($sourceManifestPath)
if ($srcBeforeBytes.Length -ne $srcAfterBytes.Length) {
    throw 'source.extension.vsixmanifest length changed during build.'
}
for ($i = 0; $i -lt $srcBeforeBytes.Length; $i++) {
    if ($srcBeforeBytes[$i] -ne $srcAfterBytes[$i]) {
        throw "source.extension.vsixmanifest modified at byte $i."
    }
}

Write-Host ("PASS: VSIX auto-versioning verified (base={0} < v1={1} < v2={2} < final={3}; NoAutoRevision={4}; override={5}; invalid rejected; source manifest untouched)" -f $baseText, $v1.Text, $v2.Text, $vFinal.Text, $v3.Text, $v4.Text) -ForegroundColor Green
exit 0
