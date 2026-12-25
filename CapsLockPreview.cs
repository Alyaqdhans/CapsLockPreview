// CapsLockPreview: shows whether Caps Lock is on, with an icon by the clock and a small toast when it switches.
// A single exe for Windows 10 and 11. Settings are kept in HKCU\Software\CapsLockPreview; no files are written.
//
//  - The app sleeps until Windows says that a key was pressed somewhere, then checks if Caps Lock is on.
//    It never asks which key it was: there is no keyboard hook, and nothing here reads keys.
//  - Windows hides key presses made in an administrator's window from normal apps. While such a window is
//    focused, and only then, the app checks 10 times a second instead.
//  - Plain Windows calls, without Windows Forms or other libraries, to keep memory use low.
//  - The icons and the toast are drawn in code, at the exact size each screen needs.
//  - The texts are in Arabic when Windows is, and in English otherwise.
//
// Build: build.cmd (uses the C# compiler included with Windows; no SDK needed).

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

[assembly: AssemblyTitle("CapsLockPreview")]
[assembly: AssemblyDescription("Shows whether Caps Lock is on, with a tray icon and a toast when it switches")]
[assembly: AssemblyProduct("CapsLockPreview")]
[assembly: AssemblyCompany("Alyaqdhans")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Alyaqdhans. MIT License. https://github.com/Alyaqdhans/CapsLockPreview")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

static unsafe class App
{
    const string AppName = "CapsLockPreview";
    const string SettingsKey = @"Software\CapsLockPreview";

    const uint TrayMessage = Native.WM_APP, SecondStartMessage = Native.WM_APP + 1;
    internal static readonly IntPtr CheckTimer = (IntPtr)1, ToastTimer = (IntPtr)2, IconTimer = (IntPtr)3, IdleTimer = (IntPtr)4;

    static IntPtr window;                 // the only window: it gets every message and is also the toast
    static uint taskbarCreated;           // sent by Explorer when it (re)starts
    static bool capsLock;
    static bool showToasts = true;
    static int startWithWindows = -1;     // -1 = never chosen (no startup entry), 0 = disabled, 1 = enabled

    static readonly Native.WindowProc windowProc = OnMessage;       // kept here so they are never collected
    static readonly Native.WinEventProc focusProc = OnFocusChanged;

    static void Main()
    {
        IntPtr mutex = Native.CreateMutexW(IntPtr.Zero, false, @"Local\" + AppName);      // held until the app ends
        if (mutex == IntPtr.Zero || Marshal.GetLastWin32Error() == Native.ERROR_ALREADY_EXISTS)
        {
            // Already running: let the running copy say so.
            Native.PostMessageW(Native.FindWindowW(AppName, null), SecondStartMessage, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        bool firstRun = LoadSettings();
        SyncStartupEntry(false);          // puts back the startup entry that Exit removed, with the exe's current path
        ReadTheme();

        var wc = new Native.WNDCLASS();
        wc.proc = windowProc;
        wc.instance = Native.GetModuleHandleW(null);
        wc.name = AppName;
        Native.RegisterClassW(ref wc);
        taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");
        window = Native.CreateWindowExW(
            Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST,
            AppName, AppName, Native.WS_POPUP, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, wc.instance, IntPtr.Zero);

        // Lets these through if the app was started as administrator and their senders weren't.
        Native.ChangeWindowMessageFilterEx(window, taskbarCreated, Native.MSGFLT_ALLOW, IntPtr.Zero);
        Native.ChangeWindowMessageFilterEx(window, SecondStartMessage, Native.MSGFLT_ALLOW, IntPtr.Zero);

        capsLock = IsCapsLockOn();
        ShowTrayIcon();
        StartListening();
        if (firstRun)
            ShowTip(Text("Running in the notification area. Drag the icon onto the taskbar to keep it visible, and right-click it for options.",
                         "يعمل التطبيق في منطقة الإعلام. اسحب الأيقونة إلى شريط المهام لتبقى ظاهرة، وانقر عليها بزر الماوس الأيمن للخيارات."));
        Native.SetTimer(window, IdleTimer, 2000, IntPtr.Zero);

        Native.MSG msg;
        while (Native.GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0) Native.DispatchMessageW(ref msg);
    }

    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr w, IntPtr l)
    {
        switch (message)
        {
            case Native.WM_INPUT:                          // a key went down or up, in any window
                CheckCapsLock();
                CheckAgainSoon();
                break;                                     // DefWindowProc frees the unread input

            case Native.WM_TIMER:
                if (w == CheckTimer) OnCheckTimer();
                else if (w == ToastTimer) Toast.Animate();
                else if (w == IconTimer) ShowTrayIcon();
                else if (w == IdleTimer) { Native.KillTimer(window, IdleTimer); ReleaseMemory(); }
                return IntPtr.Zero;

            case TrayMessage:
                switch ((int)l & 0xFFFF)
                {
                    case Native.WM_CONTEXTMENU: ShowMenu((short)(int)w, (short)((int)w >> 16)); break;
                    case Native.NIN_SELECT:
                    case Native.NIN_KEYSELECT: Toast.Show(window, StateText(capsLock), capsLock); break;
                }
                return IntPtr.Zero;

            case SecondStartMessage:
                Toast.Show(window, Text("CapsLockPreview is already running", "CapsLockPreview يعمل بالفعل"), capsLock);
                return IntPtr.Zero;

            case Native.WM_SETTINGCHANGE:                  // also sent when the mode or the accent color changes
            case Native.WM_DWMCOLORIZATIONCOLORCHANGED:
                uint accent = Accent;
                ReadTheme();
                if (accent != Accent) ShowTrayIcon();
                goto case Native.WM_DISPLAYCHANGE;
            case Native.WM_DPICHANGED:
            case Native.WM_DISPLAYCHANGE:
                if (iconSize != TrayIconSize()) ShowTrayIcon();
                break;

            case Native.WM_DESTROY:
                RemoveTrayIcon();
                Native.PostQuitMessage(0);
                return IntPtr.Zero;

            default:
                if (message == taskbarCreated && message != 0) ShowTrayIcon();
                break;
        }
        return Native.DefWindowProcW(hwnd, message, w, l);
    }

    // Gives the memory that only starting up or drawing needed back to Windows, as the app is idle from here on.
    internal static void ReleaseMemory()
    {
        Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
    }

    // ---------- noticing a switch ----------

    static bool alwaysCheck;              // only if Windows refuses to send the events below
    static bool hiddenKeys;               // the focused window's key presses are hidden from this app
    static bool checkTimerRuns;
    static int ownLevel;

    static bool IsCapsLockOn()
    {
        return (Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0;
    }

    static void CheckCapsLock()
    {
        bool on = IsCapsLockOn();
        if (on == capsLock) return;
        capsLock = on;
        if (showToasts) Toast.Show(window, StateText(on), on);
        ShowTrayIcon();
    }

    static void StartListening()
    {
        ownLevel = IntegrityLevel(Native.GetCurrentProcess());

        var keyboard = new Native.RAWINPUTDEVICE();
        keyboard.usagePage = 1;                            // generic desktop
        keyboard.usage = 6;                                // keyboard
        keyboard.flags = Native.RIDEV_INPUTSINK;           // also while other apps are focused
        keyboard.target = window;
        bool keys = Native.RegisterRawInputDevices(ref keyboard, 1, sizeof(Native.RAWINPUTDEVICE));
        IntPtr focus = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero, focusProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        alwaysCheck = !keys || focus == IntPtr.Zero;
        OnFocusChanged(focus, 0, Native.GetForegroundWindow(), 0, 0, 0, 0);
    }

    static void OnFocusChanged(IntPtr hook, uint type, IntPtr focused, int objectId, int childId, uint thread, uint time)
    {
        hiddenKeys = alwaysCheck || (focused != IntPtr.Zero && Outranks(focused));
        CheckCapsLock();                                   // it may have switched where this app couldn't see
        if (hiddenKeys) RunCheckTimer(100);
    }

    // Another app's keyboard hook can hold a key press back for a moment, so Caps Lock may switch just after
    // Windows announces the key. One more check, however many keys are pressed until then, covers that.
    static void CheckAgainSoon()
    {
        if (!checkTimerRuns) RunCheckTimer(30);
    }

    static void RunCheckTimer(uint milliseconds)
    {
        checkTimerRuns = true;
        Native.SetTimer(window, CheckTimer, milliseconds, IntPtr.Zero);
    }

    static void OnCheckTimer()
    {
        CheckCapsLock();
        if (hiddenKeys) return;
        checkTimerRuns = false;
        Native.KillTimer(window, CheckTimer);
    }

    // True if the window's process has higher privileges than this one, or doesn't let this one look.
    static bool Outranks(IntPtr focused)
    {
        uint id;
        Native.GetWindowThreadProcessId(focused, out id);
        IntPtr process = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process == IntPtr.Zero) return true;
        int level = IntegrityLevel(process);
        Native.CloseHandle(process);
        return level > ownLevel;
    }

    static int IntegrityLevel(IntPtr process)
    {
        IntPtr token;
        if (!Native.OpenProcessToken(process, Native.TOKEN_QUERY, out token)) return int.MaxValue;
        byte* label = stackalloc byte[128];
        int size;
        bool ok = Native.GetTokenInformation(token, Native.TokenIntegrityLevel, label, 128, out size);
        Native.CloseHandle(token);
        return ok ? *(int*)(label + size - 4) : int.MaxValue;     // the level is the last part of the label
    }

    // ---------- tray ----------

    static IntPtr icon;
    static int iconSize;

    static int TrayIconSize()
    {
        uint dpi = Native.GetDpiForWindow(Native.FindWindowW("Shell_TrayWnd", null));
        return Native.GetSystemMetricsForDpi(Native.SM_CXSMICON, dpi != 0 ? dpi : 96);
    }

    static Native.NOTIFYICONDATA TrayData(uint flags)
    {
        var data = new Native.NOTIFYICONDATA();
        data.size = sizeof(Native.NOTIFYICONDATA);
        data.window = window;
        data.id = 1;
        data.flags = flags;
        return data;
    }

    // Adds the icon or updates it. At sign-in the taskbar may not be ready yet, so this retries until it works.
    static void ShowTrayIcon()
    {
        IntPtr previous = icon;
        iconSize = TrayIconSize();
        icon = Drawing.Icon(iconSize, capsLock);

        var data = TrayData(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
        data.message = TrayMessage;
        data.icon = icon;
        Copy(StateText(capsLock), data.tip, 128);

        bool shown = Native.Shell_NotifyIconW(Native.NIM_MODIFY, &data);
        if (!shown && Native.Shell_NotifyIconW(Native.NIM_ADD, &data))
        {
            shown = true;
            data.version = Native.NOTIFYICON_VERSION_4;
            Native.Shell_NotifyIconW(Native.NIM_SETVERSION, &data);
        }
        if (shown) Native.KillTimer(window, IconTimer);
        else Native.SetTimer(window, IconTimer, 2000, IntPtr.Zero);
        if (previous != IntPtr.Zero) Native.DestroyIcon(previous);
    }

    static void RemoveTrayIcon()
    {
        var data = TrayData(0);
        Native.Shell_NotifyIconW(Native.NIM_DELETE, &data);
    }

    // A Windows notification from the icon. Windows adds the app's name itself.
    static void ShowTip(string text)
    {
        var data = TrayData(Native.NIF_INFO);
        Copy(text, data.info, 256);
        Native.Shell_NotifyIconW(Native.NIM_MODIFY, &data);
    }

    static void Copy(string text, char* target, int capacity)
    {
        int n = Math.Min(text.Length, capacity - 1);
        for (int i = 0; i < n; i++) target[i] = text[i];
        target[n] = '\0';
    }

    static void ShowMenu(int x, int y)
    {
        const int ToastItem = 1, StartupItem = 2, ExitItem = 3;
        bool startup = StartsWithWindows();
        IntPtr menu = Native.CreatePopupMenu();
        Native.AppendMenuW(menu, showToasts ? Native.MF_CHECKED : 0, (IntPtr)ToastItem, Text("Show toast on switch", "إظهار إشعار عند التبديل"));
        Native.AppendMenuW(menu, startup ? Native.MF_CHECKED : 0, (IntPtr)StartupItem, Text("Start with Windows", "التشغيل مع بدء Windows"));
        Native.AppendMenuW(menu, Native.MF_SEPARATOR, IntPtr.Zero, null);
        Native.AppendMenuW(menu, 0, (IntPtr)ExitItem, Text("Exit", "خروج"));

        Native.SetForegroundWindow(window);                // so that a click elsewhere closes the menu
        uint flags = Native.TPM_RETURNCMD | Native.TPM_NONOTIFY | Native.TPM_RIGHTBUTTON | (Arabic ? Native.TPM_LAYOUTRTL : 0);
        int choice = Native.TrackPopupMenuEx(menu, flags, x, y, window, IntPtr.Zero);
        Native.PostMessageW(window, 0, IntPtr.Zero, IntPtr.Zero);
        Native.DestroyMenu(menu);

        if (choice == ToastItem)
        {
            showToasts = !showToasts;
            SaveSettings();
        }
        else if (choice == StartupItem) SetStartWithWindows(!startup);
        else if (choice == ExitItem)
        {
            SyncStartupEntry(true);                        // only here, not on sign-out or shutdown
            Native.DestroyWindow(window);
        }
    }

    // ---------- texts and theme ----------

    internal static readonly bool Arabic = (Native.GetUserDefaultUILanguage() & 0x3FF) == 1;
    const uint DefaultAccent = 0x0078D4;                   // the blue of a new Windows
    internal static bool LightTheme;
    internal static uint Accent = DefaultAccent;           // red, green, blue

    static string Text(string english, string arabic)
    {
        return Arabic ? arabic : english;
    }

    internal static string StateText(bool on)
    {
        return on ? Text("Caps Lock on", "Caps Lock مفعّل") : Text("Caps Lock off", "Caps Lock غير مفعّل");
    }

    // The toast and the menu follow the taskbar's light or dark mode, and the "on" color is Windows' accent color.
    static void ReadTheme()
    {
        object light = ReadValue(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme");
        LightTheme = light is int && (int)light != 0;

        // Eight shades, four bytes each; the fourth is the accent color itself. (The better known AccentColor
        // value is the color of title bars, which can be a different one.)
        var shades = ReadValue(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette") as byte[];
        Accent = shades != null && shades.Length >= 16 ? (uint)(shades[12] << 16 | shades[13] << 8 | shades[14]) : DefaultAccent;

        // Native menus follow the mode only when the app opts in (Windows 10 1903 and later).
        if (Environment.OSVersion.Version.Build < 18362) return;
        try { Native.SetPreferredAppMode(LightTheme ? 3 : 2); Native.FlushMenuThemes(); } catch { }     // 2 = dark, 3 = light
    }

    // ---------- start with Windows ----------
    // While the app runs, its Run entry exists (with the exe's current path) and is enabled or disabled the
    // way Task Manager's Startup tab does it, with a StartupApproved mark, so it shows there as Enabled or
    // Disabled. Only Exit removes the entry; the choice stays in the settings and the next start puts the
    // entry back, so moving or deleting the exe leaves nothing stale. The entry is first created when the
    // user ticks the option, so a first run touches no startup keys.

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    static string RunValue()
    {
        return ReadValue(RunKey, AppName) as string;
    }

    // No mark means enabled; Task Manager marks a disabled entry with an odd first byte.
    static bool MarkedDisabled()
    {
        var mark = ReadValue(ApprovedKey, AppName) as byte[];
        return mark != null && mark.Length > 0 && (mark[0] & 1) == 1;
    }

    static bool StartsWithWindows()
    {
        return RunValue() != null && !MarkedDisabled();    // read live, so Task Manager changes show
    }

    // Menu: enables or disables the entry; it stays listed in Task Manager.
    static void SetStartWithWindows(bool on)
    {
        startWithWindows = on ? 1 : 0;
        SaveSettings();
        WriteEntry(true, on);
    }

    // At start (exiting = false) and on Exit (exiting = true).
    static void SyncStartupEntry(bool exiting)
    {
        if (RunValue() != null) startWithWindows = MarkedDisabled() ? 0 : 1;   // the entry, if any, is current
        SaveSettings();
        if (startWithWindows >= 0) WriteEntry(!exiting, startWithWindows == 1);
    }

    // Writes only what differs, so an unchanged entry is never opened for writing.
    static void WriteEntry(bool exists, bool enabled)
    {
        try
        {
            string want = exists ? "\"" + Assembly.GetExecutingAssembly().Location + "\"" : null;
            if (!string.Equals(want, RunValue(), StringComparison.OrdinalIgnoreCase))
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (exists) k.SetValue(AppName, want);
                    else k.DeleteValue(AppName, false);
                }

            bool change = exists ? enabled == MarkedDisabled() : ReadValue(ApprovedKey, AppName) != null;
            if (!change) return;

            using (var k = Registry.CurrentUser.CreateSubKey(ApprovedKey))
            {
                if (exists && !enabled)
                {
                    var mark = new byte[12];               // 03 00 00 00 + when, as Task Manager writes it
                    mark[0] = 3;
                    BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(mark, 4);
                    k.SetValue(AppName, mark, RegistryValueKind.Binary);
                }
                else k.DeleteValue(AppName, false);
            }
        }
        catch { }
    }

    // ---------- settings (registry) ----------

    // Returns true on the first run (no settings yet).
    static bool LoadSettings()
    {
        object toasts = ReadValue(SettingsKey, "ShowToast"), startup = ReadValue(SettingsKey, "StartWithWindows");
        if (toasts is int) showToasts = (int)toasts != 0;
        if (startup is int) startWithWindows = (int)startup;
        return toasts == null;
    }

    static void SaveSettings()
    {
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey))
            {
                k.SetValue("ShowToast", showToasts ? 1 : 0, RegistryValueKind.DWord);
                if (startWithWindows >= 0) k.SetValue("StartWithWindows", startWithWindows, RegistryValueKind.DWord);
            }
        }
        catch { }
    }

    static object ReadValue(string key, string name)
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(key))
                return k == null ? null : k.GetValue(name);
        }
        catch { return null; }
    }
}

// The toast: the app's window, shown for a moment on the screen that is in use. It never takes focus and
// clicks go through it. Its picture exists only while it is visible.
static unsafe class Toast
{
    const int FadeInTime = 100, ShownTime = 1300, FadeOutTime = 200, FrameTime = 15;     // milliseconds
    enum Phase { Hidden, FadingIn, Shown, FadingOut }

    static IntPtr window;
    static Canvas picture;
    static Native.POINT position;
    static Phase phase;
    static int phaseStart;

    public static void Show(IntPtr appWindow, string text, bool on)
    {
        window = appWindow;
        IntPtr monitor = Native.MonitorFromWindow(Native.GetForegroundWindow(), Native.MONITOR_DEFAULTTOPRIMARY);
        var info = new Native.MONITORINFO();
        info.size = sizeof(Native.MONITORINFO);
        Native.GetMonitorInfoW(monitor, ref info);
        uint dpi, unused;
        if (Native.GetDpiForMonitor(monitor, 0, out dpi, out unused) != 0) dpi = 96;

        picture.Free();
        picture = Drawing.Toast(text, on, App.LightTheme, App.Arabic, dpi / 96f);
        Native.SetWindowTextW(window, text);

        // To the front each time, above administrators' windows and others that are always on top.
        Native.SetWindowPos(window, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        position = FreeSpot(info.work, dpi / 96f);

        bool animate = Animations();
        if (phase == Phase.Hidden)
        {
            Draw(animate ? 0 : 255);
            Native.ShowWindow(window, Native.SW_SHOWNOACTIVATE);
        }
        if (phase == Phase.FadingIn) return;               // carries on with the new picture
        if (phase == Phase.Hidden && animate) Enter(Phase.FadingIn, FrameTime);
        else
        {
            Draw(255);
            Enter(Phase.Shown, ShownTime);
        }
    }

    // On each tick of the toast's timer.
    public static void Animate()
    {
        int elapsed = unchecked(Environment.TickCount - phaseStart);
        if (phase == Phase.FadingIn)
        {
            Draw(Math.Min(255, 255 * elapsed / FadeInTime));
            if (elapsed >= FadeInTime) Enter(Phase.Shown, ShownTime);
        }
        else if (phase == Phase.Shown && Animations()) Enter(Phase.FadingOut, FrameTime);
        else if (phase == Phase.FadingOut && elapsed < FadeOutTime) Draw(255 - 255 * elapsed / FadeOutTime);
        else Hide();
    }

    static void Enter(Phase next, uint timer)
    {
        phase = next;
        phaseStart = Environment.TickCount;
        Native.SetTimer(window, App.ToastTimer, timer, IntPtr.Zero);
    }

    static void Hide()
    {
        phase = Phase.Hidden;
        Native.KillTimer(window, App.ToastTimer);
        Native.ShowWindow(window, Native.SW_HIDE);
        picture.Free();
        App.ReleaseMemory();
    }

    static void Draw(int opacity)
    {
        var size = new Native.SIZE { width = picture.Width, height = picture.Height };
        var at = position;
        var origin = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { sourceAlpha = (byte)opacity, format = Native.AC_SRC_ALPHA };
        Native.UpdateLayeredWindow(window, IntPtr.Zero, &at, &size, picture.Dc, &origin, 0, &blend, Native.ULW_ALPHA);
    }

    // Windows keeps a few windows of its own above every app: Task Manager with "Always on top", and the Start menu
    // and search, which open in the middle on Windows 11. If one is in the way, the toast goes next to the clock,
    // or else to the other side, or to the same places at the top: the first that is free, or the least covered one.
    static Native.POINT FreeSpot(Native.RECT work, float scale)
    {
        int side = (int)(8 * scale), left = work.left + side, right = work.right - picture.Width - side;
        int middle = (left + right) / 2, clock = App.Arabic ? left : right, other = left + right - clock;
        int top = work.top + side, bottom = work.bottom - picture.Height - (int)(28 * scale);
        var best = new Native.POINT();
        for (int i = 0, least = int.MaxValue; i < 6 && least > 0; i++)
        {
            var spot = new Native.POINT { x = i % 3 == 0 ? middle : i % 3 == 1 ? clock : other, y = i < 3 ? bottom : top };
            int covered = Covered(spot);
            if (covered >= least) continue;
            least = covered;
            best = spot;
        }
        return best;
    }

    // In how many of nine points another window would be in front of the toast, even though it was just brought to the
    // front. Clicks go through the toast, so this looks for the window that a click would reach, which is normally
    // somewhere behind the toast. (Going through the windows in front instead would miss the Start menu, as Windows
    // leaves it out of the list.)
    static int Covered(Native.POINT spot)
    {
        int covered = 0;
        IntPtr behind = IntPtr.Zero, inFront = IntPtr.Zero;
        for (int i = 0; i < 9; i++)
        {
            var point = new Native.POINT { x = spot.x + picture.Width * (1 + i % 3 * 4) / 10, y = spot.y + picture.Height * (1 + i / 3) / 4 };
            IntPtr hit = Native.GetAncestor(Native.WindowFromPoint(point), Native.GA_ROOT), next = window;
            if (hit == IntPtr.Zero || hit == behind) continue;
            if (hit != inFront)
            {
                for (int n = 0; n < 5000 && next != IntPtr.Zero && next != hit; n++) next = Native.GetWindow(next, Native.GW_HWNDNEXT);
                if (next == hit) { behind = hit; continue; }
                inFront = hit;
            }
            covered++;
        }
        return covered;
    }

    // The "Show animations in Windows" setting.
    static bool Animations()
    {
        int on;
        return !Native.SystemParametersInfoW(Native.SPI_GETCLIENTAREAANIMATION, 0, out on, 0) || on != 0;
    }
}

// What the icon and the toast look like.
static unsafe class Drawing
{
    const uint Gray = 0x787878, White = 0xFFFFFF, Black = 0;

    // The toast, with room for its shadow around it. scale 1 = 96 DPI.
    public static Canvas Toast(string text, bool on, bool light, bool rightToLeft, float scale)
    {
        IntPtr font = Font((int)(15 * scale + 0.5f), 600);
        // Always wide enough for both states, so it doesn't change size when Caps Lock is pressed twice.
        int textWidth = Math.Max(Measure(text, font), Math.Max(Measure(App.StateText(true), font), Measure(App.StateText(false), font)));

        int shadow = (int)(20 * scale), height = (int)(52 * scale), tile = (int)(28 * scale);
        int padding = (height - tile) / 2, gap = (int)(11 * scale), end = (int)(18 * scale);
        int width = padding + tile + gap + textWidth + end;
        float line = Math.Max(1, (int)scale), radius = 10 * scale;

        var c = new Canvas(width + 2 * shadow, height + 2 * shadow);
        c.Fill(shadow, shadow + 4 * scale, width, height, radius, 30 * scale, 0, light ? 0.28f : 0.55f);
        c.Fill(shadow, shadow, width, height, radius, 1, light ? 0xD9D9D9u : 0x4A4A4Au, 1);
        c.Fill(shadow + line, shadow + line, width - 2 * line, height - 2 * line, radius - line, 1, light ? 0xFBFBFBu : 0x2B2B2Bu, 1);

        int tileX = rightToLeft ? shadow + width - padding - tile : shadow + padding;
        int textX = rightToLeft ? shadow + end : tileX + tile + gap;
        Tile(c, tileX, shadow + padding, tile, on);

        var mask = new Canvas(textWidth, height);
        mask.Text(text, font, Native.DT_VCENTER | (rightToLeft ? Native.DT_RIGHT | Native.DT_RTLREADING : 0));
        c.Stamp(mask, textX, shadow, light ? 0x1B1B1Bu : White);
        mask.Free();
        Native.DeleteObject(font);
        return c;
    }

    public static IntPtr Icon(int size, bool on)
    {
        var c = new Canvas(size, size);
        Tile(c, 0, 0, size, on);
        IntPtr result = c.ToIcon();
        c.Free();
        return result;
    }

    // An A on the accent color when Caps Lock is on, an a on gray when it's off.
    public static void Tile(Canvas c, int x, int y, int size, bool on)
    {
        int margin = (int)(size * 0.03f);
        c.Fill(x + margin, y + margin, size - 2 * margin, size - 2 * margin, size * 0.22f, 1, on ? App.Accent : Gray, 1);

        IntPtr font = Font((int)(size * (on ? 0.86f : 0.98f) + 0.5f), 700);
        var mask = new Canvas(2 * size, 2 * size);
        mask.Text(on ? "A" : "a", font, Native.DT_VCENTER | Native.DT_CENTER);
        // Centered by what is visible of the letter, not by the font's line height.
        int left, top, right, bottom;
        mask.Bounds(out left, out top, out right, out bottom);
        c.Stamp(mask, x + (size - left - right) / 2, y + (size - top - bottom) / 2, on && IsLight(App.Accent) ? Black : White);
        mask.Free();
        Native.DeleteObject(font);
    }

    // Microsoft's rule for whether black text is easier to read on a color than white text.
    static bool IsLight(uint color)
    {
        return 5 * (color >> 8 & 255) + 2 * (color >> 16 & 255) + (color & 255) > 8 * 128;
    }

    static IntPtr Font(int pixels, int weight)
    {
        return Native.CreateFontW(-pixels, 0, 0, 0, weight, 0, 0, 0, Native.DEFAULT_CHARSET, 0, 0, Native.ANTIALIASED_QUALITY, 0,
            weight == 600 ? "Segoe UI Semibold" : "Segoe UI");
    }

    static int Measure(string text, IntPtr font)
    {
        IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero), previous = Native.SelectObject(dc, font);
        var box = new Native.RECT();
        Native.DrawTextW(dc, text, text.Length, ref box, Native.DT_CALCRECT | Native.DT_SINGLELINE | Native.DT_NOPREFIX);
        Native.SelectObject(dc, previous);
        Native.DeleteDC(dc);
        return box.right;
    }
}

// A picture in memory: 32 bits per pixel, with the colors already multiplied by the alpha, as Windows wants it.
unsafe struct Canvas
{
    public readonly IntPtr Dc;
    public readonly int Width, Height;
    public readonly uint* Pixels;
    readonly IntPtr bitmap, previous;

    public Canvas(int width, int height)
    {
        Width = width;
        Height = height;
        var header = new Native.BITMAPINFOHEADER { size = sizeof(Native.BITMAPINFOHEADER), width = width, height = -height, planes = 1, bitCount = 32 };
        uint* bits;
        Dc = Native.CreateCompatibleDC(IntPtr.Zero);
        bitmap = Native.CreateDIBSection(Dc, &header, 0, &bits, IntPtr.Zero, 0);
        previous = Native.SelectObject(Dc, bitmap);
        Pixels = bits;
        if (bits == null) Width = Height = 0;              // out of memory: draw nothing instead of crashing
    }

    public void Free()
    {
        if (Dc == IntPtr.Zero) return;
        Native.SelectObject(Dc, previous);
        Native.DeleteObject(bitmap);
        Native.DeleteDC(Dc);
        this = new Canvas();
    }

    // Fills a rounded rectangle. softness 1 gives a smooth edge; more than that blurs it into a shadow.
    public void Fill(float x, float y, float width, float height, float radius, float softness, uint color, float opacity)
    {
        float halfWidth = width / 2, halfHeight = height / 2, centerX = x + halfWidth, centerY = y + halfHeight;
        int left = Math.Max(0, (int)(x - softness)), right = Math.Min(Width, (int)(x + width + softness) + 1);
        int top = Math.Max(0, (int)(y - softness)), bottom = Math.Min(Height, (int)(y + height + softness) + 1);
        for (int row = top; row < bottom; row++)
            for (int column = left; column < right; column++)
            {
                // Distance to the shape's edge, negative inside.
                float dx = Math.Abs(column + 0.5f - centerX) - halfWidth + radius;
                float dy = Math.Abs(row + 0.5f - centerY) - halfHeight + radius;
                float distance = (dx > 0 && dy > 0 ? (float)Math.Sqrt(dx * dx + dy * dy) : Math.Max(dx, dy)) - radius;

                float cover = 0.5f - distance / softness;
                if (cover <= 0) continue;
                if (cover > 1) cover = 1;
                if (softness > 1) cover = cover * cover * (3 - 2 * cover);
                Blend(Pixels + row * Width + column, color, (uint)(cover * opacity * 255 + 0.5f));
            }
    }

    // White text on black, to be used as the mask in Stamp.
    public void Text(string text, IntPtr font, uint alignment)
    {
        IntPtr old = Native.SelectObject(Dc, font);
        Native.SetBkMode(Dc, Native.TRANSPARENT);
        Native.SetTextColor(Dc, 0xFFFFFF);
        var box = new Native.RECT { right = Width, bottom = Height };
        Native.DrawTextW(Dc, text, text.Length, ref box, alignment | Native.DT_SINGLELINE | Native.DT_NOPREFIX);
        Native.GdiFlush();
        Native.SelectObject(Dc, old);
    }

    // Paints a color through a mask made with Text.
    public void Stamp(Canvas mask, int x, int y, uint color)
    {
        for (int row = Math.Max(0, -y); row < mask.Height && row + y < Height; row++)
            for (int column = Math.Max(0, -x); column < mask.Width && column + x < Width; column++)
                Blend(Pixels + (row + y) * Width + column + x, color, mask.Pixels[row * mask.Width + column] & 0xFF);
    }

    // The part of a mask that isn't empty.
    public void Bounds(out int left, out int top, out int right, out int bottom)
    {
        left = Width; top = Height; right = 0; bottom = 0;
        for (int row = 0; row < Height; row++)
            for (int column = 0; column < Width; column++)
            {
                if ((Pixels[row * Width + column] & 0xFF) < 64) continue;
                left = Math.Min(left, column); right = Math.Max(right, column + 1);
                top = Math.Min(top, row); bottom = Math.Max(bottom, row + 1);
            }
    }

    static void Blend(uint* pixel, uint color, uint alpha)
    {
        uint under = *pixel, rest = 255 - alpha;
        uint a = alpha + ((under >> 24) * rest + 127) / 255;
        uint r = ((color >> 16 & 255) * alpha + (under >> 16 & 255) * rest + 127) / 255;
        uint g = ((color >> 8 & 255) * alpha + (under >> 8 & 255) * rest + 127) / 255;
        uint b = ((color & 255) * alpha + (under & 255) * rest + 127) / 255;
        *pixel = a << 24 | r << 16 | g << 8 | b;
    }

    public IntPtr ToIcon()
    {
        for (int i = 0; i < Width * Height; i++)           // icons want the colors as they were before the alpha
        {
            uint p = Pixels[i], a = p >> 24;
            if (a == 0 || a == 255) continue;
            uint r = Math.Min(255, (p >> 16 & 255) * 255 / a), g = Math.Min(255, (p >> 8 & 255) * 255 / a), b = Math.Min(255, (p & 255) * 255 / a);
            Pixels[i] = a << 24 | r << 16 | g << 8 | b;
        }
        Native.SelectObject(Dc, previous);
        byte* empty = stackalloc byte[Height * ((Width + 15) / 16 * 2)];
        var info = new Native.ICONINFO { isIcon = 1, color = bitmap };
        info.mask = Native.CreateBitmap(Width, Height, 1, 1, empty);
        IntPtr result = Native.CreateIconIndirect(ref info);
        Native.DeleteObject(info.mask);
        return result;
    }
}

[SuppressUnmanagedCodeSecurity]
static unsafe class Native
{
    public const uint WM_DESTROY = 0x2, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E, WM_INPUT = 0xFF, WM_TIMER = 0x113, WM_DPICHANGED = 0x2E0, WM_DWMCOLORIZATIONCOLORCHANGED = 0x320, WM_APP = 0x8000;
    public const int WM_CONTEXTMENU = 0x7B, NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401;
    public const uint WS_POPUP = 0x80000000, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, GW_HWNDNEXT = 2, GA_ROOT = 2;
    public static readonly IntPtr HWND_TOPMOST = (IntPtr)(-1);
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, VK_CAPITAL = 0x14, SM_CXSMICON = 49, TokenIntegrityLevel = 25, ERROR_ALREADY_EXISTS = 183;
    public const uint RIDEV_INPUTSINK = 0x100, EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 8;
    public const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4, NOTIFYICON_VERSION_4 = 4;
    public const uint NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
    public const uint MF_CHECKED = 0x8, MF_SEPARATOR = 0x800, TPM_RIGHTBUTTON = 0x2, TPM_NONOTIFY = 0x80, TPM_RETURNCMD = 0x100, TPM_LAYOUTRTL = 0x8000;
    public const uint MONITOR_DEFAULTTOPRIMARY = 1, MSGFLT_ALLOW = 1, SPI_GETCLIENTAREAANIMATION = 0x1042, ULW_ALPHA = 2;
    public const uint DT_CENTER = 0x1, DT_RIGHT = 0x2, DT_VCENTER = 0x4, DT_SINGLELINE = 0x20, DT_CALCRECT = 0x400, DT_NOPREFIX = 0x800, DT_RTLREADING = 0x20000;
    public const uint DEFAULT_CHARSET = 1, ANTIALIASED_QUALITY = 4;
    public const int TRANSPARENT = 1;
    public const byte AC_SRC_ALPHA = 1;

    public delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    public delegate void WinEventProc(IntPtr hook, uint type, IntPtr window, int objectId, int childId, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct WNDCLASS { public uint style; public WindowProc proc; public int classExtra, windowExtra; public IntPtr instance, icon, cursor, background; public string menu, name; }
    public struct POINT { public int x, y; }
    public struct SIZE { public int width, height; }
    public struct RECT { public int left, top, right, bottom; }
    public struct MSG { public IntPtr window; public uint message; public IntPtr w, l; public uint time; public POINT point; }
    public struct RAWINPUTDEVICE { public ushort usagePage, usage; public uint flags; public IntPtr target; }
    public struct MONITORINFO { public int size; public RECT monitor, work; public uint flags; }
    public struct BLENDFUNCTION { public byte op, flags, sourceAlpha, format; }
    public struct BITMAPINFOHEADER { public int size, width, height; public ushort planes, bitCount; public uint compression, imageSize; public int xPerMeter, yPerMeter; public uint colorsUsed, colorsImportant; }
    public struct ICONINFO { public int isIcon, hotspotX, hotspotY; public IntPtr mask, color; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int size; public IntPtr window; public uint id, flags, message; public IntPtr icon; public fixed char tip[128];
        public uint state, stateMask; public fixed char info[256]; public uint version; public fixed char infoTitle[64];
        public uint infoFlags; public Guid guid; public IntPtr balloonIcon;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] public static extern IntPtr CreateMutexW(IntPtr security, bool own, string name);
    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);
    [DllImport("kernel32.dll")] public static extern ushort GetUserDefaultUILanguage();
    [DllImport("advapi32.dll")] public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll")] public static extern bool GetTokenInformation(IntPtr token, int kind, byte* info, int length, out int needed);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern ushort RegisterClassW(ref WNDCLASS wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern IntPtr CreateWindowExW(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetMessageW(out MSG msg, IntPtr window, uint min, uint max);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool PostMessageW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr status);
    [DllImport("user32.dll")] public static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern IntPtr FindWindowW(string className, string title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern bool SetWindowTextW(IntPtr window, string text);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window, uint relation);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] public static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr callback);
    [DllImport("user32.dll")] public static extern bool KillTimer(IntPtr window, IntPtr id);
    [DllImport("user32.dll")] public static extern short GetKeyState(int key);
    [DllImport("user32.dll")] public static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE device, int count, int size);
    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string text);
    [DllImport("user32.dll")] public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr window, IntPtr exclude);
    [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr window, uint fallback);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint update);
    [DllImport("user32.dll")] public static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, POINT* position, SIZE* size, IntPtr source, POINT* origin, uint key, BLENDFUNCTION* blend, uint flags);
    [DllImport("user32.dll")] public static extern IntPtr CreateIconIndirect(ref ICONINFO info);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] public static extern int DrawTextW(IntPtr dc, string text, int length, ref RECT box, uint format);

    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, BITMAPINFOHEADER* info, uint usage, uint** bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, byte* bits);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll")] public static extern int SetBkMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] public static extern uint SetTextColor(IntPtr dc, uint color);
    [DllImport("gdi32.dll")] public static extern bool GdiFlush();

    [DllImport("shell32.dll", ExactSpelling = true)] public static extern bool Shell_NotifyIconW(uint message, NOTIFYICONDATA* data);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] public static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] public static extern void FlushMenuThemes();
}
