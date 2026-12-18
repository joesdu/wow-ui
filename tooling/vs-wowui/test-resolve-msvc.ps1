#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$resolve = Join-Path $PSScriptRoot 'resolve-msvc.ps1'
$hostArch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
try {
    $vc = "$root\VS Insiders\VC\Tools\MSVC"
    foreach ($version in '14.44','14.52') {
        foreach ($exe in 'cl','link','lib') {
            New-Item "$vc\$version\bin\Host$hostArch\x64\$exe.exe" -ItemType File -Force | Out-Null
        }
    }
    New-Item "$vc\14.44\lib\x64\libcmt.lib" -ItemType File -Force | Out-Null
    $sdk = "$root\Lib\10.0.12345.0"
    New-Item "$sdk\um\x64\kernel32.lib" -ItemType File -Force | Out-Null
    try {
        & $resolve "$root\VS Insiders" $root x64
        throw 'Accepted SDK without UCRT.'
    } catch { if ($_.Exception.Message -notlike 'Windows SDK*') { throw } }
    New-Item "$sdk\ucrt\x64\ucrt.lib" -ItemType File -Force | Out-Null
    $tools = & $resolve "$root\VS Insiders" $root x64
    if ($tools.Bin -ne "$vc\14.44\bin\Host$hostArch\x64") { throw 'Expected complete v143 toolset.' }
    Write-Host 'PASS: component-only MSVC and incomplete SDK detection'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
