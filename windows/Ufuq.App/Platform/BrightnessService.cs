using System.Runtime.InteropServices;

namespace Ufuq.App.Platform;

/// <summary>
/// Reads display brightness natively without external NuGet dependencies:
/// 1) Internal laptop/tablet LCD via \\.\LCD (IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS)
/// 2) Fallback to external monitor DDC/CI via dxva2.dll
/// </summary>
internal static class BrightnessService
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x00230498;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_BRIGHTNESS
    {
        public byte ucDisplayPolicy;
        public byte ucACBrightness;
        public byte ucDCBrightness;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public IntPtr hPhysicalMonitor;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szPhysicalMonitorDescription;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        out DISPLAY_BRIGHTNESS lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint dwPhysicalMonitorArraySize, [Out] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetMonitorBrightness(IntPtr hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PHYSICAL_MONITOR[] pPhysicalMonitorArray);

    private static bool _lcdFailed;
    private static bool _ddcFailed;

    /// <summary>Returns normalized brightness in [0.0, 1.0], or null if unsupported.</summary>
    public static double? ReadBrightness()
    {
        if (!_lcdFailed)
        {
            var lcd = TryReadInternalLcd();
            if (lcd is double v) return v;
            _lcdFailed = true;
        }

        if (!_ddcFailed)
        {
            var ddc = TryReadDdcPrimary();
            if (ddc is double v) return v;
            _ddcFailed = true;
        }

        return null;
    }

    private static double? TryReadInternalLcd()
    {
        IntPtr handle = InvalidHandleValue;
        try
        {
            handle = CreateFileW(
                @"\\.\LCD",
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                0,
                IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == InvalidHandleValue) return null;

            var ok = DeviceIoControl(
                handle,
                IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS,
                IntPtr.Zero,
                0,
                out var brightness,
                (uint)Marshal.SizeOf<DISPLAY_BRIGHTNESS>(),
                out _,
                IntPtr.Zero);
            if (!ok) return null;

            var onAc = !NativeWin32.GetSystemPowerStatus(out var pwr) || pwr.ACLineStatus != 0;
            var raw = onAc ? brightness.ucACBrightness : brightness.ucDCBrightness;
            return Math.Clamp(raw / 100.0, 0.0, 1.0);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (handle != IntPtr.Zero && handle != InvalidHandleValue)
            {
                try { CloseHandle(handle); } catch { }
            }
        }
    }

    private static double? TryReadDdcPrimary()
    {
        PHYSICAL_MONITOR[]? monitors = null;
        uint count = 0;
        try
        {
            var hMon = NativeWin32.MonitorFromPoint(new NativeWin32.POINT { X = 0, Y = 0 }, 1);
            if (hMon == IntPtr.Zero) return null;
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, out count) || count == 0 || count > 8) return null;

            monitors = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(hMon, count, monitors)) return null;

            if (GetMonitorBrightness(monitors[0].hPhysicalMonitor, out var min, out var cur, out var max) && max > min)
            {
                return Math.Clamp((cur - min) / (double)(max - min), 0.0, 1.0);
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (monitors is not null && count > 0)
            {
                try { DestroyPhysicalMonitors(count, monitors); } catch { }
            }
        }
    }
}
