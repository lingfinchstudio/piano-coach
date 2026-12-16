<#
.SYNOPSIS
  Performance baseline: runs the app's perf run (PIANOCOACH_PERF_RUN) on the fixed corpus and reports a table.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (fake piano) with scratch data folders and PIANOCOACH_PERF_RUN, waits for the JSON
  it writes (MainWindow.Perf.cs: open, page turn, zoom, demo start, note → feedback, UI-thread block, memory), prints it
  and appends a Markdown table to $GITHUB_STEP_SUMMARY when set. The run fails when the corpus or any number is missing
  (only a one-page score has no page turn). With -Budgets, a number over its budget fails the run too.
  -From checks and reports an earlier run's JSON without starting the app.
.EXAMPLE
  pwsh apps/windows/tests/ui/PerfE2E.ps1 -App out/PianoCoach/PianoCoach.exe -Json out/perf.json
#>
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Run')][string]$App,
    [Parameter(Mandatory, ParameterSetName = 'From')][string]$From,
    [string]$Json = (Join-Path ([IO.Path]::GetTempPath()) "pianocoach-perf-$PID.json"),
    [switch]$Budgets
)
$ErrorActionPreference = 'Stop'

if ($From) {
    $Json = (Resolve-Path $From).Path
}
else {
    $work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-perf-$PID"
    New-Item -ItemType Directory -Force $work | Out-Null
    $Json = [IO.Path]::GetFullPath($Json)
    New-Item -ItemType Directory -Force (Split-Path $Json) | Out-Null
    Remove-Item $Json -ErrorAction SilentlyContinue

    $start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $App).Path)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = Split-Path $start.FileName
    $start.Environment['PIANOCOACH_FAKE_PIANO'] = '1'
    $start.Environment['PIANOCOACH_PERF_RUN'] = $Json
    foreach ($dir in 'DATA', 'HISTORY', 'SCORES') {
        $path = Join-Path $work $dir.ToLowerInvariant()
        New-Item -ItemType Directory -Force $path | Out-Null
        $start.Environment["PIANOCOACH_${dir}_DIR"] = $path
    }
    foreach ($key in @('PIANOCOACH_SLOW_LOAD', 'PIANOCOACH_THEME')) { [void]$start.Environment.Remove($key) }

    $proc = [Diagnostics.Process]::Start($start)
    try {
        $until = (Get-Date).AddMinutes(10)
        while (-not (Test-Path $Json)) {
            if ($proc.HasExited) { throw "The app exited ($($proc.ExitCode)) before writing $Json" }
            if ((Get-Date) -gt $until) { throw "Timed out waiting for $Json" }
            Start-Sleep -Milliseconds 500
        }
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill($true); $proc.WaitForExit(10000) | Out-Null }
    }
}

$r = Get-Content $Json -Raw | ConvertFrom-Json
Get-Content $Json -Raw | Write-Host
if ($r.error) { throw "Perf run failed: $($r.error)" }

# Budgets (the user's targets): the heaviest score open < 1 s, page turn and zoom < 100 ms, note → feedback < 20 ms,
# the UI thread never blocked > 100 ms.
$budget = [ordered]@{
    openMs = 1000; reopenMs = 1000; importedOpenMs = 1000; pageTurnMs = 100; zoomRelayoutMs = 100; noteFeedbackMaxMs = 20
    openUiBlockMs = 100; reopenUiBlockMs = 100; importedOpenUiBlockMs = 100; pageTurnUiBlockMs = 100; zoomUiBlockMs = 100; demoUiBlockMs = 100; noteUiBlockMs = 100
}
function Get-PerfGaps($run, [string[]]$corpus, [string[]]$keys) {
    foreach ($k in 'coldStartMs', 'peakWorkingSetMb') { if ($null -eq $run.$k) { "$k is missing" } }
    $names = @($run.scores | ForEach-Object { $_.score })
    if (($names -join ',') -ne ($corpus -join ',')) { "scores are [$($names -join ', ')], not the corpus [$($corpus -join ', ')]" }
    foreach ($s in @($run.scores)) {
        foreach ($k in $keys) {
            $onePageTurn = $k -eq 'pageTurnMs' -and $s.pages -eq 1
            if ($null -eq $s.$k -and -not $onePageTurn) { "$($s.score) $k is missing" }
        }
    }
}

function Cell($score, $name) {
    $v = $score.$name
    if ($null -eq $v) { return '–' }
    $over = $budget.Contains($name) -and $v -gt $budget[$name]
    if ($over) { "**$v** ⚠" } else { "$v" }
}

$columns = [ordered]@{
    'pages' = 'pages'; 'notes' = 'notes'
    'openMs' = 'open → first page'; 'verovioLoadMs' = 'Verovio load'; 'firstDrawMs' = 'first draw'; 'svgDocumentsMs' = 'SVG docs'
    'openUiBlockMs' = 'open UI block'; 'reopenMs' = 'reopen → first page (kept layout)'; 'reopenUiBlockMs' = 'reopen UI block'
    'importCheckMs' = 'import check (lays out for the first open)'; 'importedOpenMs' = 'first open after import'; 'importedOpenUiBlockMs' = 'first open after import UI block'
    'pageTurnMs' = 'page turn'; 'zoomFirstFrameMs' = 'zoom 1st frame'
    'zoomRelayoutMs' = 'zoom re-layout'; 'zoomTotalMs' = 'zoom total (incl. 250 ms debounce)'; 'zoomUiBlockMs' = 'zoom UI block'
    'demoStartMs' = 'demo start'; 'noteFeedbackMedianMs' = 'note → feedback p50'; 'noteFeedbackMaxMs' = 'note → feedback max'
    'noteHandleMaxMs' = 'note handling max'; 'workingSetMb' = 'working set MB'
}
$names = ($r.scores | ForEach-Object { $_.score }) -join ' | '
$rule = ($r.scores | ForEach-Object { '---:' }) -join '|'
$lines = @(
    '### Windows performance (ms unless noted)', '',
    "Cold start to first frame: **$($r.coldStartMs) ms**; peak working set: **$($r.peakWorkingSetMb) MB**.", '',
    "| metric | $names |",
    "|---|$rule|"
)
foreach ($c in $columns.GetEnumerator()) {
    $cells = ($r.scores | ForEach-Object { Cell $_ $c.Key }) -join ' | '
    $lines += "| $($c.Value) | $cells |"
}
$lines += '', "Budgets: open, reopen and first open after import < 1000, page turn and zoom re-layout < 100, note → feedback < 20, UI block < 100 (⚠ = over)."
$table = $lines -join "`n"
Write-Host $table
if ($env:GITHUB_STEP_SUMMARY) { Add-Content $env:GITHUB_STEP_SUMMARY $table }

# Fail closed: the fixed corpus in order, and every number for every score (MainWindow.Perf.cs PerfCorpus).
$corpus = 'twinkle', 'debussy-clair-de-lune', 'chopin-nocturne-op9-no2', 'beethoven-moonlight-3'
$missing = Get-PerfGaps $r $corpus ($columns.Keys + $budget.Keys | Select-Object -Unique)
if ($missing) { throw "Incomplete perf run:`n$($missing -join "`n")" }

if ($Budgets) {
    $over = foreach ($s in $r.scores) { foreach ($k in $budget.Keys) { if ($null -ne $s.$k -and $s.$k -gt $budget[$k]) { "$($s.score) $k = $($s.$k) (budget $($budget[$k]))" } } }
    if ($over) { throw "Over budget:`n$($over -join "`n")" }
}
