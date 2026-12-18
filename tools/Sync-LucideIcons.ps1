#Requires -Version 5.1
<#
.SYNOPSIS
    Generates WowUI.Lucide.Icons C# icon classes, alias classes, and the opt-in catalog from Lucide Icons sources.

.DESCRIPTION
    Reads Lucide icon-nodes.json and lucide-icons-<version>.zip (either from local paths or downloaded
    from official Lucide release / unpkg endpoints), converts all 6 Lucide SVG primitive types
    (path, circle, ellipse, line, polyline, rect) into canonical 24x24 SVG path data compatible with
    WowUI.Style.SvgPathParser, separates fill="currentColor" elements into FilledStrokePathData, and
    deterministically emits UTF-8 (no BOM) LF-terminated C# files:

      - <OutputDir>/Icons/LucideIcons.<Letter>.g.cs  (canonical icon classes grouped by first letter)
      - <OutputDir>/Icons/LucideAliases.g.cs         (non-colliding alias classes reusing Target.Data)
      - <OutputDir>/Catalog/LucideIconCatalog.g.cs   (opt-in zero-reflection runtime lookup catalog)

    This file is intentionally ASCII-only for Windows PowerShell 5.1 compatibility.

.PARAMETER Version
    Lucide Icons release version to record and (if local archives are omitted) download. Default: 1.94.0.

.PARAMETER IconNodesPath
    Optional local path to Lucide icon-nodes.json. When omitted, downloads from unpkg/jsDelivr for -Version.

.PARAMETER IconsZipPath
    Optional local path to lucide-icons-<Version>.zip. When omitted, downloads from GitHub Releases for -Version.

.PARAMETER OutputDir
    Target directory for generated files. Defaults to <repoRoot>/src/WowUI.Lucide.Icons.

.EXAMPLE
    .\tools\Sync-LucideIcons.ps1 -Version 1.94.0

.EXAMPLE
    .\tools\Sync-LucideIcons.ps1 -Version 1.94.0 -IconNodesPath .\icon-nodes.json -IconsZipPath .\lucide-icons-1.94.0.zip
#>
[CmdletBinding()]
param(
    [ValidateNotNullOrEmpty()]
    [string]$Version = '1.94.0',

    [string]$IconNodesPath,

    [string]$IconsZipPath,

    [string]$OutputDir
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Web.Extensions
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'src\WowUI.Lucide.Icons'
}
else {
    $OutputDir = [System.IO.Path]::GetFullPath($OutputDir)
}

$invariant = [System.Globalization.CultureInfo]::InvariantCulture
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

# Allowed attributes per Lucide SVG primitive tag (fail fast on any unexpected attribute).
$allowedAttrsByTag = @{
    'path'     = [string[]]@('d', 'fill')
    'circle'   = [string[]]@('cx', 'cy', 'r', 'fill')
    'ellipse'  = [string[]]@('cx', 'cy', 'rx', 'ry', 'fill')
    'line'     = [string[]]@('x1', 'y1', 'x2', 'y2', 'fill')
    'polyline' = [string[]]@('points', 'fill')
    'rect'     = [string[]]@('x', 'y', 'width', 'height', 'rx', 'ry', 'fill')
}

function Invoke-DownloadFile {
    param(
        [string[]]$Urls,
        [string]$DestinationPath
    )

    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    $lastError = $null
    foreach ($url in $Urls) {
        try {
            Write-Host "Downloading $url ..." -ForegroundColor Cyan
            Invoke-WebRequest -Uri $url -OutFile $DestinationPath -UseBasicParsing
            if ((Test-Path -LiteralPath $DestinationPath) -and ((Get-Item -LiteralPath $DestinationPath).Length -gt 0)) {
                return
            }
            $lastError = "Downloaded empty file from $url"
        }
        catch {
            $lastError = "Failed downloading $url : $($_.Exception.Message)"
            Write-Warning $lastError
        }
    }
    throw $lastError
}

function Parse-SvgNumber {
    param(
        [string]$Raw,
        [string]$Context
    )

    if ([string]::IsNullOrWhiteSpace($Raw)) {
        throw "Empty numeric SVG attribute in $Context."
    }

    [double]$parsed = 0.0
    $styles = [System.Globalization.NumberStyles]::Float
    if (-not [double]::TryParse($Raw.Trim(), $styles, $invariant, [ref]$parsed) -or [double]::IsNaN($parsed) -or [double]::IsInfinity($parsed)) {
        throw "Invalid numeric SVG value '$Raw' in $Context."
    }
    return $parsed
}

function Get-OptionalSvgNumber {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$Key,
        [double]$DefaultValue,
        [string]$Context
    )

    if (-not $Attrs.ContainsKey($Key) -or $null -eq $Attrs[$Key]) {
        return $DefaultValue
    }
    return Parse-SvgNumber -Raw ([string]$Attrs[$Key]) -Context "$Context@$Key"
}

function Format-SvgNumber {
    param([double]$Value)

    if ([double]::IsNaN($Value) -or [double]::IsInfinity($Value)) {
        throw "Cannot format non-finite SVG coordinate: $Value"
    }

    $rounded = [Math]::Round($Value, 6)
    if ($rounded -eq 0.0) {
        return '0'
    }
    return $rounded.ToString('0.######', $invariant)
}

function Test-SvgCommandChar {
    param([char]$Ch)

    return ('MmLlHhVvCcSsQqTtAaZz'.IndexOf($Ch) -ge 0)
}

function Read-SvgPathNumberToken {
    param(
        [string]$Text,
        [ref]$Pos,
        [string]$Context
    )

    $len = $Text.Length
    $p = $Pos.Value

    # Skip SVG whitespace and commas (matches WowUI.Style.SvgPathParser.SkipWsAndCommas).
    while ($p -lt $len) {
        $c = $Text[$p]
        if ($c -eq ',' -or $c -eq ' ' -or $c -eq "`t" -or $c -eq "`r" -or $c -eq "`n") {
            $p++
        }
        else {
            break
        }
    }

    $start = $p
    if ($p -ge $len) {
        throw "Unexpected end of SVG path data while reading number in $Context."
    }

    if ($Text[$p] -eq '+' -or $Text[$p] -eq '-') {
        $p++
    }

    $hasDigits = $false
    while ($p -lt $len -and $Text[$p] -ge '0' -and $Text[$p] -le '9') {
        $hasDigits = $true
        $p++
    }

    if ($p -lt $len -and $Text[$p] -eq '.') {
        $p++
        while ($p -lt $len -and $Text[$p] -ge '0' -and $Text[$p] -le '9') {
            $hasDigits = $true
            $p++
        }
    }

    if (-not $hasDigits) {
        throw "Expected number at offset $start in SVG path data for $Context ('$Text')."
    }

    if ($p -lt $len -and ($Text[$p] -eq 'e' -or $Text[$p] -eq 'E')) {
        $expPos = $p + 1
        if ($expPos -lt $len -and ($Text[$expPos] -eq '+' -or $Text[$expPos] -eq '-')) {
            $expPos++
        }
        $expDigits = $expPos
        while ($expDigits -lt $len -and $Text[$expDigits] -ge '0' -and $Text[$expDigits] -le '9') {
            $expDigits++
        }
        if ($expDigits -gt $expPos) {
            $p = $expDigits
        }
    }

    $token = $Text.Substring($start, $p - $start)
    # Validate token parses as a finite float.
    [void](Parse-SvgNumber -Raw $token -Context $Context)
    $Pos.Value = $p
    return $token
}

function Normalize-SvgPathData {
    param(
        [string]$RawD,
        [string]$IconName
    )

    if ([string]::IsNullOrWhiteSpace($RawD)) {
        throw "Empty 'd' attribute on <path> in icon '$IconName'."
    }

    $d = $RawD.Trim()
    # Fail fast on unexpected characters or non-SVG command letters.
    if ($d -notmatch '^[MmLlHhVvCcSsQqTtAaZzEe0-9\.\+\-,\s]+$') {
        throw "Unsupported character in <path d> for icon '$IconName': '$d'"
    }

    $first = $d[0]
    if ($first -cne 'M' -and $first -cne 'm') {
        throw "Expected <path d> in icon '$IconName' to begin with M or m, got '$first': '$d'"
    }

    # In SVG, a standalone <path> starts from (0, 0), so a leading relative 'm x y ...' moves to (x, y)
    # and any subsequent implicit coordinate pairs are relative 'l'. When merging multiple elements into
    # one combined path string, rewrite leading 'm x y' into 'M x y' (and insert explicit 'l' if followed
    # by implicit coordinate pairs) so the subpath stays anchored to (0, 0) instead of the prior element.
    if ($first -ceq 'm') {
        $pos = 1
        $xTok = Read-SvgPathNumberToken -Text $d -Pos ([ref]$pos) -Context "$IconName<path>"
        $yTok = Read-SvgPathNumberToken -Text $d -Pos ([ref]$pos) -Context "$IconName<path>"

        while ($pos -lt $d.Length) {
            $c = $d[$pos]
            if ($c -eq ',' -or $c -eq ' ' -or $c -eq "`t" -or $c -eq "`r" -or $c -eq "`n") {
                $pos++
            }
            else {
                break
            }
        }

        if ($pos -ge $d.Length) {
            return "M$xTok $yTok"
        }

        $rest = $d.Substring($pos)
        if (Test-SvgCommandChar -Ch $rest[0]) {
            return "M$xTok $yTok$rest"
        }
        return "M$xTok $yTok" + "l" + $rest
    }

    return $d
}

function Convert-CircleToPath {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$IconName
    )

    $ctx = "$IconName<circle>"
    $cx = Get-OptionalSvgNumber -Attrs $Attrs -Key 'cx' -DefaultValue 0.0 -Context $ctx
    $cy = Get-OptionalSvgNumber -Attrs $Attrs -Key 'cy' -DefaultValue 0.0 -Context $ctx
    if (-not $Attrs.ContainsKey('r')) {
        throw "Missing required 'r' attribute on $ctx."
    }
    $r = Parse-SvgNumber -Raw ([string]$Attrs['r']) -Context "$ctx@r"
    if ($r -le 0.0) {
        throw "Expected positive radius 'r' on $ctx, got $r."
    }

    $xLeft = Format-SvgNumber ($cx - $r)
    $xRight = Format-SvgNumber ($cx + $r)
    $yStr = Format-SvgNumber $cy
    $rStr = Format-SvgNumber $r

    return "M$xLeft $yStr" + "A$rStr $rStr 0 1 0 $xRight $yStr" + "A$rStr $rStr 0 1 0 $xLeft $yStr" + "Z"
}

function Convert-EllipseToPath {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$IconName
    )

    $ctx = "$IconName<ellipse>"
    $cx = Get-OptionalSvgNumber -Attrs $Attrs -Key 'cx' -DefaultValue 0.0 -Context $ctx
    $cy = Get-OptionalSvgNumber -Attrs $Attrs -Key 'cy' -DefaultValue 0.0 -Context $ctx
    if (-not $Attrs.ContainsKey('rx') -or -not $Attrs.ContainsKey('ry')) {
        throw "Missing required 'rx'/'ry' attribute on $ctx."
    }
    $rx = Parse-SvgNumber -Raw ([string]$Attrs['rx']) -Context "$ctx@rx"
    $ry = Parse-SvgNumber -Raw ([string]$Attrs['ry']) -Context "$ctx@ry"
    if ($rx -le 0.0 -or $ry -le 0.0) {
        throw "Expected positive radii 'rx'/'ry' on $ctx, got rx=$rx, ry=$ry."
    }

    $xLeft = Format-SvgNumber ($cx - $rx)
    $xRight = Format-SvgNumber ($cx + $rx)
    $yStr = Format-SvgNumber $cy
    $rxStr = Format-SvgNumber $rx
    $ryStr = Format-SvgNumber $ry

    return "M$xLeft $yStr" + "A$rxStr $ryStr 0 1 0 $xRight $yStr" + "A$rxStr $ryStr 0 1 0 $xLeft $yStr" + "Z"
}

function Convert-LineToPath {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$IconName
    )

    $ctx = "$IconName<line>"
    $x1 = Format-SvgNumber (Get-OptionalSvgNumber -Attrs $Attrs -Key 'x1' -DefaultValue 0.0 -Context $ctx)
    $y1 = Format-SvgNumber (Get-OptionalSvgNumber -Attrs $Attrs -Key 'y1' -DefaultValue 0.0 -Context $ctx)
    $x2 = Format-SvgNumber (Get-OptionalSvgNumber -Attrs $Attrs -Key 'x2' -DefaultValue 0.0 -Context $ctx)
    $y2 = Format-SvgNumber (Get-OptionalSvgNumber -Attrs $Attrs -Key 'y2' -DefaultValue 0.0 -Context $ctx)

    return "M$x1 $y1" + "L$x2 $y2"
}

function Convert-PolylineToPath {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$IconName
    )

    $ctx = "$IconName<polyline>"
    if (-not $Attrs.ContainsKey('points') -or [string]::IsNullOrWhiteSpace([string]$Attrs['points'])) {
        throw "Missing or empty 'points' attribute on $ctx."
    }

    $raw = ([string]$Attrs['points']).Trim()
    if ($raw -notmatch '^[0-9\.\+\-,eE\s]+$') {
        throw "Unsupported character in 'points' on $ctx ('$raw')."
    }

    $matches = [regex]::Matches($raw, '[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?')
    if ($matches.Count -lt 4 -or ($matches.Count % 2) -ne 0) {
        throw "Expected an even number (>= 4) of coordinates in 'points' on $ctx, got $($matches.Count) ('$raw')."
    }

    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt $matches.Count; $i += 2) {
        $px = Format-SvgNumber (Parse-SvgNumber -Raw $matches[$i].Value -Context $ctx)
        $py = Format-SvgNumber (Parse-SvgNumber -Raw $matches[$i + 1].Value -Context $ctx)
        if ($i -eq 0) {
            [void]$sb.Append("M$px $py")
        }
        else {
            [void]$sb.Append("L$px $py")
        }
    }
    return $sb.ToString()
}

function Convert-RectToPath {
    param(
        [System.Collections.IDictionary]$Attrs,
        [string]$IconName
    )

    $ctx = "$IconName<rect>"
    $x = Get-OptionalSvgNumber -Attrs $Attrs -Key 'x' -DefaultValue 0.0 -Context $ctx
    $y = Get-OptionalSvgNumber -Attrs $Attrs -Key 'y' -DefaultValue 0.0 -Context $ctx
    if (-not $Attrs.ContainsKey('width') -or -not $Attrs.ContainsKey('height')) {
        throw "Missing required 'width'/'height' attribute on $ctx."
    }
    $w = Parse-SvgNumber -Raw ([string]$Attrs['width']) -Context "$ctx@width"
    $h = Parse-SvgNumber -Raw ([string]$Attrs['height']) -Context "$ctx@height"
    if ($w -le 0.0 -or $h -le 0.0) {
        throw "Expected positive 'width'/'height' on $ctx, got width=$w, height=$h."
    }

    # SVG 1.1 / SVG 2 rx/ry defaulting and clamping rules.
    $hasRxAttr = $Attrs.ContainsKey('rx') -and ($null -ne $Attrs['rx'])
    $hasRyAttr = $Attrs.ContainsKey('ry') -and ($null -ne $Attrs['ry'])
    $rawRx = if ($hasRxAttr) { Parse-SvgNumber -Raw ([string]$Attrs['rx']) -Context "$ctx@rx" } else { 0.0 }
    $rawRy = if ($hasRyAttr) { Parse-SvgNumber -Raw ([string]$Attrs['ry']) -Context "$ctx@ry" } else { 0.0 }
    if ($rawRx -lt 0.0 -or $rawRy -lt 0.0) {
        throw "Negative corner radius on $ctx (rx=$rawRx, ry=$rawRy)."
    }

    $hasRx = $hasRxAttr -and ($rawRx -gt 0.0)
    $hasRy = $hasRyAttr -and ($rawRy -gt 0.0)

    [double]$rx = 0.0
    [double]$ry = 0.0
    if ($hasRx -and $hasRy) {
        $rx = $rawRx
        $ry = $rawRy
    }
    elseif ($hasRx) {
        $rx = $rawRx
        $ry = $rawRx
    }
    elseif ($hasRy) {
        $rx = $rawRy
        $ry = $rawRy
    }

    $rx = [Math]::Min($rx, $w * 0.5)
    $ry = [Math]::Min($ry, $h * 0.5)

    $right = $x + $w
    $bottom = $y + $h

    if ($rx -le 0.0 -or $ry -le 0.0) {
        $xStr = Format-SvgNumber $x
        $yStr = Format-SvgNumber $y
        $rStr = Format-SvgNumber $right
        $bStr = Format-SvgNumber $bottom
        return "M$xStr $yStr" + "H$rStr" + "V$bStr" + "H$xStr" + "Z"
    }

    $xStr = Format-SvgNumber $x
    $yStr = Format-SvgNumber $y
    $rightStr = Format-SvgNumber $right
    $bottomStr = Format-SvgNumber $bottom
    $rxStr = Format-SvgNumber $rx
    $ryStr = Format-SvgNumber $ry
    $xPlusRx = Format-SvgNumber ($x + $rx)
    $rightMinusRx = Format-SvgNumber ($right - $rx)
    $yPlusRy = Format-SvgNumber ($y + $ry)
    $bottomMinusRy = Format-SvgNumber ($bottom - $ry)

    $hasHorizEdge = [Math]::Abs(($right - $rx) - ($x + $rx)) -gt 1e-9
    $hasVertEdge = [Math]::Abs(($bottom - $ry) - ($y + $ry)) -gt 1e-9

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("M$xPlusRx $yStr")
    if ($hasHorizEdge) { [void]$sb.Append("H$rightMinusRx") }
    [void]$sb.Append("A$rxStr $ryStr 0 0 1 $rightStr $yPlusRy")
    if ($hasVertEdge) { [void]$sb.Append("V$bottomMinusRy") }
    [void]$sb.Append("A$rxStr $ryStr 0 0 1 $rightMinusRx $bottomStr")
    if ($hasHorizEdge) { [void]$sb.Append("H$xPlusRx") }
    [void]$sb.Append("A$rxStr $ryStr 0 0 1 $xStr $bottomMinusRy")
    if ($hasVertEdge) { [void]$sb.Append("V$yPlusRy") }
    [void]$sb.Append("A$rxStr $ryStr 0 0 1 $xPlusRx $yStr")
    [void]$sb.Append('Z')

    return $sb.ToString()
}

function ConvertTo-PascalName {
    param([string]$KebabName)

    if ($KebabName -notmatch '^[a-z0-9]+(-[a-z0-9]+)*$') {
        throw "Invalid Lucide kebab-case icon/alias name: '$KebabName'"
    }

    $sb = New-Object System.Text.StringBuilder($KebabName.Length)
    $upperNext = $true
    for ($i = 0; $i -lt $KebabName.Length; $i++) {
        $ch = $KebabName[$i]
        if ($ch -eq '-') {
            $upperNext = $true
            continue
        }
        if ($upperNext) {
            [void]$sb.Append([char]::ToUpperInvariant($ch))
            $upperNext = $false
        }
        else {
            [void]$sb.Append($ch)
        }
    }

    $pascal = $sb.ToString()
    if ($pascal -notmatch '^[A-Za-z][A-Za-z0-9]*$') {
        throw "Derived PascalCase name '$pascal' from '$KebabName' is not a valid C# identifier suffix."
    }
    return $pascal
}

function Escape-CSharpString {
    param([string]$Value)

    return $Value.Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
}

function Write-Utf8LfFile {
    param(
        [string]$Path,
        [string]$Content
    )

    $dir = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $dir)) {
        [void](New-Item -ItemType Directory -Path $dir -Force)
    }

    $normalized = $Content.Replace("`r`n", "`n").Replace("`r", "`n")
    if (-not $normalized.EndsWith("`n")) {
        $normalized += "`n"
    }
    [System.IO.File]::WriteAllText($Path, $normalized, $utf8NoBom)
}

function New-GeneratedHeader {
    param([string]$LucideVersion)

    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append("// <auto-generated />`n")
    [void]$sb.Append("// Generated by tools/Sync-LucideIcons.ps1 from Lucide Icons v$LucideVersion.`n")
    [void]$sb.Append("// Do not edit this file manually; run tools/Sync-LucideIcons.ps1 to regenerate.`n")
    [void]$sb.Append("`n")
    [void]$sb.Append("#nullable enable`n")
    return $sb.ToString()
}

$tempDir = $null
try {
    if ([string]::IsNullOrWhiteSpace($IconNodesPath) -or [string]::IsNullOrWhiteSpace($IconsZipPath)) {
        $tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("wowui-lucide-sync-" + [Guid]::NewGuid().ToString('N'))
        [void](New-Item -ItemType Directory -Path $tempDir -Force)
    }

    if ([string]::IsNullOrWhiteSpace($IconNodesPath)) {
        $IconNodesPath = Join-Path $tempDir 'icon-nodes.json'
        Invoke-DownloadFile -Urls @(
            "https://unpkg.com/lucide-static@$Version/icon-nodes.json",
            "https://cdn.jsdelivr.net/npm/lucide-static@$Version/icon-nodes.json"
        ) -DestinationPath $IconNodesPath
    }
    else {
        $IconNodesPath = [System.IO.Path]::GetFullPath($IconNodesPath)
        if (-not (Test-Path -LiteralPath $IconNodesPath)) {
            throw "IconNodesPath does not exist: $IconNodesPath"
        }
    }

    if ([string]::IsNullOrWhiteSpace($IconsZipPath)) {
        $IconsZipPath = Join-Path $tempDir "lucide-icons-$Version.zip"
        Invoke-DownloadFile -Urls @(
            "https://github.com/lucide-icons/lucide/releases/download/$Version/lucide-icons-$Version.zip"
        ) -DestinationPath $IconsZipPath
    }
    else {
        $IconsZipPath = [System.IO.Path]::GetFullPath($IconsZipPath)
        if (-not (Test-Path -LiteralPath $IconsZipPath)) {
            throw "IconsZipPath does not exist: $IconsZipPath"
        }
    }

    Write-Host "Loading Lucide v$Version sources..." -ForegroundColor Cyan
    Write-Host "  icon-nodes.json : $IconNodesPath"
    Write-Host "  icons zip       : $IconsZipPath"
    Write-Host "  output dir      : $OutputDir"

    $serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
    $serializer.MaxJsonLength = [int]::MaxValue

    $nodesRaw = [System.IO.File]::ReadAllText($IconNodesPath, [System.Text.Encoding]::UTF8)
    $iconNodes = $serializer.DeserializeObject($nodesRaw)
    if (-not ($iconNodes -is [System.Collections.IDictionary]) -or $iconNodes.Count -eq 0) {
        throw "Failed to parse icon-nodes.json into a non-empty JSON object."
    }

    # Deterministically sort canonical icon names using StringComparer.Ordinal.
    $sortedIconNames = New-Object System.Collections.Generic.List[string]($iconNodes.Count)
    foreach ($key in $iconNodes.Keys) {
        $sortedIconNames.Add([string]$key)
    }
    $sortedIconNames.Sort([System.StringComparer]::Ordinal)

    # Convert every icon's SVG primitive elements into canonical path data.
    $iconsByName = New-Object 'System.Collections.Generic.Dictionary[string,psobject]' ([System.StringComparer]::Ordinal)
    $canonicalClassOrdinal = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
    $canonicalClassIgnoreCase = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $iconsByLetter = New-Object 'System.Collections.Generic.Dictionary[string,System.Collections.Generic.List[psobject]]' ([System.StringComparer]::Ordinal)

    $elementCounts = @{
        'path'     = 0
        'circle'   = 0
        'ellipse'  = 0
        'line'     = 0
        'polyline' = 0
        'rect'     = 0
    }
    $filledElementCount = 0
    $filledIconCount = 0

    foreach ($iconName in $sortedIconNames) {
        $elements = $iconNodes[$iconName]
        if ($null -eq $elements -or $elements.Count -eq 0) {
            throw "Icon '$iconName' contains no SVG elements."
        }

        $pascalName = ConvertTo-PascalName -KebabName $iconName
        $className = 'Lucide' + $pascalName
        if ($canonicalClassOrdinal.ContainsKey($className)) {
            throw "Ordinal class name collision: '$className' for '$iconName' and '$($canonicalClassOrdinal[$className])'."
        }
        $canonicalClassOrdinal[$className] = $iconName
        [void]$canonicalClassIgnoreCase.Add($className)

        $strokeSegments = New-Object System.Collections.Generic.List[string]
        $filledSegments = New-Object System.Collections.Generic.List[string]

        foreach ($el in $elements) {
            if ($null -eq $el -or $el.Count -ne 2) {
                throw "Malformed SVG element tuple in icon '$iconName'."
            }

            $tag = [string]$el[0]
            $attrs = $el[1]
            if (-not ($attrs -is [System.Collections.IDictionary])) {
                throw "Malformed attributes object on <$tag> in icon '$iconName'."
            }

            if (-not $allowedAttrsByTag.ContainsKey($tag)) {
                throw "Unexpected SVG tag <$tag> in icon '$iconName'."
            }

            $allowedAttrs = $allowedAttrsByTag[$tag]
            foreach ($attrKey in $attrs.Keys) {
                $ak = [string]$attrKey
                if ($allowedAttrs -notcontains $ak) {
                    throw "Unexpected SVG attribute '$ak' on <$tag> in icon '$iconName'."
                }
            }

            $isFilled = $false
            if ($attrs.ContainsKey('fill') -and $null -ne $attrs['fill']) {
                $fillVal = ([string]$attrs['fill']).Trim()
                if ($fillVal -ceq 'currentColor') {
                    $isFilled = $true
                }
                elseif ($fillVal -cne 'none') {
                    throw "Unexpected SVG fill='$fillVal' on <$tag> in icon '$iconName'."
                }
            }

            $segment = switch ($tag) {
                'path' {
                    if (-not $attrs.ContainsKey('d')) { throw "Missing 'd' on <path> in icon '$iconName'." }
                    Normalize-SvgPathData -RawD ([string]$attrs['d']) -IconName $iconName
                }
                'circle'   { Convert-CircleToPath -Attrs $attrs -IconName $iconName }
                'ellipse'  { Convert-EllipseToPath -Attrs $attrs -IconName $iconName }
                'line'     { Convert-LineToPath -Attrs $attrs -IconName $iconName }
                'polyline' { Convert-PolylineToPath -Attrs $attrs -IconName $iconName }
                'rect'     { Convert-RectToPath -Attrs $attrs -IconName $iconName }
                default    { throw "Unhandled SVG tag <$tag> in icon '$iconName'." }
            }

            $elementCounts[$tag]++
            if ($isFilled) {
                $filledElementCount++
                $filledSegments.Add($segment)
            }
            else {
                $strokeSegments.Add($segment)
            }
        }

        $strokePathData = [string]::Join(' ', $strokeSegments.ToArray())
        $filledPathData = if ($filledSegments.Count -gt 0) {
            $filledIconCount++
            [string]::Join(' ', $filledSegments.ToArray())
        }
        else {
            $null
        }

        if ([string]::IsNullOrWhiteSpace($strokePathData) -and [string]::IsNullOrWhiteSpace($filledPathData)) {
            throw "Icon '$iconName' produced empty stroke and filled path data."
        }

        $letter = $pascalName.Substring(0, 1)
        $iconRecord = [pscustomobject]@{
            Name                 = $iconName
            PascalName           = $pascalName
            ClassName            = $className
            Letter               = $letter
            StrokePathData       = $strokePathData
            FilledStrokePathData = $filledPathData
            Aliases              = (New-Object System.Collections.Generic.List[string])
        }

        $iconsByName[$iconName] = $iconRecord
        if (-not $iconsByLetter.ContainsKey($letter)) {
            $iconsByLetter[$letter] = New-Object System.Collections.Generic.List[psobject]
        }
        $iconsByLetter[$letter].Add($iconRecord)
    }

    # Parse alias metadata from lucide-icons-<version>.zip (icons/*.json).
    $aliasesByName = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([System.StringComparer]::Ordinal)
    $zipIconJsonNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)

    $zip = [System.IO.Compression.ZipFile]::OpenRead($IconsZipPath)
    try {
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -notmatch '^icons/([^/]+)\.json$') {
                continue
            }

            $targetName = $Matches[1]
            if (-not $zipIconJsonNames.Add($targetName)) {
                throw "Duplicate icon metadata entry in zip: $($entry.FullName)"
            }
            if (-not $iconsByName.ContainsKey($targetName)) {
                throw "Zip metadata icon '$targetName' is missing from icon-nodes.json."
            }

            $stream = $entry.Open()
            try {
                $reader = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
                try {
                    $metaJson = $reader.ReadToEnd()
                }
                finally {
                    $reader.Dispose()
                }
            }
            finally {
                $stream.Dispose()
            }

            $meta = $serializer.DeserializeObject($metaJson)
            if (-not ($meta -is [System.Collections.IDictionary])) {
                throw "Malformed JSON metadata in zip entry '$($entry.FullName)'."
            }

            if ($meta.ContainsKey('aliases') -and $null -ne $meta['aliases']) {
                foreach ($aliasItem in $meta['aliases']) {
                    $aliasName = $null
                    if ($aliasItem -is [string]) {
                        $aliasName = $aliasItem.Trim()
                    }
                    elseif ($aliasItem -is [System.Collections.IDictionary] -and $aliasItem.ContainsKey('name')) {
                        $aliasName = ([string]$aliasItem['name']).Trim()
                    }
                    else {
                        throw "Unexpected alias entry format in '$($entry.FullName)'."
                    }

                    if ([string]::IsNullOrWhiteSpace($aliasName)) {
                        throw "Empty alias name in '$($entry.FullName)'."
                    }

                    # Validate kebab-case syntax.
                    [void](ConvertTo-PascalName -KebabName $aliasName)

                    if ($iconsByName.ContainsKey($aliasName)) {
                        throw "Alias '$aliasName' (target '$targetName') collides with canonical icon '$aliasName'."
                    }
                    if ($aliasesByName.ContainsKey($aliasName)) {
                        throw "Duplicate alias '$aliasName' targeting both '$($aliasesByName[$aliasName])' and '$targetName'."
                    }

                    $aliasesByName[$aliasName] = $targetName
                    $iconsByName[$targetName].Aliases.Add($aliasName)
                }
            }
        }
    }
    finally {
        $zip.Dispose()
    }

    if ($zipIconJsonNames.Count -ne $iconsByName.Count) {
        throw "Icon count mismatch: icon-nodes.json has $($iconsByName.Count) icons, zip has $($zipIconJsonNames.Count) icons/*.json entries."
    }

    # Deterministically sort aliases on each icon and globally by StringComparer.Ordinal.
    foreach ($iconName in $sortedIconNames) {
        $iconsByName[$iconName].Aliases.Sort([System.StringComparer]::Ordinal)
    }
    $sortedAliasNames = New-Object System.Collections.Generic.List[string]($aliasesByName.Count)
    foreach ($aliasKey in $aliasesByName.Keys) {
        $sortedAliasNames.Add($aliasKey)
    }
    $sortedAliasNames.Sort([System.StringComparer]::Ordinal)

    # 1. Emit Icons/LucideIcons.<Letter>.g.cs files.
    $iconsDir = Join-Path $OutputDir 'Icons'
    if (-not (Test-Path -LiteralPath $iconsDir)) {
        [void](New-Item -ItemType Directory -Path $iconsDir -Force)
    }

    $sortedLetters = New-Object System.Collections.Generic.List[string]($iconsByLetter.Count)
    foreach ($letterKey in $iconsByLetter.Keys) {
        $sortedLetters.Add($letterKey)
    }
    $sortedLetters.Sort([System.StringComparer]::Ordinal)

    $header = New-GeneratedHeader -LucideVersion $Version
    $writtenIconFiles = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

    foreach ($letter in $sortedLetters) {
        $bucket = $iconsByLetter[$letter]
        $sb = New-Object System.Text.StringBuilder($bucket.Count * 384)
        [void]$sb.Append($header)
        [void]$sb.Append("`nnamespace WowUI.Lucide.Icons;`n")

        foreach ($icon in $bucket) {
            $escapedName = Escape-CSharpString -Value $icon.Name
            $escapedStroke = Escape-CSharpString -Value $icon.StrokePathData

            [void]$sb.Append("`n")
            [void]$sb.Append("/// <summary>Lucide <c>$($icon.Name)</c> icon (24x24 GPU vector).</summary>`n")
            [void]$sb.Append("public sealed class $($icon.ClassName) : LucideIconBase`n")
            [void]$sb.Append("{`n")
            [void]$sb.Append("    /// <summary>Immutable icon geometry descriptor for <c>$($icon.Name)</c>.</summary>`n")
            if ($null -ne $icon.FilledStrokePathData) {
                $escapedFilled = Escape-CSharpString -Value $icon.FilledStrokePathData
                [void]$sb.Append("    public static readonly LucideIconData Data = new(`"$escapedName`", `"$escapedStroke`", `"$escapedFilled`");`n")
            }
            else {
                [void]$sb.Append("    public static readonly LucideIconData Data = new(`"$escapedName`", `"$escapedStroke`");`n")
            }
            [void]$sb.Append("`n")
            [void]$sb.Append("    /// <inheritdoc />`n")
            [void]$sb.Append("    protected override LucideIconData? IconData => Data;`n")
            [void]$sb.Append("}`n")
        }

        $fileName = "LucideIcons.$letter.g.cs"
        $filePath = Join-Path $iconsDir $fileName
        Write-Utf8LfFile -Path $filePath -Content $sb.ToString()
        [void]$writtenIconFiles.Add($fileName)
    }

    # Remove stale LucideIcons.*.g.cs letter files if any letter became empty in a newer Lucide release.
    Get-ChildItem -LiteralPath $iconsDir -Filter 'LucideIcons.*.g.cs' -File | ForEach-Object {
        if (-not $writtenIconFiles.Contains($_.Name)) {
            Remove-Item -LiteralPath $_.FullName -Force
        }
    }

    # 2. Emit Icons/LucideAliases.g.cs (skipping any alias whose Lucide<PascalName> collides
    #    case-insensitively or ordinally with any canonical class name or earlier alias class name).
    $usedClassNamesIgnoreCase = New-Object 'System.Collections.Generic.HashSet[string]' ($canonicalClassIgnoreCase, [System.StringComparer]::OrdinalIgnoreCase)
    $emittedAliasClassCount = 0
    $skippedCollidingAliases = New-Object System.Collections.Generic.List[string]

    $aliasSb = New-Object System.Text.StringBuilder($sortedAliasNames.Count * 320)
    [void]$aliasSb.Append($header)
    [void]$aliasSb.Append("`nnamespace WowUI.Lucide.Icons;`n")

    foreach ($aliasName in $sortedAliasNames) {
        $targetName = $aliasesByName[$aliasName]
        $targetIcon = $iconsByName[$targetName]
        $aliasClassName = 'Lucide' + (ConvertTo-PascalName -KebabName $aliasName)

        if (-not $usedClassNamesIgnoreCase.Add($aliasClassName)) {
            $skippedCollidingAliases.Add("$aliasName ($aliasClassName -> $($targetIcon.ClassName))")
            continue
        }

        $emittedAliasClassCount++
        [void]$aliasSb.Append("`n")
        [void]$aliasSb.Append("/// <summary>Lucide <c>$aliasName</c> alias for <see cref=`"$($targetIcon.ClassName)`"/> (<c>$targetName</c>).</summary>`n")
        [void]$aliasSb.Append("public sealed class $aliasClassName : LucideIconBase`n")
        [void]$aliasSb.Append("{`n")
        [void]$aliasSb.Append("    /// <summary>Shared immutable icon geometry descriptor (<see cref=`"$($targetIcon.ClassName).Data`"/>).</summary>`n")
        [void]$aliasSb.Append("    public static readonly LucideIconData Data = $($targetIcon.ClassName).Data;`n")
        [void]$aliasSb.Append("`n")
        [void]$aliasSb.Append("    /// <inheritdoc />`n")
        [void]$aliasSb.Append("    protected override LucideIconData? IconData => $($targetIcon.ClassName).Data;`n")
        [void]$aliasSb.Append("}`n")
    }

    $aliasesFilePath = Join-Path $iconsDir 'LucideAliases.g.cs'
    Write-Utf8LfFile -Path $aliasesFilePath -Content $aliasSb.ToString()

    # 3. Emit Catalog/LucideIconCatalog.g.cs (opt-in namespace; zero reflection; supports all canonical icons + all aliases).
    $catalogDir = Join-Path $OutputDir 'Catalog'
    $catalogFilePath = Join-Path $catalogDir 'LucideIconCatalog.g.cs'

    $escapedVersion = Escape-CSharpString -Value $Version
    $catSb = New-Object System.Text.StringBuilder($sortedIconNames.Count * 160)
    [void]$catSb.Append($header)
    [void]$catSb.Append("`n")
    [void]$catSb.Append("using System.Collections.ObjectModel;`n")
    [void]$catSb.Append("using System.Diagnostics.CodeAnalysis;`n")
    [void]$catSb.Append("using WowUI.Lucide.Icons;`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("namespace WowUI.Lucide.Icons.Catalog;`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("/// <summary>`n")
    [void]$catSb.Append("/// Opt-in runtime kebab-case and alias lookup catalog for Lucide Icons v$Version.`n")
    [void]$catSb.Append("/// Never referenced by <see cref=`"LucideIconBase`"/>, <see cref=`"LucideIcon`"/>, or individual icon classes,`n")
    [void]$catSb.Append("/// so Native AOT / ILLink trims this catalog completely unless explicitly called.`n")
    [void]$catSb.Append("/// </summary>`n")
    [void]$catSb.Append("public static class LucideIconCatalog`n")
    [void]$catSb.Append("{`n")
    [void]$catSb.Append("    /// <summary>Lucide Icons release version from which this catalog was generated.</summary>`n")
    [void]$catSb.Append("    public const string LucideVersion = `"$escapedVersion`";`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("    /// <summary>Total number of canonical Lucide icons in this catalog.</summary>`n")
    [void]$catSb.Append("    public const int IconCount = $($sortedIconNames.Count);`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("    /// <summary>Total number of official Lucide aliases supported by <see cref=`"TryGet`"/>.</summary>`n")
    [void]$catSb.Append("    public const int AliasCount = $($sortedAliasNames.Count);`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("    /// <summary>Sorted read-only list of all canonical Lucide kebab-case icon names.</summary>`n")
    [void]$catSb.Append("    public static IReadOnlyList<string> AllIconNames => AllIconNamesHolder.Names;`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("    /// <summary>`n")
    [void]$catSb.Append("    /// Resolves a canonical Lucide kebab-case icon name or official alias (trimmed, case-insensitive)`n")
    [void]$catSb.Append("    /// without reflection.`n")
    [void]$catSb.Append("    /// </summary>`n")
    [void]$catSb.Append("    public static bool TryGet(string? nameOrAlias, [NotNullWhen(true)] out LucideIconData? data)`n")
    [void]$catSb.Append("    {`n")
    [void]$catSb.Append("        if (string.IsNullOrWhiteSpace(nameOrAlias))`n")
    [void]$catSb.Append("        {`n")
    [void]$catSb.Append("            data = null;`n")
    [void]$catSb.Append("            return false;`n")
    [void]$catSb.Append("        }`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("        switch (nameOrAlias.Trim().ToLowerInvariant())`n")
    [void]$catSb.Append("        {`n")

    foreach ($iconName in $sortedIconNames) {
        $icon = $iconsByName[$iconName]
        $escapedName = Escape-CSharpString -Value $icon.Name
        [void]$catSb.Append("            case `"$escapedName`":`n")
        foreach ($aliasName in $icon.Aliases) {
            $escapedAlias = Escape-CSharpString -Value $aliasName
            [void]$catSb.Append("            case `"$escapedAlias`":`n")
        }
        [void]$catSb.Append("                data = $($icon.ClassName).Data;`n")
        [void]$catSb.Append("                return true;`n")
    }

    [void]$catSb.Append("            default:`n")
    [void]$catSb.Append("                data = null;`n")
    [void]$catSb.Append("                return false;`n")
    [void]$catSb.Append("        }`n")
    [void]$catSb.Append("    }`n")
    [void]$catSb.Append("`n")
    [void]$catSb.Append("    private static class AllIconNamesHolder`n")
    [void]$catSb.Append("    {`n")
    [void]$catSb.Append("        internal static readonly ReadOnlyCollection<string> Names = Array.AsReadOnly(new string[]`n")
    [void]$catSb.Append("        {`n")

    foreach ($iconName in $sortedIconNames) {
        $escapedName = Escape-CSharpString -Value $iconName
        [void]$catSb.Append("            `"$escapedName`",`n")
    }

    [void]$catSb.Append("        });`n")
    [void]$catSb.Append("    }`n")
    [void]$catSb.Append("}`n")

    Write-Utf8LfFile -Path $catalogFilePath -Content $catSb.ToString()

    Write-Host ''
    Write-Host "Lucide v$Version code generation succeeded:" -ForegroundColor Green
    Write-Host "  Canonical icons        : $($sortedIconNames.Count) across $($sortedLetters.Count) letter files ($($sortedLetters -join ', '))"
    Write-Host "  Official aliases       : $($sortedAliasNames.Count) in catalog; $emittedAliasClassCount alias classes emitted; $($skippedCollidingAliases.Count) colliding aliases catalog-only"
    Write-Host "  SVG elements converted : path=$($elementCounts['path']), circle=$($elementCounts['circle']), rect=$($elementCounts['rect']), line=$($elementCounts['line']), ellipse=$($elementCounts['ellipse']), polyline=$($elementCounts['polyline'])"
    Write-Host "  Filled currentColor    : $filledIconCount icons ($filledElementCount elements)"
}
finally {
    if ($null -ne $tempDir -and (Test-Path -LiteralPath $tempDir)) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
