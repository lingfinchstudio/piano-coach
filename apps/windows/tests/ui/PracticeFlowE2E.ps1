<#
.SYNOPSIS
  End-to-end check of the practice flow's layout (docs/ux.md "Piece page" and "Practice screen") in the published app.
.DESCRIPTION
  Runs the app in test mode (PIANOCOACH_FAKE_PIANO=1) once in English and once in Chinese (PIANOCOACH_LANG), each with
  a scratch PIANOCOACH_HISTORY_DIR and PIANOCOACH_SCORES_DIR, and checks:
    1. The piece page: Start practice comes first (the accent action), then Listen; Tab goes from Start practice to
       Listen and on to the mode choice; the mode choice (Wait mode / Tempo mode) is in view above the score preview
       without scrolling, and the settings card has no second mode box.
    2. The mode choice is ModeBox's setting: Tempo mode picked there opens practice in tempo mode and More shows Tempo;
       Wait picked in More shows on the piece page again.
    3. The practice screen's top bar names the mode and the piano's input status: "no notes received yet" with a
       connected piano that has sent nothing, "notes received" once notes arrive; the pill's popover shows the status
       and Choose device opens Settings (the connection settings).
    4. Light, dark, high contrast (when the runner lets the test turn it on) and a narrow 640 px window: the controls
       stay inside the window, the top bar cuts no text off (the pill drops texts to fit; its accessible name keeps the
       full status) and stays one line high with no gap above the piece page's card.
  Saves screenshots named pf-<lang>-<page>-<variant>.png to -Shots. Exits non-zero on the first failed check.
  Restores the high contrast setting it changed, even on failure.
.EXAMPLE
  pwsh apps/windows/tests/ui/PracticeFlowE2E.ps1 -App out/PianoCoach/PianoCoach.exe -Shots out/ui-shots
#>
param(
    [Parameter(Mandatory)][string]$App,
    [string]$Shots = (Join-Path ([IO.Path]::GetTempPath()) 'pianocoach-ui')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class PcFlow {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  public struct RECT { public int L, T, R, B; }
  [StructLayout(LayoutKind.Sequential)] public struct HIGHCONTRAST { public uint cbSize; public uint dwFlags; public IntPtr lpszDefaultScheme; }
  [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, ref HIGHCONTRAST value, uint winIni);
  public static void Tap(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(30); keybd_event(vk, 0, 2, UIntPtr.Zero); }
  public static bool HighContrast() {
    var hc = new HIGHCONTRAST { cbSize = (uint)Marshal.SizeOf(typeof(HIGHCONTRAST)) };
    return SystemParametersInfo(0x0042, hc.cbSize, ref hc, 0) && (hc.dwFlags & 1) != 0;
  }
  // SPI_SETHIGHCONTRAST with SPIF_SENDCHANGE only (the user profile is not written); scheme null keeps the default one.
  public static bool SetHighContrast(bool on, string scheme) {
    var hc = new HIGHCONTRAST { cbSize = (uint)Marshal.SizeOf(typeof(HIGHCONTRAST)), dwFlags = on ? 1u : 0u };
    hc.lpszDefaultScheme = scheme == null ? IntPtr.Zero : Marshal.StringToHGlobalUni(scheme);
    try { return SystemParametersInfo(0x0043, hc.cbSize, ref hc, 2); }
    finally { if (hc.lpszDefaultScheme != IntPtr.Zero) Marshal.FreeHGlobal(hc.lpszDefaultScheme); }
  }
}
'@
$AE = [System.Windows.Automation.AutomationElement]
$PC = [System.Windows.Automation.PropertyCondition]
New-Item -ItemType Directory -Force $Shots | Out-Null
# A clean test environment: this script also runs from SightReadingE2E.ps1, whose drill and sight-reading settings stay set.
Get-ChildItem Env: | Where-Object Name -like 'PIANOCOACH_*' | ForEach-Object { Remove-Item "Env:$($_.Name)" }

# The expected texts (Strings.cs) in each language.
$Texts = @{
    en = @{
        WaitMode = 'Wait mode'; TempoMode = 'Tempo mode'; ModeName = 'Current mode: {0}'; Wait = 'Wait'; Tempo = 'Tempo'
        NoNotes = 'Connected · no notes received yet'; Notes = 'Connected · notes received'; NotConnected = 'Piano: not connected'
        StartPractice = 'Start practice'; Listen = 'Listen'
    }
    zh = @{
        WaitMode = '等待模式'; TempoMode = '跟拍模式'; ModeName = '当前模式：{0}'; Wait = '等待'; Tempo = '跟拍'
        NoNotes = '已连接 · 还没收到音符'; Notes = '已连接 · 收到音符'; NotConnected = '钢琴：未连接'
        StartPractice = '开始练习'; Listen = '听'
    }
}

function Assert-AppAlive([string]$What) {
    if ($script:proc -and $script:proc.HasExited) { throw "The app exited while waiting for: $What" }
}
function Wait-Until([scriptblock]$Condition, [int]$Seconds, [string]$What) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        Assert-AppAlive $What
        try { $v = & $Condition; if ($v) { return $v } } catch { }
        Start-Sleep -Milliseconds 400
    }
    throw "Timed out after ${Seconds}s waiting for: $What"
}
function Find-Once([string]$Id) {
    for ($i = 0; $i -lt 5; $i++) {
        $e = $script:Window.FindFirst('Descendants', (New-Object $PC ($AE::AutomationIdProperty, $Id)))
        if ($e) { return $e }
        Start-Sleep -Milliseconds 200
    }
}
function Visible([string]$Id) { $e = Find-Once $Id; if ($e -and -not $e.Current.IsOffscreen) { $e } }
function Name([string]$Id) { $e = Find-Once $Id; if ($e) { $e.Current.Name } else { '' } }
function Invoke-Id([string]$Id) {
    $e = Wait-Until { $x = Find-Once $Id; if ($x -and $x.Current.IsEnabled) { $x } } 20 "$Id enabled"
    try { $e.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    catch { $e.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    Start-Sleep -Milliseconds 500
}
# Shows a page the way a user would: Back out of the practice screen, then the navigation item.
function Go-Nav([string]$Item) {
    if (Find-Once 'PracticeBack') { Invoke-Id 'PracticeBack' }
    $nav = Wait-Until { Find-Once "Nav$Item" } 10 "the $Item navigation item"
    try { $nav.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }
    catch { $nav.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    Start-Sleep -Milliseconds 800
}
# Picks the index-th item of a combo box (by position: the item names are in the run's language).
function Select-Index([string]$Id, [int]$Index) {
    $box = Wait-Until { Find-Once $Id } 15 $Id
    $expand = $box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Wait-Until {
        $items = @($box.FindAll('Descendants', (New-Object $PC ($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))))
        if ($items.Count -gt $Index) { $items[$Index].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $true }
    } 10 "item $Index of $Id" | Out-Null
    try { $expand.Collapse() } catch { }
    Start-Sleep -Milliseconds 800
}
function Select-Named([string]$Id, [string]$Name) {
    $box = Wait-Until { Find-Once $Id } 15 $Id
    $expand = $box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Wait-Until {
        $found = $box.FindAll('Descendants', (New-Object $PC ($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem))) |
            Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
        if ($found) { $found.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); $true }
    } 10 "'$Name' in $Id" | Out-Null
    try { $expand.Collapse() } catch { }
    Start-Sleep -Milliseconds 800
}
function Selected-Name([string]$Id) {
    $sel = (Find-Once $Id).GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
    if ($sel.Count) { $sel[0].Current.Name }
}
function Is-Selected([string]$Id) { (Find-Once $Id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected }
function Set-Theme([int]$Index, [string]$Saved) {
    Go-Nav 'Settings'
    Select-Index 'ThemeBox' $Index
    Wait-Until { (Get-Content (Join-Path $historyDir 'display.json') -Raw | ConvertFrom-Json).theme -eq $Saved } 15 "the $Saved theme saved" | Out-Null
}
function Show-Practice {
    if (Visible 'PracticeModeText') { return }
    # Home › Continue, which shows the open practice without restarting it. Not "Back to practice" from Settings: Back
    # from practice reached that way ended on Library, not the piece page (reported with this E2E, outside its scope).
    Go-Nav 'Home'
    Invoke-Id 'HomeContinue'
    Wait-Until { Visible 'PracticeModeText' } 30 'the practice screen with its mode label' | Out-Null
}
function Show-Detail {
    if (Visible 'DetailStart') { return }
    if (Visible 'ReportBack') { Invoke-Id 'ReportBack' }
    else {
        Show-Practice
        Invoke-Id 'PracticeBack'
    }
    Wait-Until { $s = Visible 'DetailStart'; $s -and $s.Current.IsEnabled } 30 'the piece page' | Out-Null
}
function Resize([int]$Width, [int]$Height) {
    $h = [IntPtr]$script:Window.Current.NativeWindowHandle
    $scale = [PcFlow]::GetDpiForWindow($h) / 96.0
    [void][PcFlow]::SetWindowPos($h, [IntPtr]::Zero, 0, 0, [int]($Width * $scale), [int]($Height * $scale), 0x0016)
    Start-Sleep -Milliseconds 1500
}
function Shot([string]$Name, [int]$Settle = 800) {
    Start-Sleep -Milliseconds $Settle
    $h = [IntPtr]$script:Window.Current.NativeWindowHandle
    $r = New-Object PcFlow+RECT
    [void][PcFlow]::GetWindowRect($h, [ref]$r)
    $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    [void][PcFlow]::PrintWindow($h, $dc, 2)
    $g.ReleaseHdc($dc)
    $path = Join-Path $Shots "$Name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    Write-Host "  screenshot $path"
}
function Check([bool]$Ok, [string]$What) {
    if (-not $Ok) { throw "Check failed: $What" }
    Write-Host "ok - $What"
}
# The ids among $Ids that are missing, off screen or not wholly inside the window.
function Outside-Window([string[]]$Ids) {
    $win = $script:Window.Current.BoundingRectangle
    @($Ids | Where-Object {
        $e = Find-Once $_
        if (-not $e -or $e.Current.IsOffscreen) { $true } else {
            $b = $e.Current.BoundingRectangle
            $b.Width -le 0 -or $b.Left -lt $win.Left -or $b.Right -gt $win.Right + 1 -or $b.Top -lt $win.Top -or $b.Bottom -gt $win.Bottom + 1
        }
    })
}
# The top bar's texts that are cut off: the pill's visible texts must lie inside the pill, and the pill, "Back to
# practice" and the profile button inside the window (a top bar wider than the window is clipped at its right edge).
function Clipped-TopBar {
    $win = $script:Window.Current.BoundingRectangle
    $pill = (Find-Once 'DevicePill').Current.BoundingRectangle
    $texts = @('DevicePillText', 'DeviceInputText' | Where-Object { Visible $_ } | Where-Object {
        $b = (Find-Once $_).Current.BoundingRectangle
        $b.Width -le 0 -or $b.Left -lt $pill.Left - 1 -or $b.Right -gt $pill.Right + 1
    })
    $controls = @('DevicePill', 'ResumePractice', 'ProfileButton' | Where-Object { Visible $_ } | Where-Object { (Outside-Window $_).Count })
    @($texts) + @($controls)
}
function Focused-Id { $AE::FocusedElement.Current.AutomationId }
function Tab-To([string[]]$Ids, [int]$Max) {
    for ($i = 0; $i -lt $Max; $i++) {
        [void][PcFlow]::SetForegroundWindow([IntPtr]$script:Window.Current.NativeWindowHandle)
        [PcFlow]::Tap(0x09)
        Start-Sleep -Milliseconds 300
        if ((Focused-Id) -in $Ids) { return Focused-Id }
    }
}
function Connect([string]$Device) {
    Go-Nav 'Settings'
    $disconnect = Find-Once 'DisconnectButton'
    if ($disconnect -and $disconnect.Current.IsEnabled) {
        Invoke-Id 'DisconnectButton'
        Wait-Until { -not (Find-Once 'DisconnectButton').Current.IsEnabled } 15 'the piano disconnected' | Out-Null
    }
    Invoke-Id 'RefreshButton'
    Select-Named 'DeviceBox' $Device
    Invoke-Id 'ConnectButton'
    Wait-Until { -not (Find-Once 'ConnectButton').Current.IsEnabled } 15 "$Device connected" | Out-Null
}

$hcBefore = [PcFlow]::HighContrast()
$script:proc = $null
try {
    foreach ($lang in 'en', 'zh') {
        $T = $Texts[$lang]
        $work = Join-Path ([IO.Path]::GetTempPath()) "pianocoach-e2e-flow-$lang-$PID"
        $historyDir = Join-Path $work 'history'
        New-Item -ItemType Directory -Force $historyDir, (Join-Path $work 'scores') | Out-Null
        $env:PIANOCOACH_FAKE_PIANO = '1'
        $env:PIANOCOACH_LANG = $lang
        $env:PIANOCOACH_HISTORY_DIR = $historyDir
        $env:PIANOCOACH_SCORES_DIR = Join-Path $work 'scores'
        $script:proc = Start-Process -FilePath $App -PassThru
        $null = $script:proc.Handle
        try {
            $script:Window = Wait-Until { $script:proc.Refresh(); if ($script:proc.MainWindowHandle -ne [IntPtr]::Zero) { $AE::FromHandle($script:proc.MainWindowHandle) } } 60 'the app window'
            Resize 1280 800
            Wait-Until { (Find-Once 'PracticeBack') -or (($c = Find-Once 'HomeContinue') -and $c.Current.IsEnabled) } 60 'the start screen' | Out-Null
            Set-Theme 1 'light'

            # 3a. Practice without a piano: the mode label and "not connected".
            Show-Practice
            Check ((Name 'PracticeModeText') -eq ($T.ModeName -f $T.WaitMode)) "[$lang] the practice top bar names the mode: $(Name 'PracticeModeText')"
            Check ((Name 'DevicePill') -eq $T.NotConnected -and -not (Visible 'DeviceInputText')) "[$lang] without a piano the pill says not connected and shows no input status: $(Name 'DevicePill')"
            Check ((Find-Once 'DevicePill').Current.IsKeyboardFocusable) "[$lang] the piano pill can take the keyboard focus"

            # 1. The piece page.
            Show-Detail
            $start = (Find-Once 'DetailStart').Current
            $listen = (Find-Once 'DetailListen').Current
            Check ($start.Name -eq $T.StartPractice -and $listen.Name -eq $T.Listen) "[$lang] the actions are named $($start.Name) and $($listen.Name)"
            $order = $start.BoundingRectangle.Top -lt $listen.BoundingRectangle.Bottom -and $start.BoundingRectangle.Right -le $listen.BoundingRectangle.Left + 1
            Check $order "[$lang] Start practice comes before Listen"
            $wait = Visible 'DetailModeWait'
            $preview = Find-Once 'DetailPreview'
            Check ([bool]$wait -and [bool](Visible 'DetailModeTempo') -and (Outside-Window 'DetailModeWait', 'DetailModeTempo').Count -eq 0 -and $wait.Current.BoundingRectangle.Bottom -le $preview.Current.BoundingRectangle.Top) "[$lang] the mode choice is in view above the score preview"
            Check ((Is-Selected 'DetailModeWait') -and -not (Find-Once 'ModeBox')) "[$lang] Wait mode is selected and the settings card has no second mode box"
            (Find-Once 'DetailStart').SetFocus()
            Start-Sleep -Milliseconds 300
            Shot "pf-$lang-detail-light-focus"
            $next = Tab-To 'DetailListen' 1
            Check ($next -eq 'DetailListen') "[$lang] Tab goes from Start practice to Listen ($(Focused-Id))"
            $mode = Tab-To 'DetailModeWait', 'DetailModeTempo' 6
            Check ([bool]$mode) "[$lang] Tab reaches the mode choice ($(Focused-Id))"
            Shot "pf-$lang-detail-light"

            # 2. The same setting as ModeBox, both ways.
            Invoke-Id 'DetailModeTempo'
            Check ((Name 'DetailModeHint') -ne '' -and (Is-Selected 'DetailModeTempo')) "[$lang] Tempo mode picked on the piece page: $(Name 'DetailModeHint')"
            Shot "pf-$lang-detail-tempo"
            Invoke-Id 'DetailStart'
            $label = Wait-Until { $n = Name 'PracticeModeText'; if ($n -eq ($T.ModeName -f $T.TempoMode)) { $n } } 15 'tempo mode on the practice screen'
            Check ([bool]$label) "[$lang] practice starts in the mode picked on the piece page: $label"
            Invoke-Id 'ViewMore'
            Invoke-Id 'MoreSettingsButton'
            Check ((Selected-Name 'ModeBox') -eq $T.Tempo) "[$lang] More's mode is the same setting: $(Selected-Name 'ModeBox')"
            Select-Named 'ModeBox' $T.Wait
            Invoke-Id 'SettingsDone'
            Show-Detail
            Check ((Is-Selected 'DetailModeWait')) "[$lang] Wait picked in More shows on the piece page"
            # Back to a wait run: a tempo run moves on without a piano and would end in the report.
            Invoke-Id 'DetailStart'
            Wait-Until { (Name 'PracticeModeText') -eq ($T.ModeName -f $T.WaitMode) } 15 'a wait run again' | Out-Null

            # 3b. A connected piano that has sent nothing: connected, no notes received yet.
            Connect 'Fake piano, performs (test)'
            Show-Practice
            $inputStatus = Wait-Until { $n = Name 'DeviceInputText'; if ($n) { $n } } 15 'the input status in the pill'
            Check ($inputStatus -eq $T.NoNotes -and (Name 'DevicePill') -like "*$($T.NoNotes)") "[$lang] a connected piano without notes reads '$inputStatus' ($(Name 'DevicePill'))"
            Shot "pf-$lang-practice-light"
            Invoke-Id 'DevicePill'
            $status = Wait-Until { $n = Name 'DevicePillInput'; if ($n) { $n } } 10 'the input status in the pill popover'
            Check ($status -eq $T.NoNotes -and [bool](Find-Once 'DevicePillChoose')) "[$lang] the pill's popover shows the input status and Choose device"
            Shot "pf-$lang-pill-popover"
            Invoke-Id 'DevicePillChoose'
            Check ([bool](Wait-Until { Visible 'DeviceBox' } 10 'the connection settings')) "[$lang] Choose device opens the connection settings"

            # 4. Dark, then a narrow window.
            Set-Theme 2 'dark'
            Show-Practice
            Shot "pf-$lang-practice-dark"
            Show-Detail
            Shot "pf-$lang-detail-dark"
            Resize 640 780
            $out = Outside-Window 'DetailStart', 'DetailListen', 'DetailModeWait', 'DetailModeTempo'
            Check ($out.Count -eq 0) "[$lang] narrow window: the piece page's actions and mode choice are inside the window (outside: $($out -join ', '))"
            $clipped = Clipped-TopBar
            Check ($clipped.Count -eq 0 -and (Name 'DevicePill') -like "*$($T.NoNotes)") "[$lang] narrow window: the piece page's top bar cuts no text off and the pill's name keeps the full status (cut off: $($clipped -join ', '); pill: $(Name 'DevicePill'))"
            $back = (Find-Once 'PracticeBack').Current.BoundingRectangle
            $title = (Find-Once 'PageTitle').Current.BoundingRectangle
            $win = $script:Window.Current.BoundingRectangle
            $gap = (Find-Once 'DetailStart').Current.BoundingRectangle.Top - $back.Bottom
            Check ($back.Top - $win.Top -lt 90 -and $title.Width -gt 0 -and $title.Height -lt 60 -and $gap -lt 220) "[$lang] narrow window: the top bar keeps one line at the top, with the title, and no gap above the card (top $($back.Top - $win.Top), title $($title.Width)x$($title.Height), gap $gap)"
            Shot "pf-$lang-detail-narrow"
            Invoke-Id 'DetailStart'
            Wait-Until { Visible 'PracticeModeText' } 30 'the practice screen in the narrow window' | Out-Null
            $out = Outside-Window 'PracticeBack', 'PracticeModeText', 'DevicePill', 'DeviceInputText'
            Check ($out.Count -eq 0) "[$lang] narrow window: the mode and the input status are inside the window (outside: $($out -join ', '))"
            $clipped = Clipped-TopBar
            Check ($clipped.Count -eq 0) "[$lang] narrow window: the practice top bar cuts no text off (cut off: $($clipped -join ', '))"
            Shot "pf-$lang-practice-narrow"
            Resize 1280 800

            # High contrast, when the runner lets the test turn it on (restored below).
            if ([PcFlow]::SetHighContrast($true, $null) -or [PcFlow]::SetHighContrast($true, 'High Contrast Black')) {
                Start-Sleep -Seconds 3
                if ([PcFlow]::HighContrast()) {
                    Shot "pf-$lang-practice-hc" 1500
                    Show-Detail
                    Shot "pf-$lang-detail-hc" 1500
                    Write-Host "ok - [$lang] high contrast screenshots"
                }
                [void][PcFlow]::SetHighContrast($hcBefore, $null)
                Start-Sleep -Seconds 2
            }
            else { Write-Host "warning - [$lang] high contrast could not be turned on here; no high contrast screenshots" }

            # 3c. Notes arrive: the pill says so (the fake piano plays the practice at once).
            Connect 'Fake piano (test)'
            $notes = Wait-Until { $n = Name 'DevicePill'; if ($n -like "*$($T.Notes)") { $n } } 30 'notes received in the pill'
            $clipped = Clipped-TopBar
            Check ($clipped.Count -eq 0) "[$lang] once notes arrive the pill reads '$notes', with no text cut off (cut off: $($clipped -join ', '))"
            Shot "pf-$lang-settings-notes"
            Set-Theme 0 'system'
        }
        catch {
            try {
                Shot "pf-$lang-failure" 200
                $visible = @('PracticeModeText', 'DetailStart', 'ReportBack', 'DeviceBox', 'HomeContinue' | Where-Object { Visible $_ })
                Write-Host "  on screen: $($visible -join ', '); focus: $(Focused-Id)"
            }
            catch { }
            throw
        }
        finally {
            if ($script:proc -and -not $script:proc.HasExited) { Stop-Process -Id $script:proc.Id; $script:proc.WaitForExit() }
        }
    }
    Write-Host 'Practice flow E2E passed'
}
finally {
    if ([PcFlow]::HighContrast() -ne $hcBefore) { [void][PcFlow]::SetHighContrast($hcBefore, $null) }
}
