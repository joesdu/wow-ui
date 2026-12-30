#Requires -Version 5.1
<#
.SYNOPSIS
    Automated Native AOT deployable size and cold-start latency budget gate for WowUI (M10-03).

.DESCRIPTION
    Reads target definitions and ceilings from build/aot-budgets.json, publishes each Native AOT
    executable with -warnaserror (enforcing 0 IL2xxx/IL3xxx warnings), checks deployable footprint
    (exe + additionalDeployFiles such as impeller.dll) against maxDeployableMb, runs headless smoke
    checks where configured, and measures multi-run median cold-start latency against
    maxColdStartMedianMs:
      - GpuTimeToFirstFrame: parses TimeToFirstFrame=<N>ms and checks gpuExpectedPattern (skipped
        when -SkipGpu is specified for headless CI runners).
      - LspStdioInitialize: measures framed JSON-RPC initialize round-trip latency over stdio
        (runs even when -SkipGpu is specified).

    Exit code: 0 when all targets pass publish, size, headless, and cold-start checks; 1 otherwise.
    This file is intentionally ASCII-only for Windows PowerShell 5.1 compatibility.

.PARAMETER BudgetFile
    Path to the JSON budget manifest (default: build/aot-budgets.json).

.PARAMETER SkipGpu
    Skip Vulkan GPU TimeToFirstFrame measurements for requiresGpu targets (still runs AOT publish,
    deployable size checks, headless checks, and wowui-lsp stdio cold-start latency checks).

.PARAMETER NoPublish
    Reuse previously published binaries under OutputRoot instead of invoking dotnet publish.

.PARAMETER ProbeFail
    Negative gate self-test mode: overrides effective size and startup ceilings to intentionally
    impossible values (0.01 MB / 0.1 ms) to verify over-budget enforcement exits with code 1.

.PARAMETER Runs
    Override the number of measured startup launches per target (0 uses startupMeasuredRuns from JSON).

.PARAMETER WarmupRuns
    Override the number of unmeasured warmup launches per target (-1 uses startupWarmupRuns from JSON).

.PARAMETER Target
    Optional single target id filter (e.g. demo-desktop, demo-gallery, demo-hotreload, wowui-lsp).

.PARAMETER OptimizationPreference
    Optional Native AOT OptimizationPreference override (Speed or Size).

.PARAMETER OutputRoot
    Root directory for published AOT binaries (default: artifacts/aot-budget).

.EXAMPLE
    .\build\check-aot-budget.ps1

.EXAMPLE
    .\build\check-aot-budget.ps1 -SkipGpu

.EXAMPLE
    .\build\check-aot-budget.ps1 -NoPublish -ProbeFail
#>
[CmdletBinding()]
param(
    [string]$BudgetFile = 'build/aot-budgets.json',
    [switch]$SkipGpu,
    [switch]$NoPublish,
    [switch]$ProbeFail,
    [ValidateRange(0, 50)]
    [int]$Runs = 0,
    [ValidateRange(-1, 10)]
    [int]$WarmupRuns = -1,
    [string]$Target = '',
    [ValidateSet('', 'Speed', 'Size')]
    [string]$OptimizationPreference = '',
    [string]$OutputRoot = 'artifacts/aot-budget'
)

$ErrorActionPreference = 'Continue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$invariant = [System.Globalization.CultureInfo]::InvariantCulture
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Resolve-RepoPath {
    param([string]$PathValue)
    if ([System.IO.Path]::IsPathRooted($PathValue)) {
        return [System.IO.Path]::GetFullPath($PathValue)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $repoRoot $PathValue))
}

function Invoke-Native {
    param([string]$File, [string[]]$Arguments)
    try {
        $output = & $File @Arguments 2>&1 | ForEach-Object { "$_" }
        return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
    }
    catch {
        return [pscustomobject]@{ ExitCode = -1; Output = @($_.Exception.Message) }
    }
}

function Write-Tail {
    param([string[]]$Lines, [int]$Count = 30)
    if (-not $Lines -or $Lines.Length -eq 0) { return }
    Write-Host '    ---- last output lines ----' -ForegroundColor DarkGray
    $Lines | Select-Object -Last $Count | ForEach-Object { Write-Host "    $_" -ForegroundColor DarkGray }
}

function Get-Median {
    param([double[]]$Values)
    if (-not $Values -or $Values.Length -eq 0) {
        throw 'Cannot compute median of an empty sample list.'
    }
    $sorted = @($Values | Sort-Object)
    $count = $sorted.Length
    if (($count % 2) -eq 1) {
        return [double]$sorted[[int](($count - 1) / 2)]
    }
    $mid = [int]($count / 2)
    return ([double]$sorted[$mid - 1] + [double]$sorted[$mid]) / 2.0
}

function Test-MsvcAvailable {
    if ($env:OS -ne 'Windows_NT') {
        throw 'Native AOT win-x64 publish requires Windows.'
    }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path $vswhere) {
        $vcTools = & $vswhere -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        if ($vcTools) { return $true }
    }
    if (Get-Command 'link.exe' -ErrorAction SilentlyContinue) {
        return $true
    }
    return $false
}

function Read-ExactBytesWithTimeout {
    param(
        [System.IO.Stream]$Stream,
        [int]$Count,
        [int]$TimeoutMs
    )
    $buffer = New-Object byte[] $Count
    $offset = 0
    $deadline = [System.Diagnostics.Stopwatch]::StartNew()
    while ($offset -lt $Count) {
        $remaining = $TimeoutMs - [int]$deadline.ElapsedMilliseconds
        if ($remaining -le 0) {
            throw "Timed out after $TimeoutMs ms reading LSP response body."
        }
        $task = $Stream.ReadAsync($buffer, $offset, $Count - $offset)
        if (-not $task.Wait($remaining)) {
            throw "Timed out after $TimeoutMs ms reading LSP response body."
        }
        $read = $task.Result
        if ($read -le 0) {
            throw 'Unexpected EOF reading LSP response body.'
        }
        $offset += $read
    }
    return $buffer
}

function Read-LspHeaderWithTimeout {
    param(
        [System.IO.Stream]$Stream,
        [int]$TimeoutMs,
        [int]$MaxHeaderBytes = 16384
    )
    $headerBytes = New-Object System.Collections.Generic.List[byte]
    $single = New-Object byte[] 1
    $deadline = [System.Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $remaining = $TimeoutMs - [int]$deadline.ElapsedMilliseconds
        if ($remaining -le 0) {
            throw "Timed out after $TimeoutMs ms reading LSP response headers."
        }
        $task = $Stream.ReadAsync($single, 0, 1)
        if (-not $task.Wait($remaining)) {
            throw "Timed out after $TimeoutMs ms reading LSP response headers."
        }
        if ($task.Result -le 0) {
            throw 'Unexpected EOF reading LSP response headers.'
        }
        $headerBytes.Add($single[0])
        if ($headerBytes.Count -gt $MaxHeaderBytes) {
            throw "LSP header exceeded $MaxHeaderBytes bytes."
        }
        $c = $headerBytes.Count
        if ($c -ge 4 -and $headerBytes[$c - 4] -eq 13 -and $headerBytes[$c - 3] -eq 10 -and $headerBytes[$c - 2] -eq 13 -and $headerBytes[$c - 1] -eq 10) {
            break
        }
    }
    return $utf8NoBom.GetString($headerBytes.ToArray())
}

function New-LspFrame {
    param([string]$JsonPayload)
    $bodyBytes = $utf8NoBom.GetBytes($JsonPayload)
    $headerBytes = $utf8NoBom.GetBytes("Content-Length: $($bodyBytes.Length)`r`n`r`n")
    $combined = New-Object byte[] ($headerBytes.Length + $bodyBytes.Length)
    [System.Buffer]::BlockCopy($headerBytes, 0, $combined, 0, $headerBytes.Length)
    [System.Buffer]::BlockCopy($bodyBytes, 0, $combined, $headerBytes.Length, $bodyBytes.Length)
    return $combined
}

function Measure-LspInitializeOnce {
    param(
        [string]$ExeFullPath,
        [string[]]$StartupArgs,
        [int]$TimeoutMs = 10000
    )
    $initFrame = New-LspFrame '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"processId":null,"rootUri":null,"capabilities":{}}}'
    $shutdownFrame = New-LspFrame '{"jsonrpc":"2.0","id":2,"method":"shutdown","params":null}'
    $exitFrame = New-LspFrame '{"jsonrpc":"2.0","method":"exit","params":null}'

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExeFullPath
    $psi.Arguments = ($StartupArgs -join ' ')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true

    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) {
        throw "Failed to launch LSP executable: $ExeFullPath"
    }
    try {
        $stderrTask = $proc.StandardError.ReadToEndAsync()
        $stdin = $proc.StandardInput.BaseStream
        $stdout = $proc.StandardOutput.BaseStream

        $stdin.Write($initFrame, 0, $initFrame.Length)
        $stdin.Flush()

        $headerText = Read-LspHeaderWithTimeout -Stream $stdout -TimeoutMs $TimeoutMs
        $lenMatch = [regex]::Match($headerText, 'Content-Length:\s*(\d+)', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
        if (-not $lenMatch.Success) {
            throw "LSP response missing Content-Length header: $headerText"
        }
        $contentLength = [int]::Parse($lenMatch.Groups[1].Value, $invariant)
        if ($contentLength -le 0 -or $contentLength -gt 16777216) {
            throw "Unexpected LSP Content-Length: $contentLength"
        }

        $respBytes = Read-ExactBytesWithTimeout -Stream $stdout -Count $contentLength -TimeoutMs $TimeoutMs
        $sw.Stop()

        $respJson = $utf8NoBom.GetString($respBytes)
        if ($respJson -notmatch '"capabilities"') {
            throw "LSP initialize response missing capabilities field: $respJson"
        }

        $stdin.Write($shutdownFrame, 0, $shutdownFrame.Length)
        $stdin.Write($exitFrame, 0, $exitFrame.Length)
        $stdin.Flush()
        $stdin.Close()

        if (-not $proc.WaitForExit(5000)) {
            $proc.Kill()
            throw 'LSP process did not exit cleanly after shutdown/exit.'
        }
        if ($proc.ExitCode -ne 0) {
            $errText = if ($stderrTask.Wait(500)) { $stderrTask.Result } else { '' }
            throw "LSP process exited with code $($proc.ExitCode). Stderr: $errText"
        }

        return [math]::Round($sw.Elapsed.TotalMilliseconds, 2)
    }
    finally {
        if (-not $proc.HasExited) {
            try { $proc.Kill() } catch {}
        }
        $proc.Dispose()
    }
}

function Measure-GpuStartupOnce {
    param(
        [string]$ExeFullPath,
        [string[]]$StartupArgs,
        [string]$ExpectedPattern
    )
    $run = Invoke-Native -File $ExeFullPath -Arguments $StartupArgs
    if ($run.ExitCode -ne 0) {
        Write-Tail -Lines $run.Output
        throw "GPU smoke exited with code $($run.ExitCode)."
    }
    $text = $run.Output -join "`n"
    if ($ExpectedPattern -and ($text -notmatch $ExpectedPattern)) {
        Write-Tail -Lines $run.Output
        throw "GPU smoke output missing expected pattern '$ExpectedPattern'."
    }
    $ttffMatch = [regex]::Match($text, 'TimeToFirstFrame=(\d+(?:\.\d+)?)ms')
    if (-not $ttffMatch.Success) {
        Write-Tail -Lines $run.Output
        throw 'GPU smoke output missing TimeToFirstFrame=<N>ms marker.'
    }
    return [double]::Parse($ttffMatch.Groups[1].Value, $invariant)
}

$budgetPath = Resolve-RepoPath $BudgetFile
if (-not (Test-Path $budgetPath)) {
    Write-Host "ERROR: Budget file not found: $budgetPath" -ForegroundColor Red
    exit 1
}

$config = Get-Content -Path $budgetPath -Raw -Encoding UTF8 | ConvertFrom-Json
if ($config.schemaVersion -ne 1) {
    Write-Host "ERROR: Unsupported schemaVersion '$($config.schemaVersion)' in $budgetPath" -ForegroundColor Red
    exit 1
}

$rid = [string]$config.runtimeIdentifier
$effectiveWarmup = if ($WarmupRuns -ge 0) { $WarmupRuns } else { [int]$config.startupWarmupRuns }
$effectiveRuns = if ($Runs -gt 0) { $Runs } else { [int]$config.startupMeasuredRuns }
$outputBase = Resolve-RepoPath $OutputRoot

$selectedTargets = @($config.targets)
if ($Target) {
    $selectedTargets = @($selectedTargets | Where-Object { $_.id -eq $Target })
    if ($selectedTargets.Length -eq 0) {
        Write-Host "ERROR: Unknown target '$Target' in $budgetPath" -ForegroundColor Red
        exit 1
    }
}

if (-not $NoPublish) {
    if (-not (Test-MsvcAvailable)) {
        Write-Host 'ERROR: MSVC C++ build tools not found (required for Native AOT publish).' -ForegroundColor Red
        exit 1
    }
}

Write-Host ("WowUI AOT Budget Gate | repo: {0} | rid: {1} | skipGpu: {2} | noPublish: {3} | probeFail: {4} | runs: {5} (+{6} warmup)" -f `
    $repoRoot, $rid, [bool]$SkipGpu, [bool]$NoPublish, [bool]$ProbeFail, $effectiveRuns, $effectiveWarmup) -ForegroundColor Cyan

if ($ProbeFail) {
    Write-Host '[ProbeFail] Overriding effective ceilings to 0.01 MB / 0.1 ms to verify over-budget gate failure.' -ForegroundColor Yellow
}

$summaryRows = New-Object System.Collections.Generic.List[object]
$anyFailed = $false

Push-Location $repoRoot
try {
    foreach ($t in $selectedTargets) {
        $id = [string]$t.id
        $project = [string]$t.project
        $exeName = [string]$t.executable
        $extraFiles = @($t.additionalDeployFiles | Where-Object { $_ })
        $requiresGpu = [bool]$t.requiresGpu
        $startupKind = [string]$t.startupKind
        $startupArgs = @($t.startupArgs | Where-Object { $_ })
        $gpuPattern = [string]$t.gpuExpectedPattern
        $headlessArgs = @($t.headlessArgs | Where-Object { $_ })
        $headlessPattern = [string]$t.headlessExpectedPattern

        $maxDeployableMb = if ($ProbeFail) { 0.01 } else { [double]$t.maxDeployableMb }
        $maxColdStartMs = if ($ProbeFail) { 0.1 } else { [double]$t.maxColdStartMedianMs }

        $outDir = Join-Path (Join-Path $outputBase $id) $rid
        $exePath = Join-Path $outDir $exeName

        Write-Host ''
        Write-Host "==> [$id] $project" -ForegroundColor Cyan

        $targetFailed = $false
        $publishStatus = 'REUSED'
        $sizeStatus = 'SKIP'
        $headlessStatus = 'N/A'
        $startupStatus = 'SKIP'
        $exeMb = 0.0
        $deployMb = 0.0
        $startupMedianMs = $null
        $detailNotes = New-Object System.Collections.Generic.List[string]

        # 1. Native AOT Publish (unless -NoPublish)
        if (-not $NoPublish) {
            if (Test-Path $outDir) {
                Remove-Item -Recurse -Force $outDir
            }
            $pubArgs = @('publish', $project, '-c', 'Release', '-r', $rid, '-o', $outDir, '-warnaserror', '-nologo', '-v', 'q')
            if ($OptimizationPreference) {
                $pubArgs += "-p:OptimizationPreference=$OptimizationPreference"
            }
            $pubSw = [System.Diagnostics.Stopwatch]::StartNew()
            $pubRun = Invoke-Native -File 'dotnet' -Arguments $pubArgs
            $pubSw.Stop()

            $pubText = $pubRun.Output -join "`n"
            $ilWarn = [regex]::IsMatch($pubText, '\bIL[23]\d{3}\b')
            if ($pubRun.ExitCode -ne 0 -or $ilWarn) {
                $publishStatus = 'FAIL'
                $targetFailed = $true
                $detailNotes.Add("publish failed (exit=$($pubRun.ExitCode), ilWarn=$ilWarn)")
                Write-Tail -Lines $pubRun.Output
            }
            else {
                $publishStatus = ('PASS ({0:F1}s, 0 IL warn)' -f $pubSw.Elapsed.TotalSeconds)
                Write-Host "    Publish  : $publishStatus" -ForegroundColor Green
            }
        }
        else {
            Write-Host "    Publish  : REUSED ($outDir)" -ForegroundColor DarkCyan
        }

        # 2. Deployable Size Budget Check
        if (-not $targetFailed) {
            if (-not (Test-Path $exePath)) {
                $sizeStatus = 'MISSING'
                $targetFailed = $true
                $detailNotes.Add("missing executable $exePath")
                Write-Host "    Size     : FAIL - missing $exePath" -ForegroundColor Red
            }
            else {
                $exeBytes = (Get-Item $exePath).Length
                $extraBytes = 0L
                $missingExtra = $false
                foreach ($extra in $extraFiles) {
                    $extraPath = Join-Path $outDir $extra
                    if (-not (Test-Path $extraPath)) {
                        $missingExtra = $true
                        $detailNotes.Add("missing deploy file $extra")
                        Write-Host "    Size     : FAIL - missing $extraPath" -ForegroundColor Red
                    }
                    else {
                        $extraBytes += (Get-Item $extraPath).Length
                    }
                }

                if ($missingExtra) {
                    $sizeStatus = 'MISSING'
                    $targetFailed = $true
                }
                else {
                    $exeMb = $exeBytes / 1MB
                    $deployMb = ($exeBytes + $extraBytes) / 1MB
                    if ($deployMb -gt $maxDeployableMb) {
                        $sizeStatus = 'OVER_BUDGET'
                        $targetFailed = $true
                        $detailNotes.Add(('deployable {0:F2} MB > budget {1:F2} MB' -f $deployMb, $maxDeployableMb))
                        Write-Host ('    Size     : FAIL - deployable {0:F2} MB (exe {1:F2} MB) > budget {2:F2} MB' -f $deployMb, $exeMb, $maxDeployableMb) -ForegroundColor Red
                    }
                    else {
                        $sizeStatus = 'PASS'
                        $marginMb = $maxDeployableMb - $deployMb
                        Write-Host ('    Size     : PASS - deployable {0:F2} MB (exe {1:F2} MB) <= budget {2:F2} MB (headroom {3:F2} MB)' -f $deployMb, $exeMb, $maxDeployableMb, $marginMb) -ForegroundColor Green
                    }
                }
            }
        }

        # 3. Headless Smoke Check (when configured; always runs even with -SkipGpu)
        if ($publishStatus -ne 'FAIL' -and (Test-Path $exePath) -and $headlessArgs.Length -gt 0) {
            $hlRun = Invoke-Native -File $exePath -Arguments $headlessArgs
            $hlText = $hlRun.Output -join "`n"
            $hlOk = ($hlRun.ExitCode -eq 0) -and ((-not $headlessPattern) -or ($hlText -match $headlessPattern))
            if ($hlOk) {
                $headlessStatus = 'PASS'
                Write-Host '    Headless : PASS' -ForegroundColor Green
            }
            else {
                $headlessStatus = 'FAIL'
                $targetFailed = $true
                $detailNotes.Add("headless check failed (exit=$($hlRun.ExitCode))")
                Write-Host "    Headless : FAIL (exit=$($hlRun.ExitCode))" -ForegroundColor Red
                Write-Tail -Lines $hlRun.Output
            }
        }

        # 4. Cold-Start Median Latency Budget Check
        if ($publishStatus -ne 'FAIL' -and (Test-Path $exePath)) {
            if ($requiresGpu -and $SkipGpu) {
                $startupStatus = 'SKIP_GPU'
                Write-Host '    Startup  : SKIP (-SkipGpu enabled)' -ForegroundColor Yellow
            }
            else {
                try {
                    for ($w = 0; $w -lt $effectiveWarmup; $w++) {
                        if ($startupKind -eq 'GpuTimeToFirstFrame') {
                            $null = Measure-GpuStartupOnce -ExeFullPath $exePath -StartupArgs $startupArgs -ExpectedPattern $gpuPattern
                        }
                        elseif ($startupKind -eq 'LspStdioInitialize') {
                            $null = Measure-LspInitializeOnce -ExeFullPath $exePath -StartupArgs $startupArgs
                        }
                        else {
                            throw "Unsupported startupKind '$startupKind'."
                        }
                    }

                    $samples = New-Object System.Collections.Generic.List[double]
                    for ($r = 0; $r -lt $effectiveRuns; $r++) {
                        if ($startupKind -eq 'GpuTimeToFirstFrame') {
                            $samples.Add((Measure-GpuStartupOnce -ExeFullPath $exePath -StartupArgs $startupArgs -ExpectedPattern $gpuPattern))
                        }
                        elseif ($startupKind -eq 'LspStdioInitialize') {
                            $samples.Add((Measure-LspInitializeOnce -ExeFullPath $exePath -StartupArgs $startupArgs))
                        }
                    }

                    $arr = $samples.ToArray()
                    $startupMedianMs = Get-Median -Values $arr
                    $minMs = ($arr | Measure-Object -Minimum).Minimum
                    $maxMs = ($arr | Measure-Object -Maximum).Maximum
                    $sampleList = ($arr | ForEach-Object { $_.ToString('F1', $invariant) }) -join ', '

                    if ($startupMedianMs -gt $maxColdStartMs) {
                        $startupStatus = 'OVER_BUDGET'
                        $targetFailed = $true
                        $detailNotes.Add(('startup median {0:F1} ms > budget {1:F1} ms' -f $startupMedianMs, $maxColdStartMs))
                        Write-Host ('    Startup  : FAIL - median {0:F1} ms (min {1:F1}, max {2:F1}, [{3}]) > budget {4:F1} ms' -f `
                            $startupMedianMs, $minMs, $maxMs, $sampleList, $maxColdStartMs) -ForegroundColor Red
                    }
                    else {
                        $startupStatus = 'PASS'
                        Write-Host ('    Startup  : PASS - median {0:F1} ms (min {1:F1}, max {2:F1}, [{3}]) <= budget {4:F1} ms' -f `
                            $startupMedianMs, $minMs, $maxMs, $sampleList, $maxColdStartMs) -ForegroundColor Green
                    }
                }
                catch {
                    $startupStatus = 'ERROR'
                    $targetFailed = $true
                    $detailNotes.Add($_.Exception.Message)
                    Write-Host "    Startup  : FAIL - $($_.Exception.Message)" -ForegroundColor Red
                }
            }
        }

        if ($targetFailed) {
            $anyFailed = $true
        }

        $summaryRows.Add([pscustomobject]@{
            Target      = $id
            ExeMB       = $exeMb.ToString('F2', $invariant)
            DeployMB    = $deployMb.ToString('F2', $invariant)
            SizeBudget  = $maxDeployableMb.ToString('F2', $invariant)
            Size        = $sizeStatus
            Headless    = $headlessStatus
            StartupMs   = if ($null -ne $startupMedianMs) { $startupMedianMs.ToString('F1', $invariant) } else { '-' }
            StartBudget = $maxColdStartMs.ToString('F1', $invariant)
            Startup     = $startupStatus
            Overall     = if ($targetFailed) { 'FAIL' } else { 'PASS' }
        })
    }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host '==== Native AOT Budget Summary ====' -ForegroundColor Cyan
$summaryRows | Format-Table -AutoSize | Out-String -Width 220 | Write-Host

if ($ProbeFail -and -not $anyFailed) {
    Write-Host 'AOT BUDGET GATE FAILED (ProbeFail did not trigger an over-budget failure as expected!)' -ForegroundColor Red
    exit 1
}

if ($anyFailed) {
    Write-Host 'AOT BUDGET GATE FAILED' -ForegroundColor Red
    exit 1
}

Write-Host 'AOT BUDGET GATE PASSED' -ForegroundColor Green
exit 0
