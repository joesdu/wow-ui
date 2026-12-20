#Requires -Version 5.1
<#
.SYNOPSIS
    Builds and verifies the Visual Studio 2022/2026 VSIX extension (M8-02) bundling Native AOT wowui-lsp.exe.

.DESCRIPTION
    Pure-ASCII Windows PowerShell 5.1 build and verification pipeline for tooling/vs-wowui:
      1. Runs stage-lsp.ps1 to publish Native AOT wowui-lsp.exe (0 IL warnings) into server/ (unless -SkipStage).
      2. Builds WowUI.VisualStudio.csproj (-c Release -p:DeployExtension=false --no-incremental -warnaserror)
         producing WowUI.VisualStudio.vsix via Microsoft.VSSDK.BuildTools.
      3. Verifies OPC .vsix archive entries, manifest metadata, [Content_Types].xml (no leading dots),
         and byte-identity of bundled TextMate grammar & language-configuration files.
      4. Extracts the .vsix into an isolated temp directory, loads the compiled net472 WowUI.VisualStudio.dll
         in .NET Framework, checks MEF [Export]/[ContentType]/[FileExtension] metadata, instantiates
         WowUiLanguageClient, invokes ActivateAsync() live to launch the VSIX-bundled server\wowui-lsp.exe,
         and executes a live LSP v2 round-trip (initialize with referencesProvider, classic + C+D
         @component didOpen/didChange, completion, wowui/projectedDocument with isFallback and
         componentFullName, wowui/projectedDocumentChanged, shutdown, exit) over Connection streams.

.PARAMETER SkipStage
    Skip running stage-lsp.ps1 if server/wowui-lsp.exe is already staged.

.PARAMETER OutputDir
    Optional directory where a copy of WowUI.VisualStudio.vsix is placed (default: artifacts/vsix).

.PARAMETER VsixVersion
    Optional explicit 2-to-4-part VSIX manifest version override (for example 0.3.2).

.PARAMETER NoAutoRevision
    Disable automatic monotonic 4th-segment VSIX revision stamping and use the exact version from source.extension.vsixmanifest.

.EXAMPLE
    .\tooling\vs-wowui\build-vsix.ps1
#>
[CmdletBinding()]
param(
    [switch]$SkipStage,
    [string]$OutputDir = '',
    [string]$VsixVersion = '',
    [switch]$NoAutoRevision
)

$ErrorActionPreference = 'Stop'

$vsDir = $PSScriptRoot
$repoRoot = Split-Path -Parent (Split-Path -Parent $vsDir)
$stageScript = Join-Path $vsDir 'stage-lsp.ps1'
$stagePreviewScript = Join-Path $vsDir 'stage-preview.ps1'
$csprojPath = Join-Path $vsDir 'WowUI.VisualStudio.csproj'
$sourceManifestPath = Join-Path $vsDir 'source.extension.vsixmanifest'
$vsixPath = Join-Path $vsDir 'bin\Release\net472\WowUI.VisualStudio.vsix'
$grammarsDir = Join-Path $repoRoot 'tooling\grammars'

[xml]$sourceManifestDoc = Get-Content $sourceManifestPath -Raw
$sourceNsMgr = New-Object System.Xml.XmlNamespaceManager($sourceManifestDoc.NameTable)
$sourceNsMgr.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')
$baseManifestVersionText = $sourceManifestDoc.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity/@Version', $sourceNsMgr).Value
$baseManifestVersion = [System.Version]::Parse($baseManifestVersionText)
$sourceManifestBeforeBytes = [System.IO.File]::ReadAllBytes($sourceManifestPath)

if ($env:OS -ne 'Windows_NT') {
    Write-Error 'build-vsix.ps1 requires Windows (.NET Framework 4.7.2 + MSVC Native AOT).'
    exit 1
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'artifacts\vsix'
}

# Step 1: Stage Native AOT wowui-lsp.exe and win-x64 WowUI.PreviewHost
if (-not $SkipStage) {
    Write-Host '==> [1/4] Staging Native AOT wowui-lsp.exe and win-x64 WowUI.PreviewHost' -ForegroundColor Cyan
    & $stageScript
    if ($LASTEXITCODE -ne 0) {
        Write-Error "stage-lsp.ps1 failed with exit code $LASTEXITCODE."
        exit 1
    }
    & $stagePreviewScript
    if ($LASTEXITCODE -ne 0) {
        Write-Error "stage-preview.ps1 failed with exit code $LASTEXITCODE."
        exit 1
    }
} elseif (-not (Test-Path (Join-Path $vsDir 'server\wowui-lsp.exe')) -or -not (Test-Path (Join-Path $vsDir 'preview\wowui-preview-host.exe'))) {
    Write-Error 'server\wowui-lsp.exe or preview\wowui-preview-host.exe not found; run without -SkipStage first.'
    exit 1
}

# Step 2: Restore & Build VSIX (-warnaserror)
Write-Host '==> [2/4] Building WowUI.VisualStudio.vsix (Release, -warnaserror)' -ForegroundColor Cyan
$env:MSBUILDDISABLENODEREUSE = '1'
& dotnet restore $csprojPath --nologo
if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet restore failed with exit code $LASTEXITCODE."
    exit 1
}
$buildArgs = @(
    'build', $csprojPath,
    '-c', 'Release',
    '-p:DeployExtension=false',
    '--no-incremental',
    '--no-restore',
    '-warnaserror',
    '-nologo'
)
if (-not [string]::IsNullOrWhiteSpace($VsixVersion)) {
    $buildArgs += "-p:VsixVersion=$VsixVersion"
}
if ($NoAutoRevision) {
    $buildArgs += '-p:VsixAutoRevision=false'
}
& dotnet @buildArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet build failed with exit code $LASTEXITCODE."
    exit 1
}
if (-not (Test-Path $vsixPath)) {
    Write-Error "Expected VSIX container was not produced at $vsixPath."
    exit 1
}

$vsixSize = (Get-Item $vsixPath).Length
Write-Host ('    PASS - Built {0} ({1:N2} MB, {2} bytes)' -f $vsixPath, ($vsixSize / 1MB), $vsixSize) -ForegroundColor Green

# Step 3: Verify VSIX OPC entries, manifest, [Content_Types].xml, and grammar byte-identity
Write-Host '==> [3/4] Verifying VSIX OPC archive, manifest, and bundled assets' -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
$requiredEntries = @(
    '[Content_Types].xml',
    'catalog.json',
    'manifest.json',
    'extension.vsixmanifest',
    'WowUI.VisualStudio.dll',
    'WowUI.VisualStudio.pkgdef',
    'Grammars/wowui.tmLanguage.json',
    'Grammars/wowui.language-configuration.json',
    'server/wowui-lsp.exe',
    'preview/wowui-preview-host.exe'
)

$zip = [System.IO.Compression.ZipFile]::OpenRead($vsixPath)
try {
    $entryMap = @{}
    foreach ($entry in $zip.Entries) {
        $norm = $entry.FullName.Replace('\', '/')
        $entryMap[$norm] = $entry
    }

    foreach ($req in $requiredEntries) {
        if (-not $entryMap.ContainsKey($req)) {
            throw "Missing required VSIX entry: $req"
        }
        if ($entryMap[$req].Length -le 0) {
            throw "VSIX entry is empty: $req"
        }
    }

    # Check OPC [Content_Types].xml has no leading dot in Extension attributes
    $ctStream = $entryMap['[Content_Types].xml'].Open()
    $ctReader = New-Object System.IO.StreamReader($ctStream)
    $ctXml = $ctReader.ReadToEnd()
    $ctReader.Dispose()
    if ($ctXml -match 'Extension="\.') {
        throw "Invalid OPC [Content_Types].xml contains leading period in Extension attribute: $ctXml"
    }

    # Check extension.vsixmanifest targets VS 2022/2026 [17.0,19.0), lists MEF + pkgdef assets,
    # and matches catalog.json / manifest.json versions cleanly.
    $mfStream = $entryMap['extension.vsixmanifest'].Open()
    $mfReader = New-Object System.IO.StreamReader($mfStream)
    $mfXml = $mfReader.ReadToEnd()
    $mfReader.Dispose()
    if ($mfXml -notmatch 'Version="\[17\.0,19\.0\)"' -or $mfXml -notmatch 'Path="WowUI\.VisualStudio\.dll"' -or $mfXml -notmatch 'Path="WowUI\.VisualStudio\.pkgdef"') {
        throw "extension.vsixmanifest missing expected installation target or assets."
    }

    [xml]$builtManifestDoc = $mfXml
    $builtNsMgr = New-Object System.Xml.XmlNamespaceManager($builtManifestDoc.NameTable)
    $builtNsMgr.AddNamespace('v', 'http://schemas.microsoft.com/developer/vsx-schema/2011')
    $builtVersionText = $builtManifestDoc.SelectSingleNode('/v:PackageManifest/v:Metadata/v:Identity/@Version', $builtNsMgr).Value
    $builtVersion = [System.Version]::Parse($builtVersionText)

    $catStream = $entryMap['catalog.json'].Open()
    $catReader = New-Object System.IO.StreamReader($catStream)
    $catJson = $catReader.ReadToEnd() | ConvertFrom-Json
    $catReader.Dispose()

    $manStream = $entryMap['manifest.json'].Open()
    $manReader = New-Object System.IO.StreamReader($manStream)
    $manJson = $manReader.ReadToEnd() | ConvertFrom-Json
    $manReader.Dispose()

    if ($manJson.version -ne $builtVersionText) {
        throw "manifest.json version '$($manJson.version)' does not match extension.vsixmanifest version '$builtVersionText'."
    }
    foreach ($pkg in $catJson.packages) {
        if ($pkg.version -ne $builtVersionText) {
            throw "catalog.json package '$($pkg.id)' version '$($pkg.version)' does not match extension.vsixmanifest version '$builtVersionText'."
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($VsixVersion)) {
        if ($builtVersionText -ne $VsixVersion) {
            throw "Expected explicit VSIX version '$VsixVersion', got '$builtVersionText'."
        }
    } elseif ($NoAutoRevision) {
        if ($builtVersionText -ne $baseManifestVersionText) {
            throw "Expected base VSIX version '$baseManifestVersionText' with -NoAutoRevision, got '$builtVersionText'."
        }
    } else {
        if ($builtVersion.Revision -le 0 -or $builtVersion -le $baseManifestVersion) {
            throw "Expected auto-incremented 4-part VSIX version strictly greater than '$baseManifestVersionText', got '$builtVersionText'."
        }
    }

    $sourceManifestAfterBytes = [System.IO.File]::ReadAllBytes($sourceManifestPath)
    if ($sourceManifestBeforeBytes.Length -ne $sourceManifestAfterBytes.Length) {
        throw 'Build unexpectedly modified tracked source.extension.vsixmanifest.'
    }
    for ($i = 0; $i -lt $sourceManifestBeforeBytes.Length; $i++) {
        if ($sourceManifestBeforeBytes[$i] -ne $sourceManifestAfterBytes[$i]) {
            throw "Build unexpectedly modified tracked source.extension.vsixmanifest at byte $i."
        }
    }

    # Verify bundled TextMate grammar & language config are byte-identical to tooling/grammars
    foreach ($gFile in @('wowui.tmLanguage.json', 'wowui.language-configuration.json')) {
        $srcBytes = [System.IO.File]::ReadAllBytes((Join-Path $grammarsDir $gFile))
        $zStream = $entryMap["Grammars/$gFile"].Open()
        $ms = New-Object System.IO.MemoryStream
        $zStream.CopyTo($ms)
        $zStream.Dispose()
        $pkgBytes = $ms.ToArray()
        $ms.Dispose()
        if ($srcBytes.Length -ne $pkgBytes.Length) {
            throw "Bundled Grammars/$gFile length mismatch ($($pkgBytes.Length) vs $($srcBytes.Length))."
        }
        for ($i = 0; $i -lt $srcBytes.Length; $i++) {
            if ($srcBytes[$i] -ne $pkgBytes[$i]) {
                throw "Bundled Grammars/$gFile byte mismatch at offset $i."
            }
        }
    }

    Write-Host ('    PASS - Verified {0} VSIX entries (v{1}, manifest/catalog/manifest.json synced, OPC Content_Types, byte-identical grammars, {2:N2} MB AOT wowui-lsp.exe)' -f $zip.Entries.Count, $builtVersionText, ($entryMap['server/wowui-lsp.exe'].Length / 1MB)) -ForegroundColor Green
} finally {
    $zip.Dispose()
}

# Step 4: Live .NET Framework runtime test of extracted WowUI.VisualStudio.dll -> WowUiLanguageClient.ActivateAsync()
Write-Host '==> [4/4] Live .NET Framework E2E test: extracted WowUI.VisualStudio.dll -> ActivateAsync() -> LSP v2' -ForegroundColor Cyan
$extractDir = Join-Path ([System.IO.Path]::GetTempPath()) ("wowui-vsix-verify-" + [System.Guid]::NewGuid().ToString('N'))
[System.IO.Directory]::CreateDirectory($extractDir) | Out-Null

$resolver = $null
try {
    [System.IO.Compression.ZipFile]::ExtractToDirectory($vsixPath, $extractDir)

    # Resolve Visual Studio host contract assemblies dynamically from obj/project.assets.json
    $nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
    $assetsPath = Join-Path $vsDir 'obj\project.assets.json'
    $contractDirSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::OrdinalIgnoreCase)
    $contractDirSet.Add($extractDir) | Out-Null
    if (Test-Path $assetsPath) {
        $assetsJson = Get-Content $assetsPath -Raw | ConvertFrom-Json
        $libMap = @{}
        foreach ($lp in $assetsJson.libraries.PSObject.Properties) {
            $libMap[$lp.Name.ToLowerInvariant()] = $lp.Value.path
        }
        $firstTarget = $assetsJson.targets.PSObject.Properties | Select-Object -First 1
        if ($null -ne $firstTarget -and $null -ne $firstTarget.Value) {
            foreach ($prop in $firstTarget.Value.PSObject.Properties) {
                $relPkg = $libMap[$prop.Name.ToLowerInvariant()]
                if ([string]::IsNullOrWhiteSpace($relPkg)) { continue }
                $pkgRoot = Join-Path $nugetRoot ($relPkg.Replace('/', '\'))
                foreach ($sectionName in @('compile', 'runtime')) {
                    $sec = $prop.Value.$sectionName
                    if ($null -eq $sec) { continue }
                    foreach ($relProp in $sec.PSObject.Properties) {
                        $relPath = $relProp.Name
                        if ($relPath.EndsWith('.dll', [System.StringComparison]::OrdinalIgnoreCase)) {
                            $fullDir = Split-Path -Parent (Join-Path $pkgRoot ($relPath.Replace('/', '\')))
                            if (Test-Path $fullDir) {
                                $contractDirSet.Add($fullDir) | Out-Null
                            }
                        }
                    }
                }
            }
        }
    }
    $contractDirs = [string[]]@($contractDirSet)

    if (-not ('WowUiVsixContractResolver' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;

public static class WowUiVsixContractResolver
{
    private static string[] _dirs = Array.Empty<string>();
    [ThreadStatic]
    private static bool _resolving;
    private static bool _installed;

    public static void Configure(string[] dirs)
    {
        _dirs = dirs ?? Array.Empty<string>();
        if (!_installed)
        {
            AppDomain.CurrentDomain.AssemblyResolve += OnResolve;
            _installed = true;
        }
    }

    public static void Clear()
    {
        _dirs = Array.Empty<string>();
    }

    private static Assembly OnResolve(object sender, ResolveEventArgs args)
    {
        if (_resolving || string.IsNullOrEmpty(args.Name)) return null;
        _resolving = true;
        try
        {
            var shortName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrEmpty(shortName) || shortName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var fileName = shortName + ".dll";
            foreach (var dir in _dirs)
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return Assembly.LoadFrom(candidate);
                }
            }
            return null;
        }
        finally
        {
            _resolving = false;
        }
    }
}
'@
    }

    [WowUiVsixContractResolver]::Configure($contractDirs)

    Add-Type -AssemblyName System.ComponentModel.Composition
    $extDll = Join-Path $extractDir 'WowUI.VisualStudio.dll'
    $extAsm = [System.Reflection.Assembly]::LoadFrom($extDll)

    # Verify MEF Export & ContentType metadata for LSP client and all 4 Live Preview dock margin providers
    $clientType = $extAsm.GetType('WowUI.VisualStudio.WowUiLanguageClient', $true)
    $ctDefType = $extAsm.GetType('WowUI.VisualStudio.WowUiContentTypeDefinitions', $true)
    $marginProviderExpectations = @(
        @{ TypeName = 'WowUI.VisualStudio.WowUiPreviewMarginProvider'; Container = 'Right' },
        @{ TypeName = 'WowUI.VisualStudio.WowUiPreviewBottomMarginProvider'; Container = 'Bottom' },
        @{ TypeName = 'WowUI.VisualStudio.WowUiPreviewLeftMarginProvider'; Container = 'Left' },
        @{ TypeName = 'WowUI.VisualStudio.WowUiPreviewTopMarginProvider'; Container = 'Top' }
    )

    $exportAttr = $clientType.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'ExportAttribute' } | Select-Object -First 1
    $ctAttr = $clientType.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'ContentTypeAttribute' } | Select-Object -First 1
    if (-not $exportAttr -or -not $ctAttr) {
        throw 'WowUiLanguageClient is missing required MEF [Export] or [ContentType] attributes.'
    }
    foreach ($spec in $marginProviderExpectations) {
        $mpType = $extAsm.GetType($spec.TypeName, $true)
        $mpExport = $mpType.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'ExportAttribute' } | Select-Object -First 1
        $mpCt = $mpType.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'ContentTypeAttribute' } | Select-Object -First 1
        $mpContainer = $mpType.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'MarginContainerAttribute' } | Select-Object -First 1
        if (-not $mpExport -or -not $mpCt -or -not $mpContainer -or $mpContainer.MarginContainer -ne $spec.Container) {
            throw "$($spec.TypeName) missing expected MEF attributes or MarginContainer '$($spec.Container)'."
        }
    }
    $extProp = $ctDefType.GetProperty('WowUiFileExtension', [System.Reflection.BindingFlags]::Static -bor [System.Reflection.BindingFlags]::NonPublic)
    $feAttr = $extProp.GetCustomAttributes($false) | Where-Object { $_.GetType().Name -eq 'FileExtensionAttribute' } | Select-Object -First 1
    if (-not $feAttr) {
        throw 'WowUiContentTypeDefinitions.WowUiFileExtension is missing [FileExtension(".wowui")] attribute.'
    }

    # Verify ResolveBundledServerPath points inside the extracted VSIX directory
    $resolvedServer = $clientType.GetMethod('ResolveBundledServerPath').Invoke($null, $null)
    $expectedServer = Join-Path $extractDir 'server\wowui-lsp.exe'
    if (-not [string]::Equals($resolvedServer, $expectedServer, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "ResolveBundledServerPath mismatch: got '$resolvedServer', expected '$expectedServer'."
    }
    if (-not (Test-Path $resolvedServer)) {
        throw "Extracted VSIX server binary missing at $resolvedServer."
    }

    # Instantiate WowUiLanguageClient and verify FilesToWatch + design-time bridge metadata
    $client = [System.Activator]::CreateInstance($clientType)
    try {
        $watched = @($client.FilesToWatch)
        foreach ($requiredGlob in @('**/*.wowui', '**/*.cs', '**/*.css', '**/*.less', '**/*.svg')) {
            if ($watched -notcontains $requiredGlob) {
                throw "WowUiLanguageClient.FilesToWatch missing required glob '$requiredGlob'. Actual: $($watched -join ', ')"
            }
        }
        $projMethodConst = $clientType.GetField('ProjectedDocumentMethod').GetValue($null)
        $projChangedConst = $clientType.GetField('ProjectedDocumentChangedNotification').GetValue($null)
        $mapPosConst = $clientType.GetField('MapPositionMethod').GetValue($null)
        if ($projMethodConst -ne 'wowui/projectedDocument' -or $projChangedConst -ne 'wowui/projectedDocumentChanged' -or $mapPosConst -ne 'wowui/mapPosition') {
            throw "Unexpected design-time bridge constants on WowUiLanguageClient: '$projMethodConst', '$projChangedConst', '$mapPosConst'."
        }
        if ($null -eq $clientType.GetEvent('ProjectedDocumentChanged')) {
            throw 'WowUiLanguageClient is missing public ProjectedDocumentChanged event.'
        }

        $connTask = $client.ActivateAsync([System.Threading.CancellationToken]::None)
        $conn = $connTask.GetAwaiter().GetResult()
        if ($null -eq $conn) {
            throw 'WowUiLanguageClient.ActivateAsync returned null Connection.'
        }

        $utf8 = New-Object System.Text.UTF8Encoding($false)
        $pendingNotifications = New-Object System.Collections.Generic.List[string]

        function Send-LspMessage([System.IO.Stream]$outStream, [string]$json) {
            $body = $utf8.GetBytes($json)
            $hdr = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($body.Length)`r`n`r`n")
            $outStream.Write($hdr, 0, $hdr.Length)
            $outStream.Write($body, 0, $body.Length)
            $outStream.Flush()
        }

        function Read-LspMessage([System.IO.Stream]$inStream) {
            $headerBytes = New-Object System.Collections.Generic.List[byte]
            while ($true) {
                $b = $inStream.ReadByte()
                if ($b -lt 0) { throw 'Unexpected EOF reading LSP header from wowui-lsp.exe.' }
                $headerBytes.Add([byte]$b)
                $cnt = $headerBytes.Count
                if ($cnt -ge 4 -and $headerBytes[$cnt-4] -eq 13 -and $headerBytes[$cnt-3] -eq 10 -and $headerBytes[$cnt-2] -eq 13 -and $headerBytes[$cnt-1] -eq 10) {
                    break
                }
            }
            $headerText = [System.Text.Encoding]::ASCII.GetString($headerBytes.ToArray())
            if ($headerText -notmatch 'Content-Length:\s*(\d+)') {
                throw "Missing Content-Length in LSP header: $headerText"
            }
            $len = [int]$matches[1]
            $buf = New-Object byte[] $len
            $read = 0
            while ($read -lt $len) {
                $n = $inStream.Read($buf, $read, $len - $read)
                if ($n -le 0) { throw 'Unexpected EOF reading LSP body from wowui-lsp.exe.' }
                $read += $n
            }
            return $utf8.GetString($buf)
        }

        function Wait-LspResponse([System.IO.Stream]$inStream, [int]$expectedId) {
            $idPattern = '"id"\s*:\s*' + $expectedId + '(?!\d)'
            for ($attempt = 0; $attempt -lt 32; $attempt++) {
                $msg = Read-LspMessage $inStream
                if ($msg -match $idPattern) {
                    return $msg
                }
                $pendingNotifications.Add($msg)
            }
            throw "Did not receive LSP response for id $expectedId within 32 messages."
        }

        function Wait-LspNotification([System.IO.Stream]$inStream, [string]$methodName, [string]$containsPattern = '') {
            $methodPattern = '"method"\s*:\s*"' + [regex]::Escape($methodName) + '"'
            for ($i = 0; $i -lt $pendingNotifications.Count; $i++) {
                $candidate = $pendingNotifications[$i]
                if ($candidate -match $methodPattern -and ([string]::IsNullOrEmpty($containsPattern) -or $candidate -match $containsPattern)) {
                    $pendingNotifications.RemoveAt($i)
                    return $candidate
                }
            }
            for ($attempt = 0; $attempt -lt 32; $attempt++) {
                $msg = Read-LspMessage $inStream
                if ($msg -match $methodPattern -and ([string]::IsNullOrEmpty($containsPattern) -or $msg -match $containsPattern)) {
                    return $msg
                }
                $pendingNotifications.Add($msg)
            }
            throw "Did not receive LSP notification '$methodName' matching '$containsPattern' within 32 messages."
        }

        # 1. initialize -> check textDocumentSync:2, definitionProvider, referencesProvider, codeActionProvider, signatureHelpProvider, formatting/highlight/folding/rename
        Send-LspMessage $conn.Writer '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":1,"rootUri":null,"capabilities":{}}}'
        $initResp = Wait-LspResponse $conn.Reader 1
        if ($initResp -notmatch '"textDocumentSync"\s*:\s*2' -or
            $initResp -notmatch '"definitionProvider"\s*:\s*true' -or
            $initResp -notmatch '"referencesProvider"\s*:\s*true' -or
            $initResp -notmatch '"codeActionProvider"\s*:\s*true' -or
            $initResp -notmatch '"signatureHelpProvider"' -or
            $initResp -notmatch '"documentFormattingProvider"\s*:\s*true' -or
            $initResp -notmatch '"documentRangeFormattingProvider"\s*:\s*true' -or
            $initResp -notmatch '"documentOnTypeFormattingProvider"' -or
            $initResp -notmatch '"documentHighlightProvider"\s*:\s*true' -or
            $initResp -notmatch '"foldingRangeProvider"\s*:\s*true' -or
            $initResp -notmatch '"renameProvider"') {
            throw "Unexpected initialize response (missing expected M20/M21 capabilities): $initResp"
        }
        Send-LspMessage $conn.Writer '{"jsonrpc":"2.0","method":"initialized","params":{}}'

        # 2. didOpen a classic .wowui file with token expression and unknown CSS property (WOW011)
        $docUri = 'file:///C:/temp/VsixSmoke.wowui'
        $docText = "<script>`npublic int Count = 1;`n</script>`n<template>`n  <div class=`"card`">{Count}</div>`n</template>`n<style token=`"AliasToken`">`n.card { color: {token.ColorPrimary}; bogus-prop: 1px; }`n</style>`n"
        $escapedText = $docText.Replace('\', '\\').Replace('"', '\"').Replace("`n", '\n')
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"method`":`"textDocument/didOpen`",`"params`":{`"textDocument`":{`"uri`":`"$docUri`",`"languageId`":`"wowui`",`"version`":1,`"text`":`"$escapedText`"}}}")

        # Expect publishDiagnostics with WOW011
        $diagMsg = Wait-LspNotification $conn.Reader 'textDocument/publishDiagnostics' 'VsixSmoke\.wowui'
        if ($diagMsg -notmatch 'WOW011') {
            throw "Expected WOW011 diagnostic after didOpen, got: $diagMsg"
        }

        # 3. Request completion inside {token.ColorPrimary} (line 7, char 22 -> after "{token.")
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"id`":2,`"method`":`"textDocument/completion`",`"params`":{`"textDocument`":{`"uri`":`"$docUri`"},`"position`":{`"line`":7,`"character`":22}}}")
        $compResp = Wait-LspResponse $conn.Reader 2
        if ($compResp -notmatch '"ColorPrimary"') {
            throw "Expected ColorPrimary token completion, got: $compResp"
        }

        # 4. Request virtual C# projection (wowui/projectedDocument) for classic component
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"id`":3,`"method`":`"wowui/projectedDocument`",`"params`":{`"textDocument`":{`"uri`":`"$docUri`"}}}")
        $projResp = Wait-LspResponse $conn.Reader 3
        if ($projResp -notmatch 'VsixSmoke\.wowui\.g\.cs' -or $projResp -notmatch '"mappings"') {
            throw "Expected VsixSmoke.wowui.g.cs virtual C# projection with mappings, got: $projResp"
        }

        # 5. Exercise C+D @component didOpen, projectedDocument (isFallback:false, componentFullName),
        #    wowui/projectedDocumentChanged notification + client bridge event, and fault-tolerant fallback
        $cdDocUri = 'file:///C:/temp/VsixCdCard.wowui'
        $cdDocText = "@namespace Vsix.Smoke;`n`n@component VsixCdCard(string Title) {`n    return (`n        <div class=`"card`">`n            <text>{Title}</text>`n        </div>`n    );`n}`n"
        $cdEscaped = $cdDocText.Replace('\', '\\').Replace('"', '\"').Replace("`n", '\n')
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"method`":`"textDocument/didOpen`",`"params`":{`"textDocument`":{`"uri`":`"$cdDocUri`",`"languageId`":`"wowui`",`"version`":1,`"text`":`"$cdEscaped`"}}}")

        $cdDiag = Wait-LspNotification $conn.Reader 'textDocument/publishDiagnostics' 'VsixCdCard\.wowui'
        if ($cdDiag -match '"severity"\s*:\s*1') {
            throw "Expected 0 error diagnostics for valid C+D @component, got: $cdDiag"
        }

        $cdProjPush = Wait-LspNotification $conn.Reader 'wowui/projectedDocumentChanged' 'VsixCdCard\.wowui'
        $script:receivedProjPayload = $null
        $projHandler = [System.EventHandler[string]]{
            param($sender, $payload)
            $script:receivedProjPayload = $payload
        }
        $client.add_ProjectedDocumentChanged($projHandler)
        $client.OnProjectedDocumentChanged($cdProjPush)
        $client.remove_ProjectedDocumentChanged($projHandler)
        if ($script:receivedProjPayload -ne $cdProjPush) {
            throw 'WowUiLanguageClient.ProjectedDocumentChanged event did not deliver expected payload.'
        }

        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"id`":4,`"method`":`"wowui/projectedDocument`",`"params`":{`"textDocument`":{`"uri`":`"$cdDocUri`"}}}")
        $cdProjResp = Wait-LspResponse $conn.Reader 4
        if ($cdProjResp -notmatch '"componentFullName"\s*:\s*"Vsix\.Smoke\.VsixCdCard"' -or $cdProjResp -notmatch '"isFallback"\s*:\s*false') {
            throw "Expected C+D projection with componentFullName=Vsix.Smoke.VsixCdCard and isFallback=false, got: $cdProjResp"
        }

        # Break C+D body while keeping @component header intact -> isFallback:true preserves VsixCdCard & Title
        $cdBrokenText = "@namespace Vsix.Smoke;`n`n@component VsixCdCard(string Title) {`n    return (`n        <div class=`"card`" attr={>`n            <text>{Title}</text>`n        </div>`n    );`n}`n"
        $cdBrokenEscaped = $cdBrokenText.Replace('\', '\\').Replace('"', '\"').Replace("`n", '\n')
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"method`":`"textDocument/didChange`",`"params`":{`"textDocument`":{`"uri`":`"$cdDocUri`",`"version`":2},`"contentChanges`":[{`"text`":`"$cdBrokenEscaped`"}]}}")
        $null = Wait-LspNotification $conn.Reader 'textDocument/publishDiagnostics' 'VsixCdCard\.wowui'

        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"id`":5,`"method`":`"wowui/projectedDocument`",`"params`":{`"textDocument`":{`"uri`":`"$cdDocUri`"}}}")
        $cdFallbackResp = Wait-LspResponse $conn.Reader 5
        if ($cdFallbackResp -notmatch '"isFallback"\s*:\s*true' -or $cdFallbackResp -notmatch '"componentFullName"\s*:\s*"Vsix\.Smoke\.VsixCdCard"' -or $cdFallbackResp -notmatch 'Title') {
            throw "Expected fault-tolerant C+D fallback projection preserving VsixCdCard and Title, got: $cdFallbackResp"
        }

        # 5b. Live textDocument/onTypeFormatting (';') round-trip on classic <script> statement
        $fmtDocUri = 'file:///C:/temp/VsixFmt.wowui'
        $fmtDocText = "@component VsixFmt {`npublic int Value=1+2;`nreturn (<div>{Value}</div>);`n}`n"
        $fmtEscaped = $fmtDocText.Replace('\', '\\').Replace('"', '\"').Replace("`n", '\n')
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"method`":`"textDocument/didOpen`",`"params`":{`"textDocument`":{`"uri`":`"$fmtDocUri`",`"languageId`":`"wowui`",`"version`":1,`"text`":`"$fmtEscaped`"}}}")
        $null = Wait-LspNotification $conn.Reader 'textDocument/publishDiagnostics' 'VsixFmt\.wowui'
        Send-LspMessage $conn.Writer ("{`"jsonrpc`":`"2.0`",`"id`":6,`"method`":`"textDocument/onTypeFormatting`",`"params`":{`"textDocument`":{`"uri`":`"$fmtDocUri`"},`"position`":{`"line`":1,`"character`":21},`"ch`":`";`",`"options`":{`"tabSize`":4,`"insertSpaces`":true}}}")
        $fmtResp = Wait-LspResponse $conn.Reader 6
        $fmtObj = $fmtResp | ConvertFrom-Json
        if ($null -eq $fmtObj.result -or $fmtObj.result.Count -lt 1 -or $fmtObj.result[0].newText -ne '    public int Value = 1 + 2;') {
            throw "Expected onTypeFormatting (';') to format statement to '    public int Value = 1 + 2;', got: $fmtResp"
        }

        # 6. Clean shutdown + exit
        Send-LspMessage $conn.Writer '{"jsonrpc":"2.0","id":7,"method":"shutdown","params":null}'
        $shutResp = Wait-LspResponse $conn.Reader 7
        if ($shutResp -notmatch '"id"\s*:\s*7(?!\d)') {
            throw "Unexpected shutdown response: $shutResp"
        }
        Send-LspMessage $conn.Writer '{"jsonrpc":"2.0","method":"exit","params":null}'
        $null = $client.StopServerAsync().GetAwaiter().GetResult()
    } finally {
        $client.Dispose()
    }

    Write-Host '    PASS - Live WowUiLanguageClient.ActivateAsync() verified (MEF exports, FilesToWatch globs, referencesProvider, classic + C+D @component projections & fallback, clean exit)' -ForegroundColor Green

    # 7. Live .NET Framework end-to-end verification of WowUiPreviewHostClient using the VSIX-bundled preview\wowui-preview-host.exe
    $bundledPreviewExe = Join-Path $extractDir 'preview\wowui-preview-host.exe'
    if (-not (Test-Path $bundledPreviewExe)) {
        throw "Extracted VSIX did not contain bundled preview\wowui-preview-host.exe at $bundledPreviewExe."
    }

    $previewClientType = $extAsm.GetType('WowUI.VisualStudio.WowUiPreviewHostClient', $true)
    $previewOptionsType = $extAsm.GetType('WowUI.VisualStudio.WowUiPreviewOptions', $true)
    $previewClient = [Activator]::CreateInstance($previewClientType)
    $showcasePath = Join-Path $repoRoot 'samples\WowUI.Demo.Shared\ShowcaseApp.wowui'
    $showcaseSource = [System.IO.File]::ReadAllText($showcasePath)

    try {
        # Pass null explicitHostPath so WowUiPreviewHostClient auto-discovers the VSIX-bundled preview\wowui-preview-host.exe!
        $initPreview = $previewClient.StartAsync($showcasePath, $null, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $initPreview -or $initPreview.Name -ne 'wowui-preview-host' -or -not $initPreview.SupportsLiveMode -or -not $initPreview.SupportsStaticFallback) {
            throw "Unexpected preview/initialize result from WowUiPreviewHostClient."
        }

        $opts = [Activator]::CreateInstance($previewOptionsType)
        $opts.Theme = 'light'
        $opts.Width = 900
        $opts.Height = 560
        $opts.Scale = 1.0
        $opts.Mode = 'auto'

        $frameLight = $previewClient.OpenAsync('vs-smoke', $showcasePath, $showcaseSource, $repoRoot, $opts, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $frameLight -or $frameLight.Mode -ne 'live' -or $frameLight.NodeCount -lt 10 -or [string]::IsNullOrEmpty($frameLight.PngBase64)) {
            throw "Expected live PreviewFrame from ShowcaseApp.wowui, got mode=$($frameLight.Mode), nodes=$($frameLight.NodeCount)."
        }
        $pngBytes = [Convert]::FromBase64String($frameLight.PngBase64)
        if ($pngBytes.Length -lt 100 -or $pngBytes[0] -ne 0x89 -or $pngBytes[1] -ne 0x50 -or $pngBytes[2] -ne 0x4E -or $pngBytes[3] -ne 0x47) {
            throw "Preview frame did not contain valid PNG header bytes."
        }

        $inspectRes = $previewClient.InspectAtAsync('vs-smoke', 80.0, 140.0, $true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $inspectRes -or -not $inspectRes.Hit -or $null -eq $inspectRes.Source -or $inspectRes.Source.Line -lt 25) {
            throw "Expected InspectAtAsync hit on ShowcaseApp.wowui primary button."
        }

        $opts.Theme = 'dark'
        $opts.PrimaryColor = '#722ED1'
        $frameDark = $previewClient.SetOptionsAsync('vs-smoke', $opts, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $frameDark -or $frameDark.Theme -ne 'dark' -or $frameDark.PngBase64 -eq $frameLight.PngBase64) {
            throw "Expected dark theme switch to produce a distinct rendered PNG frame."
        }

        $patchedSource = $showcaseSource.Replace('border-radius: {token.BorderRadiusLG};', 'border-radius: 20px;')
        $frameHot = $previewClient.UpdateDocumentAsync('vs-smoke', $showcasePath, $patchedSource, $false, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $frameHot -or $frameHot.Mode -ne 'hot-patched') {
            throw "Expected sub-50ms hot-patched mode on style-only edit, got mode=$($frameHot.Mode)."
        }

        # Verify component design scenario: AntButton (custom ButtonToken + auto-discovered Primary variant + hot-patch)
        $antBtnPath = Join-Path $repoRoot 'src\WowUI.AntDesign\Components\Basic\AntButton.wowui'
        $antBtnSource = [System.IO.File]::ReadAllText($antBtnPath)
        $btnOpts = [Activator]::CreateInstance($previewOptionsType)
        $btnOpts.Theme = 'light'
        $btnOpts.Width = 640
        $btnOpts.Height = 360
        $btnOpts.Scale = 1.0
        $btnOpts.Mode = 'auto'
        $btnFrame = $previewClient.OpenAsync('vs-smoke-btn', $antBtnPath, $antBtnSource, $repoRoot, $btnOpts, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $btnFrame -or $btnFrame.Mode -ne 'live' -or $null -eq $btnFrame.Scenarios -or ($btnFrame.Scenarios | Where-Object { $_.Id -eq 'auto:Type=Primary' }).Count -lt 1) {
            throw "Expected live AntButton preview with auto-discovered Primary scenario, got mode=$($btnFrame.Mode)."
        }
        $btnOpts.ScenarioId = 'auto:Type=Primary'
        $btnPrimary = $previewClient.SetOptionsAsync('vs-smoke-btn', $btnOpts, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $btnPrimary -or $btnPrimary.Mode -ne 'live' -or $btnPrimary.PngBase64 -eq $btnFrame.PngBase64) {
            throw "Expected AntButton Primary scenario switch to render a distinct primary button frame."
        }
        $btnStyleEdit = $antBtnSource.Replace('border-radius: {token.BorderRadius};', 'border-radius: 14px;')
        $btnHot = $previewClient.UpdateDocumentAsync('vs-smoke-btn', $antBtnPath, $btnStyleEdit, $false, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $btnHot -or $btnHot.Mode -ne 'hot-patched') {
            throw "Expected AntButton custom-token style edit to hot-patch cleanly, got mode=$($btnHot.Mode)."
        }
        $previewClient.CloseSessionAsync('vs-smoke-btn', [System.Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null

        # Verify DI page component (MainView.wowui) boots into live mode via bundled PreviewHost
        $mainViewPath = Join-Path $repoRoot 'samples\WowUI.Demo.QuickStart\MainView.wowui'
        $mainViewSource = [System.IO.File]::ReadAllText($mainViewPath)
        $mvOpts = [Activator]::CreateInstance($previewOptionsType)
        $mvOpts.Theme = 'light'
        $mvOpts.Width = 640
        $mvOpts.Height = 420
        $mvOpts.Scale = 1.0
        $mvOpts.Mode = 'auto'
        $mvFrame = $previewClient.OpenAsync('vs-smoke-mv', $mainViewPath, $mainViewSource, $repoRoot, $mvOpts, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        if ($null -eq $mvFrame -or $mvFrame.Mode -ne 'live' -or $mvFrame.NodeCount -lt 8) {
            throw "Expected live MainView preview via DI synthesis, got mode=$($mvFrame.Mode), nodes=$($mvFrame.NodeCount)."
        }
        $previewClient.CloseSessionAsync('vs-smoke-mv', [System.Threading.CancellationToken]::None).GetAwaiter().GetResult() | Out-Null

        $previewClient.ShutdownAsync().GetAwaiter().GetResult()
    } finally {
        $previewClient.Dispose()
    }

    # 8. Verify resizable 4-dock split layout geometry, persistence, and WPF WowUiPreviewControl toolbar actions
    $dockEnumType = $extAsm.GetType('WowUI.VisualStudio.WowUiPreviewDock', $true)
    $layoutPrefsType = $extAsm.GetType('WowUI.VisualStudio.WowUiPreviewLayoutPreferences', $true)
    $layoutStateType = $extAsm.GetType('WowUI.VisualStudio.WowUiPreviewLayoutState', $true)

    $dockRight = [Enum]::Parse($dockEnumType, 'Right')
    $dockBottom = [Enum]::Parse($dockEnumType, 'Bottom')
    $dockLeft = [Enum]::Parse($dockEnumType, 'Left')
    $dockTop = [Enum]::Parse($dockEnumType, 'Top')

    # Verify drag math in all 4 dock orientations & clamping invariants
    $wRightWider = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockRight, 600.0, -140.0, 0.0, 1400.0, 6.0))
    $wRightNarrower = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockRight, 600.0, 200.0, 0.0, 1400.0, 6.0))
    $wLeftWider = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockLeft, 500.0, 120.0, 0.0, 1400.0, 6.0))
    $hBottomTaller = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockBottom, 360.0, 0.0, -110.0, 1000.0, 6.0))
    $hTopTaller = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockTop, 360.0, 0.0, 90.0, 1000.0, 6.0))
    $wClampedMax = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockRight, 600.0, -2000.0, 0.0, 1000.0, 6.0))
    $wClampedMin = $layoutPrefsType.GetMethod('ComputeDraggedSize').Invoke($null, @($dockRight, 600.0, 2000.0, 0.0, 1000.0, 6.0))
    if ($wRightWider -ne 740.0 -or $wRightNarrower -ne 400.0 -or $wLeftWider -ne 620.0 -or
        $hBottomTaller -ne 470.0 -or $hTopTaller -ne 450.0 -or
        $wClampedMax -ne 814.0 -or $wClampedMin -ne 240.0) {
        throw "Unexpected ComputeDraggedSize results: RightWider=$wRightWider, RightNarrower=$wRightNarrower, LeftWider=$wLeftWider, BottomTaller=$hBottomTaller, TopTaller=$hTopTaller, Max=$wClampedMax, Min=$wClampedMin"
    }

    # Verify orientation toggle & swap transitions
    if ($layoutPrefsType.GetMethod('ToggleOrientation').Invoke($null, @($dockRight)) -ne $dockBottom -or
        $layoutPrefsType.GetMethod('ToggleOrientation').Invoke($null, @($dockBottom)) -ne $dockRight -or
        $layoutPrefsType.GetMethod('SwapDock').Invoke($null, @($dockRight)) -ne $dockLeft -or
        $layoutPrefsType.GetMethod('SwapDock').Invoke($null, @($dockBottom)) -ne $dockTop) {
        throw 'Unexpected ToggleOrientation or SwapDock transition.'
    }

    # Verify JSON layout preference persistence round-trip
    $tmpPrefsPath = [string](Join-Path $extractDir 'vs-preview-layout-test.json')
    $st = [Activator]::CreateInstance($layoutStateType)
    $st.Dock = $dockBottom
    $st.HorizontalRatio = 0.55
    $st.VerticalRatio = 0.38
    $null = $layoutPrefsType.GetMethod('Save').Invoke($null, [object[]]@($st, $tmpPrefsPath))
    $loadedSt = $layoutPrefsType.GetMethod('Load').Invoke($null, [object[]]@($tmpPrefsPath))
    if ($loadedSt.Dock -ne $dockBottom -or [Math]::Abs($loadedSt.HorizontalRatio - 0.55) -gt 0.001 -or [Math]::Abs($loadedSt.VerticalRatio - 0.38) -gt 0.001) {
        throw "Layout preference persistence mismatch: Dock=$($loadedSt.Dock), H=$($loadedSt.HorizontalRatio), V=$($loadedSt.VerticalRatio)"
    }

    # Verify WPF WowUiPreviewControl instantiation, dock buttons, swap, close event, and non-blocking Dispose on an STA thread
    $runWpfCheck = {
        param($loadedAsm, $dockBottomVal, $dockTopVal, $dockLeftVal, $dockRightVal)
        Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
        $ctrlType = $loadedAsm.GetType('WowUI.VisualStudio.WowUiPreviewControl', $true)
        $ctrl = [Activator]::CreateInstance($ctrlType, @($true, $null))
        try {
            $ctrl.SetActiveDock($dockBottomVal)
            $ctrl.SetActiveDock($dockTopVal)
            $ctrl.SetActiveDock($dockLeftVal)
            $ctrl.SetActiveDock($dockRightVal)

            $snap = $ctrl.CaptureUiState()
            $ctrl.ApplyUiState($snap)

            $flags = [System.Reflection.BindingFlags]::Instance -bor [System.Reflection.BindingFlags]::NonPublic
            $splitVBtn = $ctrlType.GetField('_splitVerticalButton', $flags).GetValue($ctrl)
            $splitHBtn = $ctrlType.GetField('_splitHorizontalButton', $flags).GetValue($ctrl)
            $swapBtn = $ctrlType.GetField('_swapPanesButton', $flags).GetValue($ctrl)
            $closeBtn = $ctrlType.GetField('_closeButton', $flags).GetValue($ctrl)
            if ($null -eq $splitVBtn -or $null -eq $splitHBtn -or $null -eq $swapBtn -or $null -eq $closeBtn) {
                throw 'WowUiPreviewControl is missing required split/swap/close toolbar controls.'
            }
            if ($splitVBtn.IsChecked -ne $true -or $splitHBtn.IsChecked -ne $false) {
                throw "Expected vertical split checked for Dock=Right, got V=$($splitVBtn.IsChecked), H=$($splitHBtn.IsChecked)."
            }

            # Wire DockChangeRequested, SwapPanesRequested, and CloseRequested dynamically without parse-time type literals
            $script:dockEvents = New-Object System.Collections.ArrayList
            $script:swapCount = 0
            $script:closeCount = 0
            $dockEvtInfo = $ctrlType.GetEvent('DockChangeRequested')
            $swapEvtInfo = $ctrlType.GetEvent('SwapPanesRequested')
            $closeEvtInfo = $ctrlType.GetEvent('CloseRequested')

            $dockSb = { param($sender, $dockArg) [void]$script:dockEvents.Add($dockArg.ToString()) }
            $swapSb = { param($sender, $evtArgs) $script:swapCount++ }
            $closeSb = { param($sender, $evtArgs) $script:closeCount++ }

            $dockDel = $dockSb -as $dockEvtInfo.EventHandlerType
            $swapDel = $swapSb -as $swapEvtInfo.EventHandlerType
            $closeDel = $closeSb -as $closeEvtInfo.EventHandlerType
            $dockEvtInfo.AddEventHandler($ctrl, $dockDel)
            $swapEvtInfo.AddEventHandler($ctrl, $swapDel)
            $closeEvtInfo.AddEventHandler($ctrl, $closeDel)

            $splitHBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
            $swapBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
            $closeBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))

            if ($script:dockEvents.Count -lt 1 -or $script:dockEvents[0] -ne 'Bottom') {
                throw "Expected DockChangeRequested='Bottom' when clicking top-bottom split button, got: $($script:dockEvents -join ',')"
            }
            if ($script:swapCount -ne 1) {
                throw "Expected SwapPanesRequested to fire once, got $($script:swapCount)."
            }
            if ($script:closeCount -ne 1) {
                throw "Expected CloseRequested to fire once, got $($script:closeCount)."
            }
        } finally {
            $swDispose = [System.Diagnostics.Stopwatch]::StartNew()
            $ctrl.Dispose()
            $swDispose.Stop()
            if ($swDispose.ElapsedMilliseconds -gt 500) {
                throw "WowUiPreviewControl.Dispose() blocked UI thread for $($swDispose.ElapsedMilliseconds)ms."
            }
        }
    }

    if ([System.Threading.Thread]::CurrentThread.GetApartmentState() -eq [System.Threading.ApartmentState]::STA) {
        & $runWpfCheck $extAsm $dockBottom $dockTop $dockLeft $dockRight
    } else {
        $rs = [System.Management.Automation.Runspaces.RunspaceFactory]::CreateRunspace()
        $rs.ApartmentState = [System.Threading.ApartmentState]::STA
        $rs.ThreadOptions = [System.Management.Automation.Runspaces.PSThreadOptions]::ReuseThread
        $rs.Open()
        try {
            $ps = [powershell]::Create()
            $ps.Runspace = $rs
            [void]$ps.AddScript($runWpfCheck).AddArgument($extAsm).AddArgument($dockBottom).AddArgument($dockTop).AddArgument($dockLeft).AddArgument($dockRight)
            $null = $ps.Invoke()
            if ($ps.HadErrors) {
                throw "WPF STA runspace error: $($ps.Streams.Error[0])"
            }
        } finally {
            $rs.Close()
            $rs.Dispose()
        }
    }

    Write-Host '    PASS - Live WowUiPreviewHostClient + 4-Dock Split Layout + WPF Toolbar/Close (.NET Framework) verified' -ForegroundColor Green
} finally {
    if ('WowUiVsixContractResolver' -as [type]) {
        [WowUiVsixContractResolver]::Clear()
    }
    # Release temp directory best-effort (extracted DLL remains loaded in current PS AppDomain until exit)
    try {
        if (Test-Path $extractDir) {
            Get-ChildItem $extractDir -Recurse -File | Where-Object { $_.Name -ne 'WowUI.VisualStudio.dll' } | Remove-Item -Force -ErrorAction SilentlyContinue
        }
    } catch { }
}

# Copy final verified VSIX into gitignored artifacts/vsix/
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$destVsix = Join-Path $OutputDir 'WowUI.VisualStudio.vsix'
Copy-Item $vsixPath $destVsix -Force
Write-Host ('VSIX BUILD & E2E VERIFICATION PASSED -> {0} (v{1}, {2:N2} MB)' -f $destVsix, $builtVersionText, ($vsixSize / 1MB)) -ForegroundColor Green
exit 0
