<#
.SYNOPSIS
  Checks that PerfE2E.ps1 fails closed: a complete run passes (over budget too, without -Budgets), while a missing
  number (in any of several runs), an empty or partial corpus, a missing page turn, or a fresh-launch import whose first open\n  missed its kept layout, laid it out again or (with -Budgets) went over budget, or an open timed from the wrong stage fails. Runs PerfE2E.ps1 -From on
  made-up runs; no app.
#>
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'PerfE2E.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-perf-checks-$PID"
New-Item -ItemType Directory -Force $work | Out-Null

function Score($name, $pages) {
    $s = [ordered]@{ score = $name; pages = $pages; notes = 100 }
    foreach ($k in 'openMs', 'verovioLoadMs', 'commitMs', 'firstDrawMs', 'svgDocumentsMs', 'openUiBlockMs', 'reopenMs', 'reopenUiBlockMs', 'importCheckMs', 'importedOpenMs', 'importedOpenUiBlockMs', 'workingSetMb',
        'pageTurnMs', 'pageTurnUiBlockMs', 'zoomFirstFrameMs', 'zoomRelayoutMs', 'zoomTotalMs', 'zoomUiBlockMs',
        'demoFirstNoteMs', 'demoStartMs', 'demoUiBlockMs', 'noteFeedbackMedianMs', 'noteFeedbackMaxMs', 'noteHandleMaxMs', 'noteScoreChanges', 'noteUiBlockMs',
        'noteScoreFeedbackMedianMs', 'noteScoreFeedbackMaxMs', 'noteKeysFeedbackMedianMs', 'noteKeysFeedbackMaxMs', 'noteScoreDrawMaxMs', 'noteScoreSurfaceMaxMs') {
        $s[$k] = 10
    }
    foreach ($p in 'open', 'reopen') {
        $s["${p}FirstPageMs"] = 5; $s["${p}EarlyPage"] = $p -eq 'open'; $s["${p}EarlyGeneration"] = $p -eq 'open' ? 3 : -1
        $s["${p}CommittedGeneration"] = 7; $s["${p}DrawGeneration"] = 8; $s["${p}DrawEarly"] = $false
    }
    if ($pages -eq 1) { $s.pageTurnMs = $null }
    $s
}
function Run() {
    [ordered]@{
        coldStartMs = 1000; peakWorkingSetMb = 300; error = $null
        freshImport = [ordered]@{ score = 'beethoven-moonlight-3'; checkMs = 2000; openMs = 300; verovioLoadMs = 50; openUiBlockMs = 40; checkPageWidth = 2400; openLoadPageWidth = 2400; openPageWidth = 2397; layoutsWritten = 0; relayouts = 0 }
        scores = @((Score 'twinkle' 1), (Score 'debussy-clair-de-lune' 4), (Score 'chopin-nocturne-op9-no2' 3), (Score 'beethoven-moonlight-3' 11))
    }
}

$cases = [ordered]@{}
$cases['complete'] = @{ Run = Run; Pass = $true }
$r = Run; $r.scores[3].openMs = 5000
$cases['over budget, report only'] = @{ Run = $r; Pass = $true }
$cases['over budget with -Budgets'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.scores[2].noteFeedbackMaxMs = $null
$cases['missing note feedback'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.scores = @()
$cases['empty corpus'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.scores = @($r.scores[0], $r.scores[1])
$cases['partial corpus'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.scores[3].pageTurnMs = $null
$cases['missing page turn'] = @{ Run = $r; Pass = $false }
$r = Run; $r.coldStartMs = $null
$cases['missing cold start'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[1].reopenMs = $null
$cases['missing reopen'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[2].importedOpenMs = $null
$cases['missing first open after import'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[0].noteScoreChanges = 20; $r.scores[0].noteKeysFeedbackMedianMs = $null; $r.scores[0].noteKeysFeedbackMaxMs = $null
$cases['no keys-only note, every note redrew the score'] = @{ Run = $r; Pass = $true; Budgets = $true }
$r = Run; $r.scores[0].noteKeysFeedbackMaxMs = $null
$cases['missing keys-only feedback'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[2].noteScoreFeedbackMaxMs = $null
$cases['missing score-redraw feedback'] = @{ Run = $r; Pass = $false }
$r = Run; $r.Remove('freshImport')
$cases['missing fresh-launch import'] = @{ Run = $r; Pass = $false }
$r = Run; $r.freshImport.openMs = $null
$cases['missing fresh-launch first open'] = @{ Run = $r; Pass = $false }
$r = Run; $r.freshImport.checkPageWidth = 500
$cases['fresh-launch import checked at another width'] = @{ Run = $r; Pass = $false }
$r = Run; $r.freshImport.layoutsWritten = 1
$cases['fresh-launch first open missed the kept layout'] = @{ Run = $r; Pass = $false }
$r = Run; $r.freshImport.relayouts = 1
$cases['fresh-launch first open laid out again'] = @{ Run = $r; Pass = $false }
$r = Run; $r.freshImport.openMs = 1500
$cases['fresh-launch first open over budget, report only'] = @{ Run = $r; Pass = $true }
$r = Run; $r.freshImport.openMs = 1500
$cases['fresh-launch first open over budget with -Budgets'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.freshImport.openUiBlockMs = 250
$cases['fresh-launch UI block over budget with -Budgets'] = @{ Run = $r; Pass = $false; Budgets = $true }
$r = Run; $r.freshImport.openUiBlockMs = 250
$cases['one of three runs fresh-launch over budget with -Budgets'] = @{ Runs = @((Run), $r, (Run)); Pass = $false; Budgets = $true }
$cases['three complete runs'] = @{ Runs = @((Run), (Run), (Run)); Pass = $true; Budgets = $true }
$r = Run; $r.scores[3].noteScoreSurfaceMaxMs = $null
$cases['one of three runs missing a number'] = @{ Runs = @((Run), $r, (Run)); Pass = $false }
$r = Run; $r.scores[1].noteKeysFeedbackMaxMs = 30
$cases['one of three runs over budget with -Budgets'] = @{ Runs = @((Run), (Run), $r); Pass = $false; Budgets = $true }
$r = Run; $r.error = 'boom'
$cases['one of two runs failed'] = @{ Runs = @((Run), $r); Pass = $false }
$r = Run; $r.scores[3].openDrawEarly = $true; $r.scores[3].openDrawGeneration = 3
$cases['open timed from the early page'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[3].openDrawGeneration = 6
$cases['open timed before commit'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[3].openEarlyGeneration = 7
$cases['early page not before commit'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[3].openFirstPageMs = 20
$cases['first page after whole score'] = @{ Run = $r; Pass = $false }
$r = Run; $r.scores[0].openDrawGeneration = $null
$cases['missing open stage'] = @{ Run = $r; Pass = $false }

$failed = 0
foreach ($c in $cases.GetEnumerator()) {
    $runs = @(if ($c.Value.Runs) { $c.Value.Runs } else { , $c.Value.Run })
    $jsons = for ($i = 0; $i -lt $runs.Count; $i++) {
        $json = Join-Path $work "case-$i.json"
        $runs[$i] | ConvertTo-Json -Depth 5 | Set-Content $json
        "'$json'"
    }
    $budgets = if ($c.Value.Budgets) { @('-Budgets') } else { @() }
    pwsh -NoProfile -Command "`$env:GITHUB_STEP_SUMMARY = `$null; & '$script' -From $($jsons -join ',') $budgets" *> (Join-Path $work 'case.log')
    $passed = $LASTEXITCODE -eq 0
    $ok = $passed -eq $c.Value.Pass
    if (-not $ok) { $failed++ }
    Write-Host ("{0} {1}: {2}" -f ($ok ? 'ok  ' : 'FAIL'), $c.Key, ($passed ? 'accepted' : 'rejected'))
}
Remove-Item -Recurse -Force $work
if ($failed) { throw "$failed PerfE2E check(s) failed" }
# The rejected cases leave a child's exit code behind; this script succeeded.
exit 0
