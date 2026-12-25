<#
.SYNOPSIS
  ST-4W: a test stall and a test throw in the running app each leave exactly one log line, and the app keeps running.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (fake piano) with PIANOCOACH_FAULT_TEST=1 and scratch data folders
  (MainWindow.Faults.cs): after the first frame it holds the UI thread 300 ms, then throws from a UI callback. The log
  must have one "UI thread stalled" line of at least 250 ms for the test stall, one "Unhandled" error with the
  test exception and its stack, "Fault test: still running" after it, and the app must still be running.
.EXAMPLE
  pwsh apps/windows/tests/ui/FaultCaptureE2E.ps1 -App out/PianoCoach/PianoCoach.exe
#>
param(
    [Parameter(Mandatory)][string]$App,
    [string]$Logs
)
$ErrorActionPreference = 'Stop'

$work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-fault-$PID"
$start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $App).Path)
$start.UseShellExecute = $false
$start.WorkingDirectory = Split-Path $start.FileName
$start.Environment['PIANOCOACH_FAKE_PIANO'] = '1'
$start.Environment['PIANOCOACH_LANG'] = 'en'
$start.Environment['PIANOCOACH_FAULT_TEST'] = '1'
foreach ($dir in 'DATA', 'HISTORY', 'SCORES') {
    $path = Join-Path $work $dir.ToLowerInvariant()
    New-Item -ItemType Directory -Force $path | Out-Null
    $start.Environment["PIANOCOACH_${dir}_DIR"] = $path
}
foreach ($key in @('PIANOCOACH_SLOW_LOAD', 'PIANOCOACH_THEME', 'PIANOCOACH_PERF_RUN', 'PIANOCOACH_SOAK_RUN')) { [void]$start.Environment.Remove($key) }

function Get-Log {
    $file = Get-ChildItem (Join-Path $work 'history') -Recurse -Filter 'app-*.log' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if ($file) { @(Get-Content $file.FullName) } else { @() }
}

$proc = [Diagnostics.Process]::Start($start)
try {
    $until = (Get-Date).AddMinutes(3)
    while (-not ((Get-Log) -match 'Fault test: still running')) {
        if ($proc.HasExited) { throw "The app exited ($($proc.ExitCode)) after the test fault; log:`n$((Get-Log) -join "`n")" }
        if ((Get-Date) -gt $until) { throw "Timed out waiting for 'Fault test: still running'; log:`n$((Get-Log) -join "`n")" }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 1
    if ($proc.HasExited) { throw "The app closed after the test fault (exit $($proc.ExitCode))" }
}
finally {
    if (-not $proc.HasExited) { $proc.Kill($true); $proc.WaitForExit(10000) | Out-Null }
    if ($Logs) {
        New-Item -ItemType Directory -Force $Logs | Out-Null
        Get-ChildItem (Join-Path $work 'history') -Recurse -Filter 'app-*.log' -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item $_.FullName (Join-Path $Logs "fault-$($_.Name)") }
    }
}

$log = Get-Log
# The test stall is the first stall line after "stall ended" (the monitor's probe runs right after the stalled
# callback); no other stall line may sit between the stall's start and it (one line per stall).
$began = [Array]::FindIndex($log, [Predicate[string]] { $args[0] -match 'Fault test: stall$' })
$ended = [Array]::FindIndex($log, [Predicate[string]] { $args[0] -match 'Fault test: stall ended' })
$line = if ($ended -ge 0) { $log[($ended + 1)..($log.Count - 1)] | Where-Object { $_ -match 'UI thread stalled' } | Select-Object -First 1 }
$between = if ($began -ge 0 -and $ended -gt $began) { @($log[$began..$ended] | Where-Object { $_ -match 'UI thread stalled' }) } else { @() }
$stalls = @(if ($line -match 'UI thread stalled (\d+) ms' -and [int]$Matches[1] -ge 250 -and $between.Count -eq 0) { $line })
$throws = @($log | Where-Object { $_ -match 'ERROR .*Unhandled: System\.InvalidOperationException: Fault test throw' })
$stack = ($log -join "`n") -match 'Fault test throw[\s\S]*?at PianoCoach\.App\.MainWindow'
$problems = @(
    if ($stalls.Count -ne 1) { "expected one stall line of >= 250 ms after the test stall, found $($stalls.Count)" }
    if ($throws.Count -ne 1) { "expected one Unhandled error for the test throw, found $($throws.Count)" }
    if (-not $stack) { 'the test throw was logged without its stack' }
)
if ($problems) { throw "Fault capture:`n$($problems -join "`n")`nlog:`n$($log -join "`n")" }
Write-Host "Fault capture: one stall line ($($stalls[0].Trim())), one logged throw with its stack, the app kept running."
