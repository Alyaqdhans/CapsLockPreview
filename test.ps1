# Tests the built exe the way a person would use it: presses Caps Lock and watches the toast and the tray icon.
# It uses the keyboard and one small window for about 25 seconds, then puts Caps Lock back as it was.
# Exit the app first. -Pictures <folder> also saves screenshots.
param([string]$Exe = "$PSScriptRoot\CapsLockPreview.exe", [string]$Pictures)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

public static class Win
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, IntPtr title);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref ICONID id, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    public struct RECT { public int left, top, right, bottom; }
    public struct POINT { public int x, y; }
    struct ICONID { public int size; public IntPtr window; public uint id; public Guid guid; }

    public static bool CapsLock { get { return (GetKeyState(0x14) & 1) != 0; } }
    public static void Press(byte key) { keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero); }
    public static void PressCapsLock() { keybd_event(0x14, 0x3A, 0, UIntPtr.Zero); keybd_event(0x14, 0x3A, 2, UIntPtr.Zero); }
    public static void Click(int x, int y) { SetCursorPos(x, y); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
    public static string Title(IntPtr w) { var s = new StringBuilder(200); GetWindowTextW(w, s, 200); return s.ToString(); }
    public static bool HasTrayIcon(IntPtr w)
    {
        var id = new ICONID { window = w, id = 1 }; id.size = Marshal.SizeOf(typeof(ICONID));
        RECT r; return Shell_NotifyIconGetRect(ref id, out r) == 0;
    }

    // Starts a program one privilege level below this one, so that this script's window outranks it.
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint access, IntPtr sa, int level, int type, out IntPtr copy);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr t, int kind, byte[] info, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr t, int kind, ref LABEL label, int size);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSidToSidW(string s, out IntPtr sid);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcessAsUserW(IntPtr t, string app, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref STARTUP s, out PROCESS p);
    struct LABEL { public IntPtr sid; public uint attributes; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUP { public int size; public string a, desktop, title; public int x, y, w, h, cx, cy, fill, flags; public short show, b; public IntPtr c, input, output, error; }
    struct PROCESS { public IntPtr process, thread; public int id, threadId; }

    public static int Level;              // this script's level: 0x2000 = normal, 0x3000 = administrator
    public static int StartLower(string exe)
    {
        IntPtr own, low, sid; int size;
        if (!OpenProcessToken(GetCurrentProcess(), 0x8B, out own)) throw new Win32Exception();
        var info = new byte[128];
        if (!GetTokenInformation(own, 25, info, 128, out size)) throw new Win32Exception();
        Level = BitConverter.ToInt32(info, size - 4);
        if (!DuplicateTokenEx(own, 0, IntPtr.Zero, 0, 1, out low)) throw new Win32Exception();
        if (!ConvertStringSidToSidW("S-1-16-" + (Level > 0x2000 ? 0x2000 : 0x1000), out sid)) throw new Win32Exception();
        var label = new LABEL { sid = sid, attributes = 0x20 };
        if (!SetTokenInformation(low, 25, ref label, Marshal.SizeOf(typeof(LABEL)) + 12)) throw new Win32Exception();
        var s = new STARTUP(); s.size = Marshal.SizeOf(typeof(STARTUP)); PROCESS p;
        if (!CreateProcessAsUserW(low, exe, new StringBuilder("\"" + exe + "\""), IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, null, ref s, out p)) throw new Win32Exception();
        return p.id;
    }
}
'@
[void][Win]::SetProcessDPIAware()

$failures = 0
function Check([string]$what, [bool]$ok) {
    if ($ok) { "  ok    $what" } else { $script:failures++; "  FAIL  $what" }
}
function Wait-For([scriptblock]$condition, [int]$milliseconds = 3000) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (& $condition) { $script:took = $clock.ElapsedMilliseconds; return $true }
        [Windows.Forms.Application]::DoEvents(); [Threading.Thread]::Sleep(2)
    } while ($clock.ElapsedMilliseconds -lt $milliseconds)
    $false
}
function Get-App { [Win]::FindWindowW('CapsLockPreview', [IntPtr]::Zero) }
function Test-App { (Get-App) -ne [IntPtr]::Zero }
function Test-Toast([string]$text) { $w = Get-App; [Win]::IsWindowVisible($w) -and [Win]::Title($w) -eq $text }
function Get-Expected { if ([Win]::CapsLock) { 'Caps Lock on' } else { 'Caps Lock off' } }
function Get-Place { $r = New-Object Win+RECT; [void][Win]::GetWindowRect((Get-App), [ref]$r); $r }
# Whether that spot of the screen, as it is seen, has the color.
function Test-Color([int]$x, [int]$y, [Drawing.Color]$color) {
    $dot = New-Object Drawing.Bitmap 1, 1
    $g = [Drawing.Graphics]::FromImage($dot); $g.CopyFromScreen($x, $y, 0, 0, $dot.Size); $g.Dispose()
    $seen = $dot.GetPixel(0, 0); $dot.Dispose()
    [Math]::Abs($seen.R - $color.R) -le 2 -and [Math]::Abs($seen.G - $color.G) -le 2 -and [Math]::Abs($seen.B - $color.B) -le 2
}
# Nothing is in front of the toast: its background can be seen at the end, after the text.
function Test-InFront {
    $r = Get-Place; $scale = ($r.bottom - $r.top) / 92
    Test-Color ($r.right - 29 * $scale) (($r.top + $r.bottom) / 2) $background
}
# The toast's usual place is free if the test window can be seen all over it.
function Test-PlaceFree {
    foreach ($x in -90, 0, 90) { foreach ($y in 40, 115) {
        if (-not (Test-Color ($screen.Left + $screen.Width / 2 + $x) ($screen.Bottom - $y) $form.BackColor)) { return $false }
    } }
    $true
}
function Save-Picture([string]$name, $area) {
    if (-not $Pictures) { return }
    [void](New-Item -ItemType Directory -Force $Pictures)
    $bmp = New-Object Drawing.Bitmap $area.Width, $area.Height
    $g = [Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($area.Location, [Drawing.Point]::Empty, $area.Size); $g.Dispose()
    $bmp.Save((Join-Path $Pictures "$name.png")); $bmp.Dispose()
}
# Windows lets a program take the focus only in some cases, such as after the Alt key or a click on its window.
function Set-Focus {
    foreach ($first in { }, { [Win]::Press(0x12) }, { [Win]::Click($form.Left + 20, $form.Top + 20) }) {
        & $first
        $form.Activate(); [void][Win]::SetForegroundWindow($form.Handle)
        if (Wait-For { [Win]::GetForegroundWindow() -eq $form.Handle } 700) { return }
    }
    throw 'The test window could not get the focus.'
}
# Presses Caps Lock and checks that the right toast comes and goes without taking the focus.
function Test-Switch([string]$name) {
    $free = Test-PlaceFree
    [Win]::PressCapsLock()
    [Windows.Forms.Application]::DoEvents()
    $came = Wait-For { Test-Toast (Get-Expected) } 1000
    Check "${name}: toast says '$(Get-Expected)' (after $took ms)" $came
    [void](Wait-For { $false } 300)
    $r = Get-Place
    Check "${name}: it is inside the screen" ($r.left -ge $screen.Left -and $r.right -le $screen.Right -and $r.top -ge $screen.Top -and $r.bottom -le $screen.Bottom)
    if ($free) { Check "${name}: it is at the bottom, in the middle" ([Math]::Abs($r.left + $r.right - $screen.Left - $screen.Right) -le 2 -and $r.top -gt $screen.Bottom - 220) }
    else { "  skip  ${name}: another window is always on top there, so the toast is at $($r.left),$($r.top)" }
    Check "${name}: nothing is in front of it" (Test-InFront)
    $middle = New-Object Win+POINT; $middle.x = ($r.left + $r.right) / 2; $middle.y = ($r.top + $r.bottom) / 2
    Check "${name}: clicks go through it" ([Win]::WindowFromPoint($middle) -ne (Get-App))
    $focused = [Win]::GetForegroundWindow()
    Check "${name}: it did not take the focus" ($focused -ne (Get-App))
    if ($focused -ne $form.Handle) { "  note  ${name}: another program took the focus: '$([Win]::Title($focused))'"; Set-Focus }
    Save-Picture "$name-$((Get-Expected) -replace ' ', '-')".ToLower() $form.Bounds
    Check "${name}: it goes away" (Wait-For { -not [Win]::IsWindowVisible((Get-App)) } 3000)
}

if (Test-App) { throw 'CapsLockPreview is already running. Exit it first.' }
$os = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
"Windows build $($os.CurrentBuild).$($os.UBR) ($([Runtime.InteropServices.RuntimeInformation]::OSArchitecture)), $($os.EditionID)"
$before = [Win]::CapsLock

# a plain window to press keys in, where the toast appears
$screen = [Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$form = New-Object Windows.Forms.Form -Property @{ FormBorderStyle = 'None'; StartPosition = 'Manual'; ShowInTaskbar = $false; TopMost = $true; BackColor = [Drawing.Color]::SteelBlue }
$form.Bounds = New-Object Drawing.Rectangle ($screen.Left + $screen.Width / 2 - 260), ($screen.Bottom - 220), 520, 220
$light = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize').SystemUsesLightTheme
$background = if ($light) { [Drawing.Color]::FromArgb(0xFB, 0xFB, 0xFB) } else { [Drawing.Color]::FromArgb(0x2B, 0x2B, 0x2B) }
$form.Show(); Set-Focus

$app = $null
try {
    'Normal use'
    $app = Start-Process $Exe -PassThru
    Check 'it starts' (Wait-For { Test-App } 5000)
    Check 'the tray icon is there' (Wait-For { [Win]::HasTrayIcon((Get-App)) } 10000)
    [void](Wait-For { $false } 500)
    Test-Switch 'first'
    Test-Switch 'second'
    [Win]::PressCapsLock(); [void](Wait-For { $false } 60); [Win]::PressCapsLock()
    Check 'two quick presses end on the right state' (Wait-For { Test-Toast (Get-Expected) } 500)
    [void](Wait-For { -not [Win]::IsWindowVisible((Get-App)) })

    # Windows keeps the Start menu above every normal app, so the toast has to stay clear of it
    [Win]::Press(0x5B)
    if (Wait-For { [Win]::GetForegroundWindow() -ne $form.Handle } 5000) {
        [void](Wait-For { $false } 1200)
        [Win]::PressCapsLock()
        Check 'Start menu open: the toast comes' (Wait-For { Test-Toast (Get-Expected) } 1000)
        [void](Wait-For { $false } 300)
        $r = Get-Place
        Check "Start menu open: nothing is in front of it (at $($r.left),$($r.top))" (Test-InFront)
        Save-Picture 'start-menu' ([Windows.Forms.Screen]::PrimaryScreen.Bounds)
        foreach ($try in 1..5) {                               # it can miss the first Esc on a slow PC
            [Win]::Press(0x1B)
            if (Wait-For { [Win]::GetForegroundWindow() -eq $form.Handle } 1000) { break }
        }
        Set-Focus
        [void](Wait-For { -not [Win]::IsWindowVisible((Get-App)) })
    }
    else { '  skip  Start menu: it did not open here' }

    $second = Start-Process $Exe -PassThru
    Check 'starting it twice keeps one copy' ($second.WaitForExit(5000) -and -not $app.HasExited)
    Check 'the running copy says so' (Wait-For { Test-Toast 'CapsLockPreview is already running' } 1500)
    [void][Win]::PostMessageW((Get-App), 0x10, [IntPtr]::Zero, [IntPtr]::Zero)      # WM_CLOSE
    Check 'it closes' ($app.WaitForExit(5000) -and $app.ExitCode -eq 0)

    'While a window with higher privileges is focused'
    $app = [Diagnostics.Process]::GetProcessById([Win]::StartLower((Resolve-Path $Exe).Path))
    Check ('it starts below the level of this script (0x{0:X})' -f [Win]::Level) (Wait-For { Test-App } 5000)
    [void](Wait-For { $false } 700)
    Test-Switch 'admin window'
    Test-Switch 'admin window again'
}
finally {
    if ($app -and -not $app.HasExited) { $app.Kill() }
    if ([Win]::CapsLock -ne $before) { [Win]::PressCapsLock() }
    $form.Close()
}
if ($failures) { "$failures check(s) failed"; exit 1 }
'All checks passed'
