using System.Runtime.InteropServices;

namespace Ufuq.App.Platform;

/// <summary>CoreAudio COM wrapper for system speaker volume/mute and default microphone mute.</summary>
internal static class AudioEndpointService
{
    private static readonly Guid IidAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid id, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    public static (double? Volume, bool? Muted) ReadSpeaker()
    {
        return WithEndpoint(capture: false, ep =>
        {
            ep.GetMasterVolumeLevelScalar(out var vol);
            ep.GetMute(out var muted);
            return ((double?)Math.Clamp(vol, 0f, 1f), (bool?)muted);
        }, (null, null));
    }

    public static bool SetSpeakerVolume(double level)
    {
        return WithEndpoint(capture: false, ep =>
        {
            var ctx = Guid.Empty;
            ep.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0.0, 1.0), ref ctx);
            return true;
        }, false);
    }

    public static bool ToggleSpeakerMute()
    {
        return WithEndpoint(capture: false, ep =>
        {
            ep.GetMute(out var muted);
            var ctx = Guid.Empty;
            ep.SetMute(!muted, ref ctx);
            return true;
        }, false);
    }

    public static (bool CanMute, bool IsMuted) ReadMicMute()
    {
        return WithEndpoint(capture: true, ep =>
        {
            ep.GetMute(out var muted);
            return (true, muted);
        }, (false, false));
    }

    public static bool ToggleMicMute()
    {
        return WithEndpoint(capture: true, ep =>
        {
            ep.GetMute(out var muted);
            var ctx = Guid.Empty;
            ep.SetMute(!muted, ref ctx);
            return true;
        }, false);
    }

    private static T WithEndpoint<T>(bool capture, Func<IAudioEndpointVolume, T> action, T fallback)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        object? activated = null;
        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            var dataFlow = capture ? 1 : 0; // eCapture=1, eRender=0
            if (enumerator.GetDefaultAudioEndpoint(dataFlow, 1, out device) != 0 || device is null)
                return fallback;
            var iid = IidAudioEndpointVolume;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out activated) != 0 || activated is not IAudioEndpointVolume ep)
                return fallback;
            return action(ep);
        }
        catch
        {
            return fallback;
        }
        finally
        {
            if (activated is not null && Marshal.IsComObject(activated)) Marshal.ReleaseComObject(activated);
            if (device is not null && Marshal.IsComObject(device)) Marshal.ReleaseComObject(device);
            if (enumerator is not null && Marshal.IsComObject(enumerator)) Marshal.ReleaseComObject(enumerator);
        }
    }
}
