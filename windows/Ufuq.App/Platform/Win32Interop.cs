using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Ufuq.App.Platform;

internal static class NativeWin32
{
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int GWL_WNDPROC = -4;
    public const long WS_BORDER = 0x00800000L;
    public const long WS_DLGFRAME = 0x00400000L;
    public const long WS_CAPTION = WS_BORDER | WS_DLGFRAME;
    public const long WS_THICKFRAME = 0x00040000L;
    public const long WS_MINIMIZEBOX = 0x00020000L;
    public const long WS_MAXIMIZEBOX = 0x00010000L;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_APPWINDOW = 0x00040000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    private const int DWMWA_NCRENDERING_POLICY = 2;
    private const uint DWMNCRP_DISABLED = 1;
    private const int DWMWA_USE_HOSTBACKDROPBRUSH = 17;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const uint DWMWCP_DONOTROUND = 1;
    private const uint DWMWCP_ROUND = 2;
    private const int DWMWA_BORDER_COLOR = 34;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;
    private const int DWMWA_VISIBLE_FRAME_BORDER_THICKNESS = 35;

    [StructLayout(LayoutKind.Sequential)]
    public struct MARGINS
    {
        public int cxLeftWidth;
        public int cxRightWidth;
        public int cyTopHeight;
        public int cyBottomHeight;
    }

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;

    public const int WM_NCCALCSIZE = 0x0083;
    public const int WM_ACTIVATE = 0x0006;
    public const int WA_INACTIVE = 0;
    public const int WM_DISPLAYCHANGE = 0x007E;
    public const int WM_DPICHANGED = 0x02E0;
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int WM_COMMAND = 0x0111;
    public const int WM_USER = 0x0400;
    public const int WM_TRAYICON = WM_USER + 42;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONUP = 0x0205;

    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }

    public delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    public delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    public sealed record DisplayMonitor(IntPtr Handle, RECT WorkArea, bool IsPrimary);

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT lpPoint);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll")] public static extern IntPtr CallWindowProcW(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out bool pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookExW(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint esFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll")] public static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);
    [DllImport("user32.dll")] public static extern bool TrackPopupMenu(IntPtr hMenu, uint uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);
    [DllImport("user32.dll")] public static extern bool DestroyMenu(IntPtr hMenu);
    [DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string lpszFormat);
    [DllImport("user32.dll")] public static extern bool EmptyClipboard();
    [DllImport("user32.dll")] public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr hMem);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref uint pvAttribute, int cbAttribute);
    [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();
    [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
    }

    public static void ConfigureBorderlessDwm(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

            uint ncrp = DWMNCRP_DISABLED;
            DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(uint));

            uint corner = DWMWCP_DONOTROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(uint));

            uint borderNone = DWMWA_COLOR_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));

            uint borderThickness = 0;
            DwmSetWindowAttribute(hwnd, DWMWA_VISIBLE_FRAME_BORDER_THICKNESS, ref borderThickness, sizeof(uint));

            uint hostBackdrop = 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_HOSTBACKDROPBRUSH, ref hostBackdrop, sizeof(uint));

            var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch { }
    }

    public static void ConfigureNotchToolWindow(IntPtr hwnd, bool focusable)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

            var exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TOOLWINDOW;
            exStyle &= ~WS_EX_APPWINDOW;
            if (focusable) exStyle &= ~WS_EX_NOACTIVATE;
            else exStyle |= WS_EX_NOACTIVATE;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch { }
    }

    public static IntPtr LoadAppIcon(int size = 16)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Ufuq.ico");
            if (File.Exists(path))
            {
                const uint IMAGE_ICON = 1;
                const uint LR_LOADFROMFILE = 0x0010;
                var h = LoadImageW(IntPtr.Zero, path, IMAGE_ICON, size, size, LR_LOADFROMFILE);
                if (h != IntPtr.Zero) return h;
            }
        }
        catch { }
        return LoadIconW(IntPtr.Zero, new IntPtr(32512));
    }

    public static void ConfigureRoundedDwm(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_BORDER | WS_DLGFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX);
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

            uint corner = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(uint));

            uint borderNone = DWMWA_COLOR_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderNone, sizeof(uint));

            uint borderThickness = 0;
            DwmSetWindowAttribute(hwnd, DWMWA_VISIBLE_FRAME_BORDER_THICKNESS, ref borderThickness, sizeof(uint));

            var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
        }
        catch { }
    }

    public static void SleepDisplay(IntPtr hwnd)
    {
        const uint WM_SYSCOMMAND = 0x0112;
        const int SC_MONITORPOWER = 0xF170;
        var target = hwnd != IntPtr.Zero ? hwnd : new IntPtr(0xFFFF);
        SendMessageW(target, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
    }

    public static void SleepDisplay() => SleepDisplay(new IntPtr(0xFFFF));

    private const string NotificationsKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
    private const string ToastsEnabledValue = "NOC_GLOBAL_SETTING_TOASTS_ENABLED";

    public static bool IsDoNotDisturbActive()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NotificationsKeyPath, writable: false);
            var val = key?.GetValue(ToastsEnabledValue);
            return val is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetDoNotDisturb(bool active)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(NotificationsKeyPath, writable: true);
            if (key is null) return false;
            key.SetValue(ToastsEnabledValue, active ? 0 : 1, RegistryValueKind.DWord);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ToggleDoNotDisturb()
    {
        var next = !IsDoNotDisturbActive();
        SetDoNotDisturb(next);
        return next;
    }

    public static IReadOnlyList<DisplayMonitor> EnumerateMonitors()
    {
        var list = new List<DisplayMonitor>();
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfoW(hMon, ref info))
                {
                    list.Add(new DisplayMonitor(hMon, info.rcWork, (info.dwFlags & 1) != 0));
                }
                return true;
            }, IntPtr.Zero);
        }
        catch { }
        return list;
    }

    public static RECT MonitorWorkAreaForHandle(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero) return PrimaryMonitorWorkArea();
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(hMonitor, ref info) ? info.rcWork : PrimaryMonitorWorkArea();
    }

    public static (long BytesReceived, long BytesSent) ReadNetworkTotals()
    {
        long rx = 0;
        long tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
        }
        catch { }
        return (rx, tx);
    }

    public static string FormatBytesPerSec(double bytesPerSec)
    {
        if (!double.IsFinite(bytesPerSec) || bytesPerSec <= 0) return "0 KB/s";
        if (bytesPerSec >= 1024 * 1024) return $"{bytesPerSec / (1024 * 1024):F1} MB/s";
        return $"{Math.Max(1, (int)Math.Round(bytesPerSec / 1024.0))} KB/s";
    }

    public static bool AnimationsEnabled() =>
        SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) ? enabled : true;

    public static void SetStayAwake(bool active) =>
        SetThreadExecutionState(active ? (ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) : ES_CONTINUOUS);

    public static RECT PrimaryMonitorBounds()
    {
        var mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, 1);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(mon, ref info)
            ? info.rcMonitor
            : new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
    }

    public static RECT MonitorWorkAreaAt(int x, int y)
    {
        const uint MONITOR_DEFAULTTONEAREST = 2;
        var mon = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(mon, ref info)
            ? info.rcWork
            : new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    }

    public static RECT PrimaryMonitorWorkArea()
    {
        const uint MONITOR_DEFAULTTOPRIMARY = 1;
        var mon = MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(mon, ref info)
            ? info.rcWork
            : new RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
    }

    public static RECT MonitorWorkAreaForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return PrimaryMonitorWorkArea();
        const uint MONITOR_DEFAULTTONEAREST = 2;
        var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfoW(mon, ref info)
            ? info.rcWork
            : PrimaryMonitorWorkArea();
    }

    public static uint GetDpiForMonitorAt(int x, int y)
    {
        try
        {
            const uint MONITOR_DEFAULTTONEAREST = 2;
            const int MDT_EFFECTIVE_DPI = 0;
            var mon = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX;
            }
        }
        catch { }
        return 96;
    }

    public static (double CpuPercent, double RamPercent) ReadSystemStats(ref ulong prevIdle, ref ulong prevTotal)
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        var ram = GlobalMemoryStatusEx(ref mem) ? mem.dwMemoryLoad : 0.0;

        var cpu = 0.0;
        if (GetSystemTimes(out var idleFt, out var kernFt, out var userFt))
        {
            var idle = ((ulong)idleFt.dwHighDateTime << 32) | idleFt.dwLowDateTime;
            var kern = ((ulong)kernFt.dwHighDateTime << 32) | kernFt.dwLowDateTime;
            var user = ((ulong)userFt.dwHighDateTime << 32) | userFt.dwLowDateTime;
            var total = kern + user;
            if (prevTotal > 0 && total > prevTotal)
            {
                var dIdle = idle - prevIdle;
                var dTotal = total - prevTotal;
                cpu = Math.Clamp((1.0 - (double)dIdle / dTotal) * 100.0, 0.0, 100.0);
            }
            prevIdle = idle;
            prevTotal = total;
        }
        return (cpu, ram);
    }

    private static readonly Lazy<uint> FmtExcludeMonitor = new(() => RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"));
    private static readonly Lazy<uint> FmtCanIncludeHistory = new(() => RegisterClipboardFormatW("CanIncludeInClipboardHistory"));
    private static readonly Lazy<uint> FmtViewerIgnore = new(() => RegisterClipboardFormatW("Clipboard Viewer Ignore"));

    private static bool IsSensitiveClipboardLocked()
    {
        var exFmt = FmtExcludeMonitor.Value;
        if (exFmt != 0 && IsClipboardFormatAvailable(exFmt)) return true;

        var ignFmt = FmtViewerIgnore.Value;
        if (ignFmt != 0 && IsClipboardFormatAvailable(ignFmt)) return true;

        var histFmt = FmtCanIncludeHistory.Value;
        if (histFmt != 0 && IsClipboardFormatAvailable(histFmt))
        {
            var h = GetClipboardData(histFmt);
            if (h != IntPtr.Zero)
            {
                var ptr = GlobalLock(h);
                if (ptr != IntPtr.Zero)
                {
                    try
                    {
                        var allowed = Marshal.ReadInt32(ptr);
                        if (allowed == 0) return true;
                    }
                    finally
                    {
                        GlobalUnlock(h);
                    }
                }
            }
        }
        return false;
    }

    public static string? TryReadClipboardText(int maxBytes = 512 * 1024)
    {
        if (!OpenClipboard(IntPtr.Zero)) return null;
        try
        {
            if (IsSensitiveClipboardLocked()) return null;
            const uint CF_UNICODETEXT = 13;
            var h = GetClipboardData(CF_UNICODETEXT);
            if (h == IntPtr.Zero) return null;
            var size = (ulong)GlobalSize(h).ToUInt64();
            if (size < 2 || size > (ulong)maxBytes) return null;
            var ptr = GlobalLock(h);
            if (ptr == IntPtr.Zero) return null;
            try
            {
                var maxChars = (int)(size / 2);
                var raw = Marshal.PtrToStringUni(ptr, maxChars);
                if (raw is null) return null;
                var nul = raw.IndexOf('\0');
                return nul >= 0 ? raw[..nul] : raw;
            }
            finally
            {
                GlobalUnlock(h);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static void TryWriteClipboardText(string text)
    {
        if (!OpenClipboard(IntPtr.Zero)) return;
        try
        {
            const uint CF_UNICODETEXT = 13;
            const uint GMEM_MOVEABLE = 0x0002;
            EmptyClipboard();
            var bytes = Encoding.Unicode.GetBytes(text + "\0");
            var hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes.Length);
            if (hMem == IntPtr.Zero) return;
            var ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return;
            }
            try
            {
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
            }
            finally
            {
                GlobalUnlock(hMem);
            }
            if (SetClipboardData(CF_UNICODETEXT, hMem) == IntPtr.Zero)
            {
                GlobalFree(hMem);
            }
        }
        catch { }
        finally
        {
            CloseClipboard();
        }
    }
}

internal static class LaunchAtLogin
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Ufuq";

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;
            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe)) key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission failures.
        }
    }
}

/// <summary>Global Win+Alt+Space hook using WH_KEYBOARD_LL (zero external dependencies).</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_SPACE = 0x20;

    private readonly Action _onChord;
    private readonly NativeWin32.HookProc _proc;
    private IntPtr _hook;
    private bool _winDown;
    private bool _altDown;
    private bool _spaceDown;

    public GlobalHotkey(Action onChord)
    {
        _onChord = onChord;
        _proc = Callback;
    }

    public void Start()
    {
        if (_hook != IntPtr.Zero) return;
        var mod = NativeWin32.GetModuleHandleW(null);
        _hook = NativeWin32.SetWindowsHookExW(WH_KEYBOARD_LL, _proc, mod, 0);
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var vk = Marshal.ReadInt32(lParam);
                var msg = wParam.ToInt32();
                var down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
                var up = msg is WM_KEYUP or WM_SYSKEYUP;

                if (down || up)
                {
                    if (vk is VK_LWIN or VK_RWIN) _winDown = down;
                    else if (vk is VK_LMENU or VK_RMENU) _altDown = down;
                    else if (vk == VK_SPACE)
                    {
                        if (up)
                        {
                            _spaceDown = false;
                        }
                        else if (!_spaceDown)
                        {
                            _spaceDown = true;
                            if (_winDown && _altDown) _onChord();
                        }
                    }
                }
            }
        }
        catch { }
        return NativeWin32.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            NativeWin32.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}

internal static class WindowHelpers
{
    public static void SizeAndClampToWorkArea(Microsoft.UI.Xaml.Window window, double idealDipW, double idealDipH)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        var dpi = hwnd != IntPtr.Zero ? NativeWin32.GetDpiForWindow(hwnd) : 0u;
        NativeWin32.RECT work;
        if (hwnd != IntPtr.Zero)
        {
            work = NativeWin32.MonitorWorkAreaForWindow(hwnd);
        }
        else if (NativeWin32.GetCursorPos(out var pt))
        {
            work = NativeWin32.MonitorWorkAreaAt(pt.X, pt.Y);
            if (dpi == 0) dpi = NativeWin32.GetDpiForMonitorAt(pt.X, pt.Y);
        }
        else
        {
            work = NativeWin32.PrimaryMonitorWorkArea();
        }
        if (dpi == 0)
        {
            dpi = NativeWin32.GetDpiForMonitorAt((work.Left + work.Right) / 2, (work.Top + work.Bottom) / 2);
        }

        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var workW = Math.Max(320, work.Right - work.Left);
        var workH = Math.Max(240, work.Bottom - work.Top);
        var workDipW = workW / scale;
        var workDipH = workH / scale;

        var clampedDipW = Math.Max(260.0, Math.Min(idealDipW, workDipW - 32.0));
        var clampedDipH = Math.Max(180.0, Math.Min(idealDipH, workDipH - 32.0));

        var pxW = Math.Min(workW, (int)Math.Ceiling(clampedDipW * scale));
        var pxH = Math.Min(workH, (int)Math.Ceiling(clampedDipH * scale));
        var pxX = work.Left + Math.Max(0, (workW - pxW) / 2);
        var pxY = work.Top + Math.Max(0, (workH - pxH) / 2);

        window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(pxX, pxY, pxW, pxH));
    }
}
