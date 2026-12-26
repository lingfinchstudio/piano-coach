<#
.SYNOPSIS
  ST-3W soak: runs the app's soak run (PIANOCOACH_SOAK_RUN, MainWindow.Soak.cs) and fails on a crash, hang, error or leak.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (fake piano) with scratch data folders. The app opens every built-in piece (or
  every score in -Catalog), follows its pages, zooms in and out, plays it through in wait mode, closes it, and writes a
  JSON. A crash (the app exits without the JSON) names the piece and step from the app's log; a hang is caught by the
  app's own watchdog (10 s a step) or by this script's timeout. -ExpectFail <name> is the self-test: the run must fail
  and name that piece.
.EXAMPLE
  pwsh apps/windows/tests/ui/SoakE2E.ps1 -App out/PianoCoach/PianoCoach.exe -Json out/soak/soak.json
#>
param(
    [Parameter(Mandatory)][string]$App,
    [string]$Json = (Join-Path ([IO.Path]::GetTempPath()) "pianocoach-soak-$PID.json"),
    [string]$Catalog,
    [string]$ExpectFail,
    [int]$TimeoutMinutes = 30
)
$ErrorActionPreference = 'Stop'

$Json = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Json)
$work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-soak-$PID"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue # a fresh log per run, even from the same shell
New-Item -ItemType Directory -Force $work, (Split-Path $Json) | Out-Null
Remove-Item $Json -ErrorAction SilentlyContinue

$start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $App).Path)
$start.UseShellExecute = $false
$start.WorkingDirectory = Split-Path $start.FileName
$start.Environment['PIANOCOACH_FAKE_PIANO'] = '1'
$start.Environment['PIANOCOACH_LANG'] = 'en'
$start.Environment['PIANOCOACH_SOAK_RUN'] = $Json
if ($Catalog) { $start.Environment['PIANOCOACH_SOAK_CATALOG'] = (Resolve-Path $Catalog).Path }
foreach ($dir in 'DATA', 'HISTORY', 'SCORES') {
    $path = Join-Path $work $dir.ToLowerInvariant()
    New-Item -ItemType Directory -Force $path | Out-Null
    $start.Environment["PIANOCOACH_${dir}_DIR"] = $path
}
foreach ($key in @('PIANOCOACH_SLOW_LOAD', 'PIANOCOACH_THEME', 'PIANOCOACH_PERF_RUN')) { [void]$start.Environment.Remove($key) }

# The last piece and step the app logged before it stopped.
function Get-LastStep {
    $log = Get-ChildItem (Join-Path $work 'history') -Recurse -Filter 'app-*.log' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if (-not $log) { return 'no log' }
    $line = Select-String -Path $log.FullName -Pattern 'Soak ' | Select-Object -Last 1
    if ($line) { $line.Line } else { 'nothing soaked yet' }
}

$proc = [Diagnostics.Process]::Start($start)
try {
    $until = (Get-Date).AddMinutes($TimeoutMinutes)
    while (-not (Test-Path $Json)) {
        if ($proc.HasExited) { throw "The app crashed (exit $($proc.ExitCode)) without writing the soak result; last: $(Get-LastStep)" }
        if ((Get-Date) -gt $until) { throw "The soak timed out after $TimeoutMinutes min (a hang); last: $(Get-LastStep)" }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Milliseconds 500 # the file is written in one call; let it close
}
finally {
    if (-not $proc.HasExited) { $proc.Kill($true); $proc.WaitForExit(10000) | Out-Null }
}

$text = Get-Content $Json -Raw
Write-Host $text
$run = $text | ConvertFrom-Json
$pieces = @($run.pieces)

if ($ExpectFail) {
    if (-not $run.error) { throw "The soak passed, but it must fail on '$ExpectFail'" }
    if ($run.error -notlike "*$ExpectFail*") { throw "The soak failed, but not on '$ExpectFail': $($run.error)" }
    Write-Host "Self-test: the soak failed on '$ExpectFail' as it must: $($run.error)"
    return
}

$slowest = $pieces | Sort-Object ms -Descending | Select-Object -First 1
$summary = @(
    '### Windows soak (ST-3W)', '',
    "Pieces: **$($pieces.Count) of $($run.expected)**; notes played: $(($pieces | Measure-Object notesPlayed -Sum).Sum); managed heap after the first piece / the last / the first again: $($run.firstPieceManagedMb)/$($run.lastPieceManagedMb)/$($run.firstPieceAgainManagedMb) MB; private bytes $($run.firstPieceMemoryMb)/$($run.lastPieceMemoryMb)/$($run.firstPieceAgainMemoryMb) MB.",
    "Memory gate (private bytes, first piece open, median of 3): baseline after warm-up $($run.baselineCyclesMb -join ' / ') MB, median $($run.baselineMb) MB; after the run $($run.cyclesMb -join ' / ') MB, median $($run.cyclesMedianMb) MB (limit 1.5×).",
    "Slowest piece: $($slowest.piece) ($($slowest.ms) ms, $($slowest.pages) pages).",
    "Result: $(if ($run.error) { "**failed**: $($run.error)" } else { 'passed' })"
) -join "`n"
Write-Host $summary
if ($env:GITHUB_STEP_SUMMARY) { Add-Content $env:GITHUB_STEP_SUMMARY $summary }

if ($run.error) { throw "Soak failed: $($run.error)" }
if ($pieces.Count -ne $run.expected -or $run.expected -lt 1) { throw "Soaked $($pieces.Count) of $($run.expected) pieces" }
# The injected device loss while colours were restored (MainWindow.Soak.cs): aborted once, then drawn again.
$appLog = @(Get-ChildItem (Join-Path $work 'history') -Recurse -Filter 'app-*.log' | ForEach-Object { Get-Content $_.FullName })
$injected = @($appLog | Where-Object { $_ -match 'graphics device is gone .*Test: device lost while restoring colours' })
if ($injected.Count -ne 1) { throw "Expected one aborted draw for the injected device loss, found $($injected.Count)" }
$failed = @($appLog | Where-Object { $_ -match 'Score drawing pass failed' })
if ($failed) { throw "A drawing pass failed: $($failed[0])" }
if (-not ($appLog -match 'device lost while restoring \d+ colours, drawn again')) { throw 'The score was not drawn again after the injected device loss' }
Write-Host "Device loss while restoring colours: the drawing pass was aborted and the score drawn again."
