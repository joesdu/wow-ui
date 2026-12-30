#Requires -Version 5.1
<#
.SYNOPSIS
    One-shot local verification for WowUI (see AGENTS.md section 3).

.DESCRIPTION
    Runs, in order, stopping at the first failure:
      1. Build      - full rebuild of WowUI.slnx (--no-incremental) with warnings treated as errors.
                      A full rebuild is required: incremental builds do not re-report warnings of
                      up-to-date projects, so "0 warnings" would not be trustworthy.
      2. Test       - all unit tests (no GPU required).
      3. Headless   - desktop demo in headless mode.
      4. GPU        - (optional, -Gpu) live Win32 + NImpeller Vulkan smoke test.
      5. AOT        - (optional, -Aot) Native AOT publish (warnings as errors) + smoke test of the AOT binary.

    Exit code: 0 when every executed step passes, 1 otherwise.
    This file is intentionally ASCII-only: Windows PowerShell 5.1 reads BOM-less scripts using the
    system ANSI code page.

.PARAMETER Gpu
    Also run the GPU smoke test (requires Windows + Vulkan).

.PARAMETER Aot
    Also publish with Native AOT and smoke-test the result (requires Windows + MSVC C++ build tools).

.PARAMETER Frames
    Number of frames rendered by the smoke tests. Default 45.

.PARAMETER Screenshot
    Optional .bmp path; the GPU smoke test saves its last frame there for visual review.

.PARAMETER Configuration
    Build configuration for build/test/headless/GPU steps. Default Debug. AOT always uses Release.

.EXAMPLE
    .\build\verify.ps1

.EXAMPLE
    .\build\verify.ps1 -Gpu -Aot -Screenshot artifacts\verify\gpu.bmp
#>
[CmdletBinding()]
param(
    [switch]$Gpu,
    [switch]$Aot,
    [ValidateRange(3, 10000)]
    [int]$Frames = 45,
    [string]$Screenshot,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

# Native tools write to stderr; with 'Stop' Windows PowerShell 5.1 would turn that into terminating errors.
# Every step checks exit codes explicitly instead.
$ErrorActionPreference = 'Continue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$demoProject = 'samples/WowUI.Demo.Desktop'
$aotOutput = Join-Path $repoRoot 'artifacts/aot/win-x64'
$results = New-Object System.Collections.Generic.List[object]

function Invoke-Native {
    param([string]$File, [string[]]$Arguments)
    $output = & $File @Arguments 2>&1 | ForEach-Object { "$_" }
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
}

function Write-Tail {
    param([string[]]$Lines, [int]$Count = 40)
    Write-Host '    ---- last output lines ----' -ForegroundColor DarkGray
    $Lines | Select-Object -Last $Count | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
}

function New-StepResult {
    param([bool]$Ok, [string]$Detail, [string[]]$Output)
    if (-not $Ok -and $Output) { Write-Tail -Lines $Output }
    return [pscustomobject]@{ Ok = $Ok; Detail = $Detail }
}

function Test-SmokeOutput {
    param($Run, [int]$ExpectedFrames)
    $text = $Run.Output -join "`n"
    $presented = [regex]::Match($text, 'GpuPresentedFrames=(\d+)/(\d+)')
    $startup = [regex]::Match($text, 'TimeToFirstFrame=(\d+)ms')
    if ($Run.ExitCode -ne 0) {
        return New-StepResult $false "exit code $($Run.ExitCode)" $Run.Output
    }
    if (-not $presented.Success) {
        return New-StepResult $false 'no GpuPresentedFrames marker in output' $Run.Output
    }
    $shown = [int]$presented.Groups[1].Value
    $rendered = [int]$presented.Groups[2].Value
    if ($shown -ne $ExpectedFrames -or $rendered -ne $ExpectedFrames) {
        return New-StepResult $false "presented $shown/$rendered, expected $ExpectedFrames/$ExpectedFrames" $Run.Output
    }
    $detail = "presented $shown/$rendered"
    if ($startup.Success) { $detail += ", first frame $($startup.Groups[1].Value) ms" }
    return New-StepResult $true $detail $null
}

function Assert-Windows {
    param([string]$Step)
    if ($env:OS -ne 'Windows_NT') { throw "$Step step requires Windows." }
}

$steps = New-Object System.Collections.Generic.List[object]

$steps.Add(@{ Name = 'Build'; Action = {
    $run = Invoke-Native 'dotnet' @('build', 'WowUI.slnx', '-c', $Configuration, '--no-incremental', '-warnaserror', '-nologo', '-v', 'q', '-p:EnableAndroidTarget=false')
    if ($run.ExitCode -ne 0) { return New-StepResult $false "dotnet build failed (exit $($run.ExitCode))" $run.Output }
    return New-StepResult $true "full rebuild, 0 warnings, 0 errors ($Configuration)" $null
} })

$steps.Add(@{ Name = 'Test'; Action = {
    $run = Invoke-Native 'dotnet' @('test', 'WowUI.slnx', '-c', $Configuration, '--no-build', '--no-restore', '-nologo', '-v', 'q', '-p:EnableAndroidTarget=false')
    $summary = ($run.Output | Where-Object { $_ -match 'WowUI\.Tests\.dll' } | Select-Object -Last 1)
    if ($run.ExitCode -ne 0) { return New-StepResult $false "dotnet test failed (exit $($run.ExitCode))" $run.Output }
    if (-not $summary) { $summary = 'tests passed' }
    return New-StepResult $true ($summary.Trim()) $null
} })

$steps.Add(@{ Name = 'Headless'; Action = {
    $run = Invoke-Native 'dotnet' @('run', '--project', $demoProject, '-c', $Configuration, '--no-build', '--', '--headless')
    if ($run.ExitCode -ne 0) { return New-StepResult $false "exit code $($run.ExitCode)" $run.Output }
    if (-not (($run.Output -join "`n") -match '\[Headless Frame #1\]')) {
        return New-StepResult $false 'missing [Headless Frame #1] marker' $run.Output
    }
    return New-StepResult $true 'headless frame rendered' $null
} })

if ($Gpu) {
    $steps.Add(@{ Name = 'GPU smoke'; Action = {
        Assert-Windows 'GPU'
        $runArgs = @('run', '--project', $demoProject, '-c', $Configuration, '--no-build', '--', '--smoke-test', "$Frames")
        if ($Screenshot) {
            $shotPath = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $Screenshot))
            $runArgs += @('--screenshot', $shotPath)
        }
        $run = Invoke-Native 'dotnet' $runArgs
        $result = Test-SmokeOutput $run $Frames
        if ($result.Ok -and $Screenshot) {
            if (Test-Path $shotPath) { $result.Detail += ", screenshot $shotPath" }
            else { return New-StepResult $false "screenshot not written to $shotPath" $run.Output }
        }
        return $result
    } })
}

if ($Aot) {
    $steps.Add(@{ Name = 'AOT publish'; Action = {
        Assert-Windows 'AOT'
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $vcTools = $null
        if (Test-Path $vswhere) {
            $vcTools = & $vswhere -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        }
        if (-not $vcTools -and -not (Get-Command 'link.exe' -ErrorAction SilentlyContinue)) {
            return New-StepResult $false 'MSVC C++ build tools not found (install Visual Studio Build Tools with the C++ desktop workload)' $null
        }
        $run = Invoke-Native 'dotnet' @('publish', $demoProject, '-c', 'Release', '-r', 'win-x64', '-o', $aotOutput, '-warnaserror', '-nologo', '-v', 'q')
        if ($run.ExitCode -ne 0) { return New-StepResult $false "dotnet publish failed (exit $($run.ExitCode))" $run.Output }
        $exe = Join-Path $aotOutput 'WowUI.Demo.Desktop.exe'
        $nativeLib = Join-Path $aotOutput 'impeller.dll'
        if (-not (Test-Path $exe) -or -not (Test-Path $nativeLib)) {
            return New-StepResult $false 'AOT output is missing WowUI.Demo.Desktop.exe or impeller.dll' $run.Output
        }
        $sizeMb = ((Get-Item $exe).Length + (Get-Item $nativeLib).Length) / 1MB
        return New-StepResult $true ('0 IL warnings, deployable {0:N1} MB (exe + impeller.dll)' -f $sizeMb) $null
    } })

    $steps.Add(@{ Name = 'AOT smoke'; Action = {
        $run = Invoke-Native (Join-Path $aotOutput 'WowUI.Demo.Desktop.exe') @('--smoke-test', "$Frames")
        return Test-SmokeOutput $run $Frames
    } })
}

Push-Location $repoRoot
$failed = $false
try {
    Write-Host "WowUI verify | repo: $repoRoot | configuration: $Configuration | gpu: $([bool]$Gpu) | aot: $([bool]$Aot)" -ForegroundColor Cyan
    Write-Host ("dotnet SDK " + (& dotnet --version))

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
    Write-Host 'VERIFY FAILED' -ForegroundColor Red
    exit 1
}

Write-Host 'VERIFY PASSED' -ForegroundColor Green
exit 0
