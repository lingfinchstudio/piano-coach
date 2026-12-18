<#
.SYNOPSIS
  Performance baseline: runs the app's perf run (PIANOCOACH_PERF_RUN) on the fixed corpus and reports a table.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (fake piano) with scratch data folders and PIANOCOACH_PERF_RUN, waits for the JSON
  it writes (MainWindow.Perf.cs: a fresh launch's library import and first open, open, page turn, zoom, demo start,
  note → feedback, UI-thread block, memory), prints it
  and appends a Markdown table to $GITHUB_STEP_SUMMARY when set. -Runs repeats the run (fresh data folders each time,
  one JSON per run) and the table shows the median with the spread (min–max) of the runs; one run has no spread, so it
  is reported as invalid. Every run must be complete: the corpus or any number missing fails (only a one-page score has
  no page turn and a score whose notes all redrew it has no keys-only notes). With -Budgets, the worst run over a budget
  fails too. -From checks and reports earlier runs' JSON without starting the app.
.EXAMPLE
  pwsh apps/windows/tests/ui/PerfE2E.ps1 -App out/PianoCoach/PianoCoach.exe -Json out/perf/perf.json -Runs 3
#>
[CmdletBinding(DefaultParameterSetName = 'Run')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Run')][string]$App,
    [Parameter(ParameterSetName = 'Run')][ValidateRange(1, 10)][int]$Runs = 1,
    [Parameter(Mandatory, ParameterSetName = 'From')][string[]]$From,
    [string]$Json = (Join-Path ([IO.Path]::GetTempPath()) "pianocoach-perf-$PID.json"),
    [switch]$Budgets
)
$ErrorActionPreference = 'Stop'

function Invoke-PerfRun([string]$out, [string]$work) {
    New-Item -ItemType Directory -Force $work | Out-Null
    New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
    Remove-Item $out -ErrorAction SilentlyContinue

    $start = [Diagnostics.ProcessStartInfo]::new((Resolve-Path $App).Path)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = Split-Path $start.FileName
    $start.Environment['PIANOCOACH_FAKE_PIANO'] = '1'
    $start.Environment['PIANOCOACH_PERF_RUN'] = $out
    foreach ($dir in 'DATA', 'HISTORY', 'SCORES') {
        $path = Join-Path $work $dir.ToLowerInvariant()
        New-Item -ItemType Directory -Force $path | Out-Null
        $start.Environment["PIANOCOACH_${dir}_DIR"] = $path
    }
    foreach ($key in @('PIANOCOACH_SLOW_LOAD', 'PIANOCOACH_THEME')) { [void]$start.Environment.Remove($key) }

    $proc = [Diagnostics.Process]::Start($start)
    try {
        $until = (Get-Date).AddMinutes(10)
        while (-not (Test-Path $out)) {
            if ($proc.HasExited) { throw "The app exited ($($proc.ExitCode)) before writing $out" }
            if ((Get-Date) -gt $until) { throw "Timed out waiting for $out" }
            Start-Sleep -Milliseconds 500
        }
    }
    finally {
        if (-not $proc.HasExited) { $proc.Kill($true); $proc.WaitForExit(10000) | Out-Null }
    }
}

if ($From) {
    $files = @($From | ForEach-Object { (Resolve-Path $_).Path })
}
else {
    $Json = [IO.Path]::GetFullPath($Json)
    # @(...) around the if: an if's single result is a string, and indexing a string gives a character.
    $files = @(if ($Runs -eq 1) { $Json } else {
        1..$Runs | ForEach-Object { Join-Path (Split-Path $Json) ("{0}-{1}{2}" -f [IO.Path]::GetFileNameWithoutExtension($Json), $_, [IO.Path]::GetExtension($Json)) }
    })
    for ($i = 0; $i -lt $files.Count; $i++) {
        Invoke-PerfRun $files[$i] (Join-Path ([IO.Path]::GetTempPath()) "pianocoach-perf-$PID-$($i + 1)")
    }
}

$all = @(foreach ($f in $files) {
        Get-Content $f -Raw | Write-Host
        $run = Get-Content $f -Raw | ConvertFrom-Json
        if ($run.error) { throw "Perf run failed ($f): $($run.error)" }
        $run
    })

# Budgets (the user's targets): the heaviest score open < 1 s, page turn and zoom < 100 ms, note → feedback < 20 ms,
# the UI thread never blocked > 100 ms.
$budget = [ordered]@{
    openMs = 1000; openFirstPageMs = 1000; reopenMs = 1000; importedOpenMs = 1000; pageTurnMs = 100; zoomRelayoutMs = 100
    noteFeedbackMaxMs = 20; noteScoreFeedbackMaxMs = 20; noteKeysFeedbackMaxMs = 20
    openUiBlockMs = 100; reopenUiBlockMs = 100; importedOpenUiBlockMs = 100; pageTurnUiBlockMs = 100; zoomUiBlockMs = 100; demoUiBlockMs = 100; noteUiBlockMs = 100
}
# A fresh launch's library import, then its first open (MainWindow.Perf.cs PerfFreshImportAsync).
# The fresh launch's first open is held to the same budgets as any open.
$freshBudget = [ordered]@{ openMs = $budget.openMs; openUiBlockMs = $budget.openUiBlockMs }
$freshKeys = 'checkMs', 'openMs', 'verovioLoadMs', 'openUiBlockMs', 'checkPageWidth', 'openLoadPageWidth', 'openPageWidth', 'layoutsWritten', 'relayouts'
# Its first open must draw the layout the import check kept, at a width the view keeps (ScoreView.Fits: within 10 units or 1%,
# layout rounding): anything else is a failure, not a number.
function Get-FreshImportFaults($fresh) {
    if ($null -eq $fresh) { return }
    if ($null -ne $fresh.checkPageWidth -and $null -ne $fresh.openPageWidth -and [Math]::Abs($fresh.openPageWidth - $fresh.checkPageWidth) -gt [Math]::Max(10, [Math]::Floor($fresh.checkPageWidth / 100))) { "the import check laid out at page width $($fresh.checkPageWidth), the open draws $($fresh.openPageWidth)" }
    if ($fresh.layoutsWritten -gt 0) { "the first open missed the kept layout ($($fresh.layoutsWritten) written)" }
    if ($fresh.relayouts -gt 0) { "the first open laid the score out again ($($fresh.relayouts) times: $(@($fresh.relayoutCauses) -join '; '))" }
}
# Missing only when every note of the score redrew it (then there is no keys-only note to time).
$keysOnly = 'noteKeysFeedbackMedianMs', 'noteKeysFeedbackMaxMs'
function Get-PerfGaps($run, [string[]]$corpus, [string[]]$keys) {
    foreach ($k in 'coldStartMs', 'peakWorkingSetMb') { if ($null -eq $run.$k) { "$k is missing" } }
    foreach ($k in $freshKeys) { if ($null -eq $run.freshImport.$k) { "freshImport $k is missing" } }
    $names = @($run.scores | ForEach-Object { $_.score })
    if (($names -join ',') -ne ($corpus -join ',')) { "scores are [$($names -join ', ')], not the corpus [$($corpus -join ', ')]" }
    foreach ($s in @($run.scores)) {
        foreach ($k in $keys) {
            $onePageTurn = $k -eq 'pageTurnMs' -and $s.pages -eq 1
            $allRedrew = $k -in $keysOnly -and $null -ne $s.noteScoreChanges -and $s.noteScoreChanges -eq 20
            if ($null -eq $s.$k -and -not $onePageTurn -and -not $allRedrew) { "$($s.score) $k is missing" }
        }
    }
}

# Each open stage waits for its own draw: the whole score (openMs) is never timed from the early first page, which was
# shown before the score was committed (a lower content generation).
function Get-PerfStageFaults($run) {
    foreach ($s in @($run.scores)) {
        foreach ($p in 'open', 'reopen') {
            if ($null -eq $s."${p}DrawGeneration") { continue }
            if ($s."${p}DrawEarly") { "$($s.score) ${p}Ms was timed from the early first page" }
            if ($s."${p}DrawGeneration" -lt $s."${p}CommittedGeneration") { "$($s.score) ${p}Ms was timed from a draw before the score was committed" }
            if ($s."${p}EarlyPage" -and $s."${p}EarlyGeneration" -ge $s."${p}CommittedGeneration") { "$($s.score) ${p} early page is not before the committed score" }
            if ($s."${p}FirstPageMs" -gt $s."${p}Ms") { "$($s.score) ${p}FirstPageMs is after ${p}Ms" }
        }
    }
}

# A number across the runs: median (min–max); '–' when no run has it. One run has no spread (marked invalid).
function Cell([object[]]$values, $name) {
    $v = @($values | Where-Object { $null -ne $_ } | Sort-Object)
    if ($v.Count -eq 0) { return '–' }
    $median = $v[[int][Math]::Floor($v.Count / 2)]
    $text = if ($all.Count -gt 1) { "$median ($($v[0])–$($v[-1]))" } else { "$median" }
    $over = $budget.Contains($name) -and $v[-1] -gt $budget[$name]
    if ($over) { "**$text** ⚠" } else { $text }
}

$columns = [ordered]@{
    'pages' = 'pages'; 'notes' = 'notes'
    'openFirstPageMs' = 'open → first page seen (early page)'; 'openMs' = 'open → first page (whole score)'; 'verovioLoadMs' = 'Verovio load'; 'firstDrawMs' = 'first draw'; 'svgDocumentsMs' = 'SVG docs'
    'openUiBlockMs' = 'open UI block'; 'reopenMs' = 'reopen → first page (kept layout)'; 'reopenUiBlockMs' = 'reopen UI block'
    'importCheckMs' = 'import check (lays out for the first open)'; 'importedOpenMs' = 'first open after import'; 'importedOpenUiBlockMs' = 'first open after import UI block'
    'pageTurnMs' = 'page turn'; 'zoomFirstFrameMs' = 'zoom 1st frame'
    'zoomRelayoutMs' = 'zoom re-layout'; 'zoomTotalMs' = 'zoom total (incl. 250 ms debounce)'; 'zoomUiBlockMs' = 'zoom UI block'
    'demoStartMs' = 'demo start'; 'noteFeedbackMedianMs' = 'note → feedback p50'; 'noteFeedbackMaxMs' = 'note → feedback max'
    'noteScoreFeedbackMedianMs' = 'score-redraw notes: feedback p50'; 'noteScoreFeedbackMaxMs' = 'score-redraw notes: feedback max'
    'noteKeysFeedbackMedianMs' = 'keys-only notes: feedback p50'; 'noteKeysFeedbackMaxMs' = 'keys-only notes: feedback max'
    'noteScoreDrawMaxMs' = 'score feedback draw max'; 'noteScoreSurfaceMaxMs' = 'score feedback surface open/close max'
    'noteHandleMaxMs' = 'note handling max'; 'noteScoreChanges' = 'notes that redrew the score (of 20)'; 'workingSetMb' = 'working set MB'
}
$first = $all[0]
$names = ($first.scores | ForEach-Object { $_.score }) -join ' | '
$rule = ($first.scores | ForEach-Object { '---:' }) -join '|'
$spread = if ($all.Count -gt 1) { "median (min–max) of $($all.Count) runs" } else { '1 run: spread invalid (no repeat)' }
$lines = @(
    "### Windows performance (ms unless noted; $spread)", '',
    "Cold start to first frame: **$(Cell @($all | ForEach-Object { $_.coldStartMs }) 'coldStartMs') ms**; peak working set: **$(Cell @($all | ForEach-Object { $_.peakWorkingSetMb }) 'peakWorkingSetMb') MB**.", '',
    "| metric | $names |",
    "|---|$rule|"
)
foreach ($c in $columns.GetEnumerator()) {
    $cells = for ($i = 0; $i -lt @($first.scores).Count; $i++) {
        Cell @($all | ForEach-Object { @($_.scores)[$i].($c.Key) }) $c.Key
    }
    $lines += "| $($c.Value) | $($cells -join ' | ') |"
}
$f = { param($k) Cell @($all | ForEach-Object { $_.freshImport.$k }) $k }
$lines += '', "Fresh launch → library import → first open ($($first.freshImport.score)): check $(& $f 'checkMs') ms, open → first page $(& $f 'openMs') ms (Verovio load $(& $f 'verovioLoadMs')), UI block $(& $f 'openUiBlockMs') ms; page width check/open load/view $(& $f 'checkPageWidth')/$(& $f 'openLoadPageWidth')/$(& $f 'openPageWidth'), layouts written $(& $f 'layoutsWritten'), re-layouts $(& $f 'relayouts')."
$lines += '', "Budgets (worst run): open (first page seen and whole score; fresh launch too), reopen and first open after import < 1000, page turn and zoom re-layout < 100, note → feedback < 20, UI block < 100 (⚠ = over; – = no data)."
$table = $lines -join "`n"
Write-Host $table
if ($env:GITHUB_STEP_SUMMARY) { Add-Content $env:GITHUB_STEP_SUMMARY $table }

# Fail closed: every run has the fixed corpus in order and every number for every score (MainWindow.Perf.cs PerfCorpus).
$corpus = 'twinkle', 'debussy-clair-de-lune', 'chopin-nocturne-op9-no2', 'beethoven-moonlight-3'
$stages = foreach ($p in 'open', 'reopen') { foreach ($k in 'FirstPageMs', 'EarlyPage', 'EarlyGeneration', 'CommittedGeneration', 'DrawGeneration', 'DrawEarly') { "$p$k" } }
$missing = for ($i = 0; $i -lt $all.Count; $i++) {
    @(Get-PerfGaps $all[$i] $corpus ($columns.Keys + $budget.Keys + $stages | Select-Object -Unique)) + @(Get-PerfStageFaults $all[$i]) | ForEach-Object { "run $($i + 1): $_" }
}
if ($missing) { throw "Incomplete perf run:`n$($missing -join "`n")" }
$faults = for ($i = 0; $i -lt $all.Count; $i++) { Get-FreshImportFaults $all[$i].freshImport | ForEach-Object { "run $($i + 1): $_" } }
if ($faults) { throw "Fresh-launch import:`n$($faults -join "`n")" }

if ($Budgets) {
    $over = for ($i = 0; $i -lt $all.Count; $i++) {
        foreach ($s in $all[$i].scores) { foreach ($k in $budget.Keys) { if ($null -ne $s.$k -and $s.$k -gt $budget[$k]) { "run $($i + 1): $($s.score) $k = $($s.$k) (budget $($budget[$k]))" } } }
        $fresh = $all[$i].freshImport
        foreach ($k in $freshBudget.Keys) { if ($null -ne $fresh.$k -and $fresh.$k -gt $freshBudget[$k]) { "run $($i + 1): freshImport $($fresh.score) $k = $($fresh.$k) (budget $($freshBudget[$k]))" } }
    }
    if ($over) { throw "Over budget:`n$($over -join "`n")" }
}