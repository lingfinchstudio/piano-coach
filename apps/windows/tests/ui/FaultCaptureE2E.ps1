<#
.SYNOPSIS
  ST-4W: a test stall and a test throw in the running app each leave exactly one log line, and the app keeps running.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (fake piano) with PIANOCOACH_FAULT_TEST=1 and scratch data folders
  (MainWindow.Faults.cs): after the first frame it holds the UI thread 300 ms, then throws from a UI callback. The log
  must have, for the test stall, one "UI thread stalled" line written while the stall lasts and one "stall ended
  after N ms" line with N >= 250, one "Unhandled" error with the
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
# The test stall is the stall in progress when "Fault test: stall ended" is logged (on a loaded machine it may have
# begun before the test). Its "UI thread stalled" line must come before that, written while the UI thread was still
# held, so a hang that never ends is logged too; its "UI thread stall ended after N ms" line (N >= 250) comes after.
# Neighbouring stall lines are checked too, so a duplicate start or end line fails.
$ended = [Array]::FindIndex($log, [Predicate[string]] { $args[0] -match 'Fault test: stall ended' })
$marks = @(for ($k = 0; $k -lt $log.Count; $k++) { if ($log[$k] -match 'UI thread stall') { [pscustomobject]@{ Index = $k; Line = $log[$k]; Start = $log[$k] -match 'UI thread stalled' } } })
$at = if ($ended -ge 0) { @($marks | Where-Object Index -lt $ended).Count } else { -1 }
$group = if ($at -gt 0 -and $at -lt $marks.Count) { @($marks[($at - 1)..$at]) } else { @() }
$stalls = @(if ($group.Count -eq 2 -and $group[0].Start -and -not $group[1].Start -and
        ($at -lt 2 -or -not $marks[$at - 2].Start) -and ($at + 1 -ge $marks.Count -or $marks[$at + 1].Start) -and
        $group[1].Line -match 'UI thread stall ended after (\d+) ms' -and [int]$Matches[1] -ge 250) { $group[1].Line })
$throws = @($log | Where-Object { $_ -match 'ERROR .*Unhandled: System\.InvalidOperationException: Fault test throw' })
$stack = ($log -join "`n") -match 'Fault test throw[\s\S]*?at PianoCoach\.App\.MainWindow'
$problems = @(
    if ($stalls.Count -ne 1) { "expected one stall line during the test stall and one end line of >= 250 ms after it, found: $($group.Line -join ' | ')" }
    if ($throws.Count -ne 1) { "expected one Unhandled error for the test throw, found $($throws.Count)" }
    if (-not $stack) { 'the test throw was logged without its stack' }
)
if ($problems) { throw "Fault capture:`n$($problems -join "`n")`nlog:`n$($log -join "`n")" }
Write-Host "Fault capture: one stall line during the stall and one end line ($($stalls[0].Trim())), one logged throw with its stack, the app kept running."
