# Real-input smoke test: drives a resident ScreenShotX instance with injected keyboard and
# mouse input, the way a person would. Every step first checks that the window it is about to
# type into is ours, so keys never land in another program.
#
#   pwsh windows/tools/smoke-test.ps1 -Exe <published ScreenShotX.exe> -Dir <empty directory outside the repo>
#
# It takes over the mouse and keyboard for about fifteen seconds, assumes a primary monitor of
# at least 1920x1080 at 100% scale, and writes screenshots of the desktop into -Dir. The app runs
# with its own settings file and its own pins there, on hotkeys nobody else uses
# (Ctrl+Alt+Shift+F9/F10/F11). No other instance of ScreenShotX may be running.
param([string]$Exe, [string]$Dir)

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class In {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, int data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
    // A real keyboard always sends the scan code along with the key.
    static byte Scan(byte vk) { return (byte)MapVirtualKey(vk, 0); }
    public static void Key(byte vk) { Down(vk); System.Threading.Thread.Sleep(30); Up(vk); }
    public static void Down(byte vk) { keybd_event(vk, Scan(vk), 0, UIntPtr.Zero); }
    public static void Up(byte vk) { keybd_event(vk, Scan(vk), 2, UIntPtr.Zero); }
    // What remote-control and automation tools often do: no scan code at all.
    public static void KeyNoScan(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(30); keybd_event(vk, 0, 2, UIntPtr.Zero); }
    public static void Combo(byte mod, byte vk) { Down(mod); System.Threading.Thread.Sleep(30); Key(vk); System.Threading.Thread.Sleep(30); Up(mod); }
    public static void LDown() { mouse_event(2, 0, 0, 0, UIntPtr.Zero); }
    public static void LUp() { mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
    public static void RClick() { mouse_event(8, 0, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(30); mouse_event(16, 0, 0, 0, UIntPtr.Zero); }
    public static void Wheel(int notches) { mouse_event(0x800, 0, 0, notches * 120, UIntPtr.Zero); }
    public static void Move(int x, int y) { SetCursorPos(x, y); }
    public static void Glide(int x0, int y0, int x1, int y1) {
        for (int i = 0; i <= 20; i++) { SetCursorPos(x0 + (x1 - x0) * i / 20, y0 + (y1 - y0) * i / 20); System.Threading.Thread.Sleep(10); }
    }
}
'@
[In]::SetProcessDPIAware() | Out-Null
# Screenshots go to the output directory given on the command line, never next to this script.

function Shot([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.X, $b.Y, 0, 0, $bmp.Size)
    $g.Dispose()
    $bmp.Save((Join-Path $ObsDir "$name.png"))
    $bmp.Dispose()
}

# Print the colours along a horizontal or vertical run of pixels.
function Px([string]$name, [int]$x, [int]$y, [int]$count, [switch]$Vertical) {
    $src = [System.Drawing.Bitmap]::FromFile((Join-Path $ObsDir "$name.png"))
    $out = for ($i = 0; $i -lt $count; $i++) {
        $c = if ($Vertical) { $src.GetPixel($x, $y + $i) } else { $src.GetPixel($x + $i, $y) }
        '{0:X2}{1:X2}{2:X2}' -f $c.R, $c.G, $c.B
    }
    $src.Dispose(); $out -join ' '
}
Add-Type @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class W {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    public struct RECT { public int L, T, R, B; }
    public static string ForegroundClass() { var s = new StringBuilder(128); GetClassName(GetForegroundWindow(), s, 128); return s.ToString(); }
    public static int VisibleCount(string cls) { int n = 0; IntPtr h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero) if (IsWindowVisible(h)) n++; return n; }
    public static IntPtr FirstVisible(string cls) { IntPtr h = IntPtr.Zero; while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero) if (IsWindowVisible(h)) return h; return IntPtr.Zero; }
    public static bool HasChild(string cls, string child) { var h = FirstVisible(cls); return h != IntPtr.Zero && FindWindowEx(h, IntPtr.Zero, child, null) != IntPtr.Zero; }
    public static string Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return (r.R - r.L) + "x" + (r.B - r.T) + "@" + r.L + "," + r.T; }
}
'@

$script:failed = 0
function Check([string]$what, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:failed++ }
    "[{0}] {1}{2}" -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $what, ($(if ($detail) { " - $detail" } else { '' }))
}
function Wait([scriptblock]$cond, [int]$ms = 2000) { $t = [Diagnostics.Stopwatch]::StartNew(); while ($t.ElapsedMilliseconds -lt $ms) { if (& $cond) { return $true }; Start-Sleep -Milliseconds 40 }; return $false }
function Hotkey([byte]$vk) { [In]::Down(0x11); [In]::Down(0x12); [In]::Down(0x10); Start-Sleep -Milliseconds 40; [In]::Key($vk); Start-Sleep -Milliseconds 40; [In]::Up(0x10); [In]::Up(0x12); [In]::Up(0x11) }
function OverlayUp { [W]::VisibleCount('ScreenShotX.Overlay') -gt 0 }
function OursInFront { [W]::ForegroundClass() -like 'ScreenShotX.*' }
function StartCapture { Hotkey 0x78; $up = Wait { (OverlayUp) -and (OursInFront) }; if (-not $up) { Check 'capture UI came up with the hotkey and took the focus' $false ([W]::ForegroundClass()) }; $up }
# The toolbar's buttons, in order, as the source declares them (ToolbarButton in AnnotationEditor.cs).
$editorSource = Join-Path $PSScriptRoot '..\src\ScreenShotX.App\Capture\AnnotationEditor.cs'
$script:ToolbarButtons = if ((Test-Path $editorSource) -and ((Get-Content $editorSource -Raw) -match '(?s)enum ToolbarButton\s*\{(.*?)\}')) {
    @($Matches[1] -split ',' | ForEach-Object { ($_ -replace '//.*', '').Trim() } | Where-Object { $_ })
} else {
    @('Rectangle', 'Ellipse', 'Line', 'Arrow', 'Pen', 'Marker', 'Mosaic', 'Blur', 'Text', 'Number', 'Eraser', 'Undo', 'Redo', 'Cancel', 'Ocr', 'Scroll', 'Pin', 'Save', 'Copy')
}
# Centre of a toolbar button for a selection whose bottom-right corner (exclusive) is at x, y, at
# 100 % scale. As in ToolbarLayout.Compute: one row right-aligned under the selection, buttons of
# 30 px, 4 px padding around them, 8 px gap below the selection.
function ToolbarButtonCentre([string]$name, [int]$right, [int]$bottom) {
    $button = 30; $padding = 4; $gap = 8
    $index = [Array]::IndexOf($script:ToolbarButtons, $name)
    $left = $right - ($script:ToolbarButtons.Count * $button + $padding * 2)
    @(($left + $padding + $index * $button + $button / 2), ($bottom + $gap + $padding + $button / 2))
}
function Drag([int]$x0, [int]$y0, [int]$x1, [int]$y1) { [In]::Move($x0, $y0); Start-Sleep -Milliseconds 60; [In]::LDown(); Start-Sleep -Milliseconds 60; [In]::Glide($x0, $y0, $x1, $y1); Start-Sleep -Milliseconds 60; [In]::LUp(); Start-Sleep -Milliseconds 120 }

Remove-Item $Dir -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $Dir | Out-Null
$global:ObsDir = $Dir
'{ "version": 1, "hotkeys": { "capture": "Mod+Alt+Shift+F9", "pin": "Mod+Alt+Shift+F10", "togglePins": "Mod+Alt+Shift+F11", "captureAndCopy": "", "customCapture": "", "switchGroup": "" }, "checkForUpdates": false, "blockWinKey": true, "quickSaveFolder": "QUICK", "quickSaveNotification": false }'.Replace('QUICK', "$Dir\quick".Replace('\', '\\')) | Set-Content "$Dir\settings.json"
$log = "$env:APPDATA\ScreenShotX\logs\screenshotx.log"
$logStart = if (Test-Path $log) { (Get-Content $log).Count } else { 0 }
function NewLog { Get-Content $log | Select-Object -Skip $logStart }

$app = Start-Process -FilePath $Exe -ArgumentList '--config', "$Dir\settings.json" -PassThru
Start-Sleep -Milliseconds 900
try {
    Check 'three hotkeys registered' ([bool](NewLog | Select-String '3 global hotkeys registered, 0 problems'))

    # 1. Hotkey, drag a region, Enter copies it.
    if (StartCapture) {
        Check 'capture UI came up with the hotkey and took the focus' $true
        Drag 700 400 1000 600
        Check 'still in capture after the drag' (OverlayUp)
        if (OursInFront) { [In]::Key(0x0D) }
        Check 'Enter ends the capture' (Wait { -not (OverlayUp) })
        # The OLE clipboard cannot be read from this (MTA) shell; the app's own log says what it copied.
        $copied = NewLog | Select-String 'copied to clipboard' | Select-Object -Last 1
        Check 'the dragged region was copied' ([bool]($copied -match '301×201')) "$copied"
    }

    # 2. Esc cancels; right click with no selection cancels.
    if (StartCapture) { [In]::Key(0x1B); Check 'Esc cancels' (Wait { -not (OverlayUp) }) }
    if (StartCapture) { [In]::Move(900, 500); Start-Sleep -Milliseconds 80; [In]::RClick(); Check 'right click with no selection cancels' (Wait { -not (OverlayUp) }) }

    # 3. Click without dragging takes the highlighted window; right click goes back to choosing.
    if (StartCapture) {
        [In]::Move(900, 500); Start-Sleep -Milliseconds 80; [In]::LDown(); Start-Sleep -Milliseconds 50; [In]::LUp(); Start-Sleep -Milliseconds 150
        [In]::RClick(); Start-Sleep -Milliseconds 150
        Check 'right click with a selection stays in capture' (OverlayUp)
        [In]::RClick()
        Check 'second right click leaves' (Wait { -not (OverlayUp) })
    }

    # 4. Text tool: T, click, an edit box appears; Esc ends typing only; Esc again cancels.
    if (StartCapture) {
        Drag 700 400 1100 700
        if (OursInFront) { [In]::KeyNoScan(0x54) }
        Start-Sleep -Milliseconds 150
        [In]::Move(800, 500); Start-Sleep -Milliseconds 60; [In]::LDown(); Start-Sleep -Milliseconds 50; [In]::LUp()
        Check 'clicking with the text tool opens an edit box' (Wait { [W]::HasChild('ScreenShotX.Overlay', 'Edit') })
        if ((OursInFront) -or ([W]::ForegroundClass() -eq 'Edit')) { [In]::Key(0x1B) }
        Start-Sleep -Milliseconds 200
        Check 'Esc while typing ends typing but not the capture' ((OverlayUp) -and -not ([W]::HasChild('ScreenShotX.Overlay', 'Edit')))
        if (OursInFront) { [In]::Key(0x1B) }
        Check 'Esc again cancels the capture' (Wait { -not (OverlayUp) })
    }

    # 4a. Space hides the toolbar; F5 freezes the screen again and the capture goes on.
    if (StartCapture) {
        # Alt pressed and let go on its own: lines across the screen through the pointer.
        [In]::Move(900, 500); Start-Sleep -Milliseconds 120
        Shot 'e2e-lines-off'
        if (OursInFront) { [In]::Key(0x12) }
        Start-Sleep -Milliseconds 200
        Shot 'e2e-lines-on'
        $off = "$(Px 'e2e-lines-off' 300 500 1) $(Px 'e2e-lines-off' 900 200 1)"; $on = "$(Px 'e2e-lines-on' 300 500 1) $(Px 'e2e-lines-on' 900 200 1)"
        Check 'tapping Alt shows the cross lines through the pointer' ((OverlayUp) -and (($on -split ' ')[0] -ne ($off -split ' ')[0]) -and (($on -split ' ')[1] -ne ($off -split ' ')[1])) "$off -> $on"
        if (OursInFront) { [In]::Key(0x12) }
        Start-Sleep -Milliseconds 200
        Shot 'e2e-lines-off-again'
        Check 'tapping it again takes them away' ("$(Px 'e2e-lines-off-again' 300 500 1) $(Px 'e2e-lines-off-again' 900 200 1)" -eq $off)
        Drag 700 400 1100 700
        Shot 'e2e-toolbar'
        $b = ToolbarButtonCentre 'Copy' 1101 701
        # A row of pixels across the button: with the toolbar up it holds the button's icon.
        $bar = Px 'e2e-toolbar' ($b[0] - 15) $b[1] 30
        if (OursInFront) { [In]::Key(0x20) }
        Start-Sleep -Milliseconds 200
        Shot 'e2e-toolbar-hidden'
        Check 'Space hides the toolbar' ((Px 'e2e-toolbar-hidden' ($b[0] - 15) $b[1] 30) -ne $bar)
        if (OursInFront) { [In]::Key(0x20) }
        Start-Sleep -Milliseconds 150
        if (OursInFront) { [In]::Key(0x74) }
        Check 'F5 refreshes and the capture UI is back in front' (Wait { (OverlayUp) -and (OursInFront) -and [bool](NewLog | Select-String 'Capture refreshed') })
        # P opens the region presets; the third item from the bottom (above typing a size and the
        # proportions) saves the current size under a name typed in a box.
        if (OursInFront) { [In]::KeyNoScan(0x50) }
        Check 'P opens the region preset menu' (Wait { [W]::VisibleCount('#32768') -gt 0 })
        1..3 | ForEach-Object { [In]::Key(0x26); Start-Sleep -Milliseconds 80 }; [In]::Key(0x0D)
        Check 'saving a preset asks for its name' (Wait { [W]::HasChild('ScreenShotX.Overlay', 'Edit') })
        [In]::Key(0x0D)
        Check 'Enter saves it to the settings' (Wait { (Get-Content "$Dir\settings.json" -Raw) -match '"name":\s*"401 × 301"' })
        Check 'and the capture goes on' ((OverlayUp) -and -not ([W]::HasChild('ScreenShotX.Overlay', 'Edit')))
        if (OursInFront) { [In]::Key(0x1B) }
        Check 'Esc cancels after the refresh' (Wait { -not (OverlayUp) })
    }

    # 4b. The whiteboard from the command line: white screen, the pen draws, Esc twice leaves.
    Start-Process $Exe -ArgumentList 'whiteboard' -Wait
    if (Wait { (OverlayUp) -and (OursInFront) }) {
        Drag 500 400 700 400
        Shot 'e2e-whiteboard'
        $paper = Px 'e2e-whiteboard' 600 300 1; $stroke = Px 'e2e-whiteboard' 600 400 1
        Check 'the whiteboard is white and the pen draws on it' (($paper -eq 'FFFFFF') -and ($stroke -eq 'E53935')) "$paper, $stroke"
        if (OursInFront) { [In]::Key(0x1B) }
        Start-Sleep -Milliseconds 150
        Check 'one Esc does not leave the whiteboard' (OverlayUp)
        if (OursInFront) { [In]::Key(0x1B) }
        Check 'a second Esc right after does' (Wait { -not (OverlayUp) })
    } else { Check 'the whiteboard command opens the whiteboard' $false ([W]::ForegroundClass()) }

    # 4c. The whiteboard in another colour, on the pointer's screen only.
    [In]::Move(600, 300)
    Start-Process $Exe -ArgumentList 'whiteboard', '--color', '203040', '--screen' -Wait
    if (Wait { (OverlayUp) -and (OursInFront) }) {
        Start-Sleep -Milliseconds 150
        Shot 'e2e-whiteboard-colour'
        $paper = Px 'e2e-whiteboard-colour' 900 300 1
        Check 'the whiteboard takes a fill colour' ($paper -eq '203040') $paper
        if (OursInFront) { [In]::Key(0x1B) }; Start-Sleep -Milliseconds 100; if (OursInFront) { [In]::Key(0x1B) }
        Check 'and is left with Esc twice' (Wait { -not (OverlayUp) })
    } else { Check 'the whiteboard command takes a colour and a screen' $false ([W]::ForegroundClass()) }

    # 4d. Toolbar labels, the Windows key, a pen stroke picked up with Ctrl, Shift+click on save.
    if (StartCapture) {
        Drag 700 400 1100 700
        $s = ToolbarButtonCentre 'Save' 1101 701
        # The label appears under the toolbar, whose bottom edge is 8 + 38 px below the selection.
        [In]::Move(900, 550); Start-Sleep -Milliseconds 150
        Shot 'e2e-no-tooltip'; $bare = Px 'e2e-no-tooltip' ($s[0] - 40) 765 80
        [In]::Move($s[0], $s[1]); Start-Sleep -Milliseconds 900
        Shot 'e2e-tooltip'; $labelled = Px 'e2e-tooltip' ($s[0] - 40) 765 80
        Check 'resting on a toolbar button shows its label under the toolbar' ((OverlayUp) -and ($labelled -ne $bare))

        # A press of the Windows key on its own must not open the Start menu and take the capture away.
        if (OursInFront) { [In]::Key(0x5B) }
        Start-Sleep -Milliseconds 500
        $kept = (OverlayUp) -and (OursInFront)
        Check 'the Windows key on its own does nothing during a capture' $kept ([W]::ForegroundClass())
        if (-not $kept) { [In]::Key(0x1B) }
    }
    if (OverlayUp) {
        $p = ToolbarButtonCentre 'Pen' 1101 701
        [In]::Move($p[0], $p[1]); Start-Sleep -Milliseconds 80; [In]::LDown(); Start-Sleep -Milliseconds 50; [In]::LUp(); Start-Sleep -Milliseconds 120
        Drag 760 460 900 460
        # With Ctrl held the stroke is taken hold of and moved 60 px down; without Ctrl the pen would draw a second one.
        [In]::Down(0x11); Start-Sleep -Milliseconds 60
        Drag 800 460 800 520
        [In]::Up(0x11); Start-Sleep -Milliseconds 120
        Shot 'e2e-stroke-moved'
        $was = Px 'e2e-stroke-moved' 850 460 1; $now = Px 'e2e-stroke-moved' 850 520 1
        Check 'Ctrl picks a pen stroke up and the drag moves it' (($now -eq 'E53935') -and ($was -ne 'E53935')) "$was -> $now"

        # Shift + click on the save button: straight into the quick-save folder, no dialog.
        [In]::Down(0x10); Start-Sleep -Milliseconds 60
        [In]::Move($s[0], $s[1]); Start-Sleep -Milliseconds 80; [In]::LDown(); Start-Sleep -Milliseconds 50; [In]::LUp(); Start-Sleep -Milliseconds 80
        [In]::Up(0x10)
        Check 'Shift+click on save ends the capture without a dialog' (Wait { -not (OverlayUp) })
        Check 'and the picture is in the quick-save folder' (Wait { @(Get-ChildItem "$Dir\quick" -File -ErrorAction SilentlyContinue).Count -eq 1 } 3000)
    }

    # 4e. Text recognition from the command line: runs in the background and reports in the log.
    Start-Process $Exe -ArgumentList 'capture', '--full', '-o', 'ocr' -Wait
    Check 'the ocr output target recognizes the captured picture' (Wait { [bool](NewLog | Select-String 'Text recognition: (\d+ characters|no text found)') } 20000)
    Start-Sleep -Milliseconds 300

    # 5. Draw with the rectangle tool by clicking its toolbar button, undo with Ctrl+Z, pin with Ctrl+T.
    if (StartCapture) {
        Drag 700 400 1100 700
        # The drag includes both end points, so the selection's exclusive corner is 1101, 701.
        $b = ToolbarButtonCentre 'Rectangle' 1101 701; $bx = $b[0]; $by = $b[1]
        [In]::Move($bx, $by); Start-Sleep -Milliseconds 80; [In]::LDown(); Start-Sleep -Milliseconds 50; [In]::LUp(); Start-Sleep -Milliseconds 120
        Drag 760 460 900 560
        Shot 'e2e-annotated'
        # Not the middle of the edge: the new rectangle stays picked up and has a handle there.
        $edge = Px 'e2e-annotated' 800 460 1
        Check 'a rectangle drawn with the mouse shows in the palette colour' ($edge -eq 'E53935') $edge
        # Picked up by its edge (not at the middle, where the handle resizes) and dragged 40 px to the right: it moves, no second one is drawn.
        Drag 760 490 800 490
        Shot 'e2e-moved'
        $was = Px 'e2e-moved' 760 490 1; $now = Px 'e2e-moved' 800 490 1
        Check 'dragging the rectangle by its edge moves it' (($now -eq 'E53935') -and ($was -ne 'E53935')) "$was -> $now"
        if (OursInFront) { [In]::Combo(0x11, 0x5A) }
        Start-Sleep -Milliseconds 200
        Shot 'e2e-unmoved'
        Check 'Ctrl+Z takes the move back' ((Px 'e2e-unmoved' 760 490 1) -eq 'E53935')
        if (OursInFront) { [In]::Combo(0x11, 0x5A) }
        Start-Sleep -Milliseconds 200
        Shot 'e2e-undone'
        Check 'Ctrl+Z again removes it' ((Px 'e2e-undone' 800 460 1) -ne 'E53935')
        if (OursInFront) { [In]::Combo(0x11, 0x54) }
        Check 'Ctrl+T pins and ends the capture' (Wait { (-not (OverlayUp)) -and ([W]::VisibleCount('ScreenShotX.Pin') -eq 1) })
    }

    # 6. The pin: wheel zooms (the point under the pointer stays put, spec 03 section 3.3), drag moves, Esc closes, paste key restores, Shift+Esc destroys.
    $pin = [W]::FirstVisible('ScreenShotX.Pin')
    if ($pin -ne [IntPtr]::Zero) {
        $r0 = [W]::Rect($pin)
        Check 'pin sits where the selection was' ($r0 -eq '417x317@692,392') $r0
        [In]::Move(900, 550); Start-Sleep -Milliseconds 100; [In]::Wheel(2); Start-Sleep -Milliseconds 200
        $r1 = [W]::Rect($pin); Check 'wheel zooms the pin around the pointer' ($r1 -eq '497x377@652,362') $r1
        Drag 900 550 600 350
        $r2 = [W]::Rect($pin); Check 'dragging moves the pin' ($r2 -eq '497x377@352,162') $r2
        if ([W]::ForegroundClass() -eq 'ScreenShotX.Pin') { [In]::Key(0x1B) }
        Check 'Esc closes the pin' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 0 })
        Hotkey 0x79
        Check 'the paste key brings it back' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 1 })
        Hotkey 0x7A
        Check 'the hide-all key hides it' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 0 })
        Hotkey 0x7A
        Check 'and shows it again' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 1 })
    } else { Check 'a pin exists to test' $false }

    # 7. Exit and start again: the pin comes back. Then destroy it for good.
    Start-Process $Exe -ArgumentList 'quit' -Wait
    Check 'quit ends the app' ($app.WaitForExit(3000))
    $app = Start-Process -FilePath $Exe -ArgumentList '--config', "$Dir\settings.json" -PassThru
    Check 'the pin is restored after a restart' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 1 } 3000) ([W]::Rect([W]::FirstVisible('ScreenShotX.Pin')))
    $pin = [W]::FirstVisible('ScreenShotX.Pin')
    if ($pin -ne [IntPtr]::Zero) {
        [In]::Move(500, 300); Start-Sleep -Milliseconds 80; [In]::LDown(); Start-Sleep -Milliseconds 40; [In]::LUp(); Start-Sleep -Milliseconds 400
        if ([W]::ForegroundClass() -eq 'ScreenShotX.Pin') { [In]::Down(0x10); [In]::Key(0x1B); [In]::Up(0x10) }
        Check 'Shift+Esc destroys the pin' (Wait { [W]::VisibleCount('ScreenShotX.Pin') -eq 0 })
        Hotkey 0x79; Start-Sleep -Milliseconds 400
    }
}
finally {
    foreach ($vk in 0x10, 0x11, 0x12) { [In]::Up($vk) }
    [In]::LUp()
    if (OverlayUp) { "capture UI still up at the end; asking the app to quit" }
    Start-Process $Exe -ArgumentList 'quit' -Wait
    if (-not $app.WaitForExit(3000)) { $app.Kill() }
    # Whatever the paste key pinned from the clipboard at the end must not linger for the next run.
    Remove-Item "$Dir\pins" -Recurse -Force -ErrorAction SilentlyContinue
}
"RESULT: $(if ($script:failed -eq 0) { 'PASS' } else { "FAIL ($script:failed)" })"
NewLog | Select-String 'WARN|ERROR' | Select-Object -First 10
