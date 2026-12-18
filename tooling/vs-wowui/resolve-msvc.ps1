#Requires -Version 5.1
param([string[]]$Installations, [string]$KitsRoot, [string]$TargetArch)

$ErrorActionPreference = 'Stop'
function Get-Versions([string]$Root) {
    Get-ChildItem -LiteralPath $Root -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+(\.\d+){1,3}$' } |
        Sort-Object { [version]$_.Name } -Descending
}

$hostArch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
# A newer toolset may contain only compiler binaries, without the target CRT.
$tools = foreach ($vs in $Installations) {
    foreach ($vc in Get-Versions "$vs\VC\Tools\MSVC") {
        $bin = "$vc\bin\Host$hostArch\$TargetArch"
        if ((Test-Path "$bin\cl.exe") -and (Test-Path "$bin\link.exe") -and
            (Test-Path "$bin\lib.exe") -and (Test-Path "$vc\lib\$TargetArch\libcmt.lib")) {
            $vc.FullName
            break
        }
    }
}
$vc = $tools | Select-Object -First 1
if (-not $vc) { throw "No complete MSVC $TargetArch toolset found (compiler, linker and CRT required)." }

foreach ($sdk in Get-Versions "$KitsRoot\Lib") {
    if ((Test-Path "$sdk\um\$TargetArch\kernel32.lib") -and (Test-Path "$sdk\ucrt\$TargetArch\ucrt.lib")) {
        $inc = "$KitsRoot\Include\$($sdk.Name)"
        return @{
            Bin = "$vc\bin\Host$hostArch\$TargetArch"
            Lib = "$vc\lib\$TargetArch;$sdk\um\$TargetArch;$sdk\ucrt\$TargetArch"
            Include = "$vc\include;$inc\ucrt;$inc\shared;$inc\um"
        }
    }
}
throw "Windows SDK with $TargetArch UM and UCRT libraries not found."
