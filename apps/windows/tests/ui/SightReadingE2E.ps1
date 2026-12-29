<#
.SYNOPSIS
  End-to-end check of sight-reading (PF-3, docs/ux.md "Sight-reading") in the published app with the fake piano.
.DESCRIPTION
  Starts PianoCoach.exe in test mode (PIANOCOACH_FAKE_PIANO=1, a fixed PIANOCOACH_DRILL_SEED, a scratch
  PIANOCOACH_HISTORY_DIR with two profiles, Me and Mia) and checks:
    1. Home's Sight-reading card offers Start once Me's excerpts are read; Start shows a new excerpt, ready with Begin.
    2. "Fake piano, sight-reads" plays the excerpt in tempo after the count-in with one wrong note: the report shows the
       stars and marks the wrong note; the excerpt is saved to Me's sight-reading file.
    3. A Next excerpt that cannot be drawn (PIANOCOACH_SIGHT_FAIL_DRAW) brings the report back with its buttons; Next
       excerpt again shows a different excerpt (another identity), ready with Begin.
    4. 记录 lists the excerpt for Me; Mia has none.
    5. An excerpt ended with End (and confirmed) is not saved.
    6. No unseen excerpt left (PIANOCOACH_SIGHT_POOL=2 keeps each level to the drill seed's first 2 excerpts): the notice
       says so; Start over closes it and shows an excerpt seen before the reset, History and level kept; once exhausted
       again, Change level › Level 3 closes it and shows a level 3 excerpt; the level is saved and is still Level 3 after
       a restart.
  Saves a screenshot after the main steps to -Shots. Exits non-zero on the first failed check.
.EXAMPLE
  pwsh apps/windows/tests/ui/SightReadingE2E.ps1 -App out/PianoCoach/PianoCoach.exe -Shots out/ui-shots
#>
param(
    [Parameter(Mandatory)][string]$App,
    [string]$Shots = (Join-Path ([IO.Path]::GetTempPath()) 'pianocoach-ui')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class PcSight {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  public struct RECT { public int L, T, R, B; }
  [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
  public static void KeepAwake() { SetThreadExecutionState(0x80000003 /* CONTINUOUS | SYSTEM_REQUIRED | DISPLAY_REQUIRED */); }
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$PC = [System.Windows.Automation.PropertyCondition]
[PcSight]::KeepAwake()
New-Item -ItemType Directory -Force $Shots | Out-Null

# The page of the shell each control is on; hidden pages are not in the UIA tree.
$PageOf = @{}
foreach ($id in 'RefreshButton', 'DeviceBox', 'ConnectButton', 'DisconnectButton', 'DeviceStatus') { $PageOf[$id] = 'Settings' }
foreach ($id in 'SightHome', 'SightStart', 'SightRetry') { $PageOf[$id] = 'Home' }
foreach ($id in 'SightRecords') { $PageOf[$id] = 'Records' }
foreach ($id in 'ProfileButton', 'NavHome', 'NavRecords', 'NavSettings') { $PageOf[$id] = 'Shell' }

function App-Log { (Get-ChildItem (Join-Path $historyDir 'logs') -Filter 'app-*.log' -ErrorAction SilentlyContinue | Sort-Object Name | Get-Content -Raw) -join "`n" }
function Assert-AppAlive([string]$What) {
    if (-not $script:proc -or -not $script:proc.HasExited) { return }
    $tail = ((App-Log) -split "`n" | Select-Object -Last 40) -join "`n"
    throw "The app exited while waiting for: $What`n$tail"
}
function Wait-Until([scriptblock]$Condition, [int]$Seconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        Assert-AppAlive $What
        try { $v = & $Condition; if ($v) { return $v } } catch { }
        Start-Sleep -Milliseconds 500
    }
    Assert-AppAlive $What
    throw "Timed out after ${Seconds}s waiting for: $What`n  line: $(Text 'PerformLine')`n  report: $(Text 'ReportText')"
}
function Find-Once([string]$Id) {
    for ($i = 0; $i -lt 5; $i++) {
        $e = $script:Window.FindFirst('Descendants', (New-Object $PC ($AE::AutomationIdProperty, $Id)))
        if ($e) { return $e }
        Start-Sleep -Milliseconds 200
    }
}
function Invoke-Element($e) {
    try { $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    catch { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
}
# Shows a page the way a user would: Back out of the practice screen, then the navigation item.
function Go-Page([string]$Page) {
    $back = Find-Once 'PracticeBack'
    if ($back) { $back.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 300 }
    if ($Page -ne 'Shell') { Invoke-Element (Wait-Until { Find-Once "Nav$Page" } 10 "the $Page navigation item") }
    Start-Sleep -Milliseconds 500
}
function Find([string]$Id) {
    $e = Find-Once $Id
    if ($e) { return $e }
    $page = $PageOf[$Id]
    if ($page) { Go-Page $page; Find-Once $Id }
}
function Text([string]$Id) { try { $e = Find $Id; if ($e) { $e.Current.Name } else { '' } } catch { '' } }
function Click([string]$Id) {
    $e = Wait-Until { Find $Id } 15 "button $Id"
    Wait-Until { $e.Current.IsEnabled } 15 "$Id enabled" | Out-Null
    $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
function Select-Device([string]$Name) {
    $box = Find 'DeviceBox'
    $expand = $box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Wait-Until {
        $found = $box.FindAll('Descendants', (New-Object $PC ($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
            Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
        if ($found) { $found.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $true }
    } 10 "'$Name' in DeviceBox" | Out-Null
    $expand.Collapse()
    Start-Sleep -Milliseconds 800
}
function Pick-Profile([string]$Name) {
    $cond = New-Object System.Windows.Automation.AndCondition (New-Object $PC ($AE::AutomationIdProperty, 'PickProfile')), (New-Object $PC ($AE::NameProperty, $Name))
    (Wait-Until { $script:Window.FindFirst('Descendants', $cond) } 15 "$Name in the picker").GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Wait-Until { (Text 'ProfileButton') -eq "Profile: $Name" } 15 "the $Name profile" | Out-Null
}
function Shot([string]$Name, [int]$Settle = 0) {
    if ($Settle) { Start-Sleep -Milliseconds $Settle }
    $h = [IntPtr]$script:Window.Current.NativeWindowHandle
    $r = New-Object PcSight+RECT
    [void][PcSight]::GetWindowRect($h, [ref]$r)
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    [void][PcSight]::PrintWindow($h, $dc, 2)
    $g.ReleaseHdc($dc)
    $path = Join-Path $Shots "$Name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "  screenshot $path"
}
function Check([bool]$Ok, [string]$What) {
    if (-not $Ok) { throw "Check failed: $What`n  line: $(Text 'PerformLine')`n  report: $(Text 'ReportText')" }
    Write-Host "ok - $What"
}
function Saved-Excerpts([string]$Id) {
    $file = Join-Path $historyDir "sight-$Id.json"
    , @(if (Test-Path $file) { (Get-Content $file -Raw | ConvertFrom-Json).excerpts })
}
function Sight-File([string]$Id) { Get-Content (Join-Path $historyDir "sight-$Id.json") -Raw | ConvertFrom-Json }
function Exhausted-Notice { $script:Window.FindFirst('Descendants', (New-Object $PC ($AE::NameProperty, $exhaustedText))) }
# Plays the ready excerpt with the fake piano until it is saved as the n-th one, then shows its report.
function Play-Saved([int]$Count) {
    Click 'PerformBegin'
    Wait-Until { (Saved-Excerpts 'default').Count -eq $Count } 120 "excerpt $Count saved" | Out-Null
    Wait-Until { $b = Find-Once 'ReportAgain'; $b -and $b.Current.IsEnabled } 15 'the report with Next excerpt' | Out-Null
}
function Ready-Identities { , @([regex]::Matches((App-Log), '(?m)Sight-reading ready: .*; excerpt (.+?)\r?$') | ForEach-Object { $_.Groups[1].Value }) }

$work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-e2e-sight-$PID"
$historyDir = Join-Path $work 'history'
New-Item -ItemType Directory -Force $historyDir | Out-Null
# Two profiles: Me (the default) plays; Mia must see none of Me's excerpts.
$profiles = [ordered]@{
    version  = 1
    profiles = @(
        [ordered]@{ id = 'default'; name = 'Me'; avatar = '🐱'; dailyGoalMinutes = 20 },
        [ordered]@{ id = 'mia'; name = 'Mia'; avatar = '🐼'; dailyGoalMinutes = 20 })
}
[IO.File]::WriteAllText((Join-Path $historyDir 'profiles.json'), ($profiles | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
$env:PIANOCOACH_FAKE_PIANO = '1'
$env:PIANOCOACH_LANG = 'en'  # the label checks below are English, whatever the machine's language
$env:PIANOCOACH_DRILL_SEED = '1'
$env:PIANOCOACH_SIGHT_FAIL_DRAW = '2' # the first Next excerpt cannot be drawn
$env:PIANOCOACH_SIGHT_POOL = '2' # each level has only 2 excerpts, so step 6 runs out of unseen ones
$env:PIANOCOACH_HISTORY_DIR = $historyDir
$exhaustedText = "You've read every excerpt at this level."
$env:PIANOCOACH_SCORES_DIR = Join-Path $work 'scores'

$proc = Start-Process -FilePath $App -PassThru
$null = $proc.Handle
try {
    $script:Window = Wait-Until { $proc.Refresh(); if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $AE::FromHandle($proc.MainWindowHandle) } } 60 'the app window'
    Pick-Profile 'Me'

    # 1. Home's card, then Start shows a new excerpt waiting for Begin. The fake piano rehearses the excerpt Start will
    #    show, so it is connected once Start is on.
    $card = Wait-Until { if ((Find 'SightStart').Current.IsEnabled) { Text 'SightHome' } } 60 'Start on the Sight-reading card'
    Check ($card -eq 'Level 1 · a new excerpt to play at sight') "Home's Sight-reading card starts at level 1 ($card)"
    Click 'RefreshButton'
    Select-Device 'Fake piano, sight-reads (test)'
    Click 'ConnectButton'
    Wait-Until { (Text 'DeviceStatus') -like '*Connected*' -or -not (Find-Once 'ConnectButton').Current.IsEnabled } 15 'the fake piano connected' | Out-Null
    Click 'SightStart'
    $line = Wait-Until { $t = Text 'PerformLine'; if ($t -like '*look it over, then Begin') { $t } } 30 'the excerpt ready with Begin'
    Check ($line -match '^Level 1 · ♩ = \d+ · look it over, then Begin$') "the ready line names the level and tempo ($line)"
    $first = (Ready-Identities)[-1]
    Shot 'pf3-sight-ready' 800

    # 2. Begin: the count-in, then the fake piano plays with one wrong note.
    Click 'PerformBegin'
    Wait-Until { Find-Once 'PerformEnd' } 15 'End while the excerpt runs' | Out-Null
    $title = Wait-Until { $t = Text 'ReportTitle'; if ($t -like 'Sight-reading*') { $t } } 120 'the sight-reading report'
    $report = Text 'ReportText'
    $stars = Text 'ReportStars'
    Check ($title -eq 'Sight-reading · Level 1') "the report is titled by its level ($title)"
    Check ($stars -match '[★☆]') "the report shows its stars ($stars)"
    Check ($report -match 'Marked\s+1 with a wrong note \(red\)') "the report marks the wrong note`n$report"
    Check ((App-Log) -match 'Fake piano sight-reads excerpt .+ with a wrong') 'the fake piano played the excerpt with a wrong note'
    Check ((Text 'ReportAgain') -eq 'Next excerpt') "the report offers Next excerpt ($(Text 'ReportAgain'))"
    Shot 'pf3-sight-report' 800
    $saved = Wait-Until { $s = Saved-Excerpts 'default'; if ($s.Count) { , $s } } 15 "the excerpt saved to Me's file"
    Check ($saved.Count -eq 1 -and $saved[0].identity -eq $first -and $saved[0].level -eq 1 -and $saved[0].wrongNotes -ge 1) "one excerpt is saved with its identity and the wrong note ($($saved[0].identity))"

    # 3. Next excerpt that cannot be drawn (test mode fails the second draw): the report and its buttons come back.
    $readies = (Ready-Identities).Count
    Click 'ReportAgain'
    Wait-Until { (App-Log) -match 'Sight-reading excerpt could not be drawn' } 15 'the failed draw of the next excerpt' | Out-Null
    $back = Wait-Until { $b = Find-Once 'ReportAgain'; if ($b -and $b.Current.IsEnabled -and (Text 'ReportTitle') -eq 'Sight-reading · Level 1' -and (Text 'PerformLine') -ne 'Making a new excerpt…') { $b } } 15 'the report with Next excerpt enabled after the failed draw'
    Check ([bool]$back -and (Ready-Identities).Count -eq $readies) 'a Next excerpt that cannot be drawn restores the report and its controls'
    Shot 'pf3-sight-next-failed' 800

    # Next excerpt again: a different one, ready.
    Click 'ReportAgain'
    Wait-Until { (Ready-Identities).Count -gt $readies -and (Text 'PerformLine') -like '*look it over, then Begin' } 30 'the next excerpt ready' | Out-Null
    $second = (Ready-Identities)[-1]
    Check ($second -ne $first) "Next excerpt shows another excerpt ($first → $second)"
    Shot 'pf3-sight-next' 800

    # 5. End (confirmed) saves nothing.
    Click 'PerformBegin'
    Click 'PerformEnd'
    Click 'PrimaryButton'
    Wait-Until { $b = Find-Once 'PerformBegin'; $b -and $b.Current.IsEnabled } 15 'the excerpt ready again after End' | Out-Null
    Start-Sleep -Milliseconds 1500
    Check ((Saved-Excerpts 'default').Count -eq 1) 'an excerpt ended with End is not saved'
    Check (-not (Test-Path (Join-Path $historyDir 'history-default.json')) -or @((Get-Content (Join-Path $historyDir 'history-default.json') -Raw | ConvertFrom-Json).entries).Count -eq 0) 'sight-reading adds nothing to the practice history'

    # 6. Both excerpts of level 1 saved, then Next excerpt: none unseen is left, and none seen is shown as new.
    Play-Saved 2
    $readies = (Ready-Identities).Count
    Click 'ReportAgain'
    Wait-Until { Exhausted-Notice } 15 'the no-unseen-excerpt notice' | Out-Null
    Check ([bool](Find-Once 'SightStartOver') -and [bool](Find-Once 'SightChangeLevel')) "the notice says You've read every excerpt at this level. and offers Start over and Change level"
    Check ((Ready-Identities).Count -eq $readies -and (Text 'ReportTitle') -eq 'Sight-reading · Level 1') 'no seen excerpt is shown as new; the report stays'
    Shot 'pf3-sight-exhausted' 800

    # Start over: the notice closes and an excerpt seen before the reset is shown again; History and level are kept.
    Click 'SightStartOver'
    Wait-Until { -not (Exhausted-Notice) -and (Ready-Identities).Count -gt $readies -and (Text 'PerformLine') -like '*look it over, then Begin' } 30 'an excerpt after Start over' | Out-Null
    $over = (Ready-Identities)[-1]
    Check ($over -eq $first -and (Text 'PerformLine') -like 'Level 1 · *') "Start over closes the notice and shows a level 1 excerpt unseen again ($over)"
    $sight = Sight-File 'default'
    Check (@($sight.excerpts).Count -eq 2 -and @($sight.resets | Where-Object { $_.level -eq 1 }).Count -eq 1) 'Start over keeps both excerpts (History, adapting) and saves the reset of level 1'

    # Exhausted again (both level 1 excerpts saved since Start over), then Change level › Level 3.
    Play-Saved 3
    $readies = (Ready-Identities).Count
    Click 'ReportAgain'
    Wait-Until { (Ready-Identities).Count -gt $readies -and (Text 'PerformLine') -like '*look it over, then Begin' } 30 'the other level 1 excerpt' | Out-Null
    Check ((Ready-Identities)[-1] -eq $second) 'after Start over the other excerpt saved before it is unseen too'
    Play-Saved 4
    $readies = (Ready-Identities).Count
    Click 'ReportAgain'
    Wait-Until { Exhausted-Notice } 15 'the notice again' | Out-Null
    Click 'SightChangeLevel'
    Click 'SightLevel-3'
    $line = Wait-Until { $t = Text 'PerformLine'; if (-not (Exhausted-Notice) -and (Ready-Identities).Count -gt $readies -and $t -like '*look it over, then Begin') { $t } } 30 'a level 3 excerpt after Change level'
    Check ($line -like 'Level 3 · *') "Change level closes the notice and shows a level 3 excerpt ($line)"
    $sight = Sight-File 'default'
    Check ($sight.chosen.level -eq 3 -and @($sight.excerpts).Count -eq 4) "the chosen level is saved in Me's sight-reading file"
    Shot 'pf3-sight-level3' 800

    # 4. 记录 lists it for Me only.
    Click 'PracticeBack'
    $home2 = Wait-Until { $t = Text 'SightHome'; if ($t -match '^[★☆]{3} · Level \d$') { $t } } 15 'the last excerpt on Home'
    $records = Wait-Until { $t = Text 'SightRecords'; if ($t -and $t -ne 'No excerpts yet.') { $t } } 15 "Me's excerpts in 记录"
    Check (@($records -split "`n").Count -eq 4) "记录 lists Me's four excerpts ($home2; $records)"
    Shot 'pf3-sight-records' 800
    Click 'DisconnectButton'
    Click 'ProfileButton'
    Pick-Profile 'Mia'
    $miaRecords = Wait-Until { $t = Text 'SightRecords'; if ($t) { $t } } 15 "Mia's sight-reading records"
    $miaHome = Wait-Until { $t = Text 'SightHome'; if ($t -like 'Level 1*') { $t } } 15 "Mia's Sight-reading card"
    Check ($miaRecords -eq 'No excerpts yet.' -and $miaHome -eq 'Level 1 · a new excerpt to play at sight') "another profile has none of Me's excerpts ($miaRecords; $miaHome)"
    Check (-not (Test-Path (Join-Path $historyDir 'sight-mia.json'))) "Mia's sight-reading file is not written by reading it"

    # The chosen level after a restart: Me's Start shows a level 3 excerpt.
    Stop-Process -Id $proc.Id
    $proc.WaitForExit()
    $proc = Start-Process -FilePath $App -PassThru
    $null = $proc.Handle
    $script:proc = $proc
    $script:Window = Wait-Until { $proc.Refresh(); if ($proc.MainWindowHandle -ne [IntPtr]::Zero) { $AE::FromHandle($proc.MainWindowHandle) } } 60 'the app window after a restart'
    Pick-Profile 'Me'
    Wait-Until { (Find 'SightStart').Current.IsEnabled } 60 'Start after a restart' | Out-Null
    Click 'SightStart'
    $line = Wait-Until { $t = Text 'PerformLine'; if ($t -like '*look it over, then Begin') { $t } } 30 'the excerpt after a restart'
    Check ($line -like 'Level 3 · *') "the chosen level is kept after a restart ($line)"
    Write-Host 'Sight-reading E2E passed'
}
finally {
    if (-not $proc.HasExited) { Stop-Process -Id $proc.Id }
}
# The practice flow's layout (docs/ux.md "Piece page", "Practice screen") runs in this CI step too.
& (Join-Path $PSScriptRoot 'PracticeFlowE2E.ps1') -App $App -Shots $Shots
