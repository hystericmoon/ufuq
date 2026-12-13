using System.Runtime.InteropServices;

namespace Ufuq.App.Platform;

/// <summary>CoreAudio COM wrapper for system speaker volume/mute and default microphone mute.</summary>
internal static class AudioEndpointService
{
    private static readonly Guid IidAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly object LockObj = new();

    private static IMMDeviceEnumerator? _enumerator;
    private static IMMDevice? _speakerDevice;
    private static IAudioEndpointVolume? _speakerEp;
    private static IMMDevice? _micDevice;
    private static IAudioEndpointVolume? _micEp;
    private static volatile bool _speakerDirty = true;
    private static volatile bool _micDirty = true;
    private static NotificationClient? _notifyClient;
    private static VolumeCallback? _volumeCallback;
    private static volatile Action<double, bool>? _volumeHandler;
    private static volatile bool _volumeCallbackRegistered;

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject { }

    [ComImport]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string? pwstrDeviceId, uint dwNewState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string? pwstrDeviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string? pwstrDeviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? pwstrDefaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string? pwstrDeviceId, IntPtr key);
    }

    [ComImport]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr pNotify);
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient pClient);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient pClient);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback pNotify);
        [PreserveSig] int GetChannelCount(out uint pnChannelCount);
        [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
        [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class NotificationClient : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string? pwstrDeviceId, uint dwNewState)
        {
            _speakerDirty = true;
            _micDirty = true;
            return 0;
        }
        public int OnDeviceAdded(string? pwstrDeviceId) => 0;
        public int OnDeviceRemoved(string? pwstrDeviceId)
        {
            _speakerDirty = true;
            _micDirty = true;
            return 0;
        }
        public int OnPropertyValueChanged(string? pwstrDeviceId, IntPtr key) => 0;

        public int OnDefaultDeviceChanged(int flow, int role, string? pwstrDefaultDeviceId)
        {
            if (role == 1) // eMultimedia
            {
                if (flow == 0) _speakerDirty = true;
                else if (flow == 1) _micDirty = true;
            }
            return 0;
        }
    }

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr pNotify)
        {
            if (pNotify == IntPtr.Zero) return 0;
            try
            {
                var muted = Marshal.ReadInt32(pNotify, 16) != 0;
                var volume = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(pNotify, 20));
                if (!float.IsFinite(volume)) return 0;
                var handler = _volumeHandler;
                handler?.Invoke(Math.Clamp(volume, 0f, 1f), muted);
            }
            catch { }
            return 0;
        }
    }

    /// <summary>
    /// CoreAudio COM objects and callbacks run exclusively on MTA threads so UI STA apartment
    /// messages and cross-apartment RCW teardown never race or throw RPC_E_WRONG_THREAD.
    /// </summary>
    private static T RunOnMta<T>(Func<T> action, T fallback)
    {
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            try { return action(); }
            catch { return fallback; }
        }
        try
        {
            var task = Task.Run(action);
            return task.Wait(1000) ? task.Result : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    public static bool SetSpeakerVolumeCallback(Action<double, bool>? handler)
    {
        return RunOnMta(() =>
        {
            lock (LockObj)
            {
                _volumeHandler = handler;
                if (handler is null)
                {
                    UnregisterVolumeCallbackLocked();
                    return false;
                }
                return EnsureSpeakerCallbackLocked();
            }
        }, false);
    }

    public static bool EnsureSpeakerBound()
    {
        return RunOnMta(() =>
        {
            lock (LockObj)
            {
                try
                {
                    if (_speakerDirty || _speakerEp is null)
                    {
                        GetOrCreateEndpointLocked(capture: false);
                    }
                    return _volumeCallbackRegistered;
                }
                catch
                {
                    ReleaseEndpointLocked(capture: false);
                    return false;
                }
            }
        }, false);
    }

    public static (double? Volume, bool? Muted) ReadSpeaker()
    {
        return WithEndpoint(capture: false, ep =>
        {
            if (ep.GetMasterVolumeLevelScalar(out var vol) != 0) throw new COMException("GetMasterVolumeLevelScalar failed");
            if (ep.GetMute(out var muted) != 0) throw new COMException("GetMute failed");
            var safeVol = float.IsFinite(vol) ? (double?)Math.Clamp(vol, 0f, 1f) : null;
            return (safeVol, (bool?)muted);
        }, (null, null));
    }

    public static bool SetSpeakerVolume(double level)
    {
        return WithEndpoint(capture: false, ep =>
        {
            var ctx = Guid.Empty;
            var hr = ep.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0.0, 1.0), ref ctx);
            if (hr != 0) throw new COMException("SetMasterVolumeLevelScalar failed", hr);
            return true;
        }, false);
    }

    public static bool ToggleSpeakerMute()
    {
        return WithEndpoint(capture: false, ep =>
        {
            if (ep.GetMute(out var muted) != 0) throw new COMException("GetMute failed");
            var ctx = Guid.Empty;
            if (ep.SetMute(!muted, ref ctx) != 0) throw new COMException("SetMute failed");
            return true;
        }, false);
    }

    public static (bool CanMute, bool IsMuted) ReadMicMute()
    {
        return WithEndpoint(capture: true, ep =>
        {
            if (ep.GetMute(out var muted) != 0) throw new COMException("GetMute failed");
            return (true, muted);
        }, (false, false));
    }

    public static bool ToggleMicMute()
    {
        return WithEndpoint(capture: true, ep =>
        {
            if (ep.GetMute(out var muted) != 0) throw new COMException("GetMute failed");
            var ctx = Guid.Empty;
            if (ep.SetMute(!muted, ref ctx) != 0) throw new COMException("SetMute failed");
            return true;
        }, false);
    }

    public static void ReleaseAll()
    {
        _volumeHandler = null;
        _ = RunOnMta(() =>
        {
            lock (LockObj)
            {
                ReleaseEndpointLocked(capture: false);
                ReleaseEndpointLocked(capture: true);
                ReleaseEnumeratorLocked();
            }
            return true;
        }, false);
    }

    private static T WithEndpoint<T>(bool capture, Func<IAudioEndpointVolume, T> action, T fallback)
    {
        return RunOnMta(() =>
        {
            lock (LockObj)
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        var ep = GetOrCreateEndpointLocked(capture);
                        if (ep is null) return fallback;
                        return action(ep);
                    }
                    catch
                    {
                        ReleaseEndpointLocked(capture);
                        if (attempt == 1)
                        {
                            ReleaseEnumeratorLocked();
                        }
                    }
                }
                return fallback;
            }
        }, fallback);
    }

    private static IAudioEndpointVolume? GetOrCreateEndpointLocked(bool capture)
    {
        if (_enumerator is null)
        {
            _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            _notifyClient ??= new NotificationClient();
            try { _enumerator.RegisterEndpointNotificationCallback(_notifyClient); } catch { }
        }

        if (capture)
        {
            if (!_micDirty && _micEp is not null) return _micEp;
            ReleaseEndpointLocked(capture: true);
            _micDirty = false;
            if (_enumerator.GetDefaultAudioEndpoint(1, 1, out var dev) != 0 || dev is null) return null;
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var activated) != 0 || activated is not IAudioEndpointVolume ep)
            {
                ReleaseCom(ref dev);
                return null;
            }
            _micDevice = dev;
            _micEp = ep;
            return ep;
        }
        else
        {
            if (!_speakerDirty && _speakerEp is not null) return _speakerEp;
            ReleaseEndpointLocked(capture: false);
            _speakerDirty = false;
            if (_enumerator.GetDefaultAudioEndpoint(0, 1, out var dev) != 0 || dev is null) return null;
            var iid = IidAudioEndpointVolume;
            if (dev.Activate(ref iid, 23, IntPtr.Zero, out var activated) != 0 || activated is not IAudioEndpointVolume ep)
            {
                ReleaseCom(ref dev);
                return null;
            }
            _speakerDevice = dev;
            _speakerEp = ep;
            if (_volumeHandler is not null) EnsureSpeakerCallbackLocked();
            return ep;
        }
    }

    private static bool EnsureSpeakerCallbackLocked()
    {
        if (_volumeCallbackRegistered && !_speakerDirty && _speakerEp is not null) return true;
        var ep = _speakerEp ?? GetOrCreateEndpointLocked(capture: false);
        if (ep is null) return false;
        try
        {
            _volumeCallback ??= new VolumeCallback();
            if (ep.RegisterControlChangeNotify(_volumeCallback) == 0)
            {
                _volumeCallbackRegistered = true;
                return true;
            }
        }
        catch { }
        return false;
    }

    private static void UnregisterVolumeCallbackLocked()
    {
        if (_volumeCallbackRegistered && _speakerEp is not null && _volumeCallback is not null)
        {
            try { _speakerEp.UnregisterControlChangeNotify(_volumeCallback); } catch { }
        }
        _volumeCallbackRegistered = false;
    }

    private static void ReleaseEndpointLocked(bool capture)
    {
        if (capture)
        {
            _micDirty = true;
            ReleaseCom(ref _micEp);
            ReleaseCom(ref _micDevice);
        }
        else
        {
            _speakerDirty = true;
            UnregisterVolumeCallbackLocked();
            ReleaseCom(ref _speakerEp);
            ReleaseCom(ref _speakerDevice);
        }
    }

    private static void ReleaseEnumeratorLocked()
    {
        if (_enumerator is not null)
        {
            if (_notifyClient is not null)
            {
                try { _enumerator.UnregisterEndpointNotificationCallback(_notifyClient); } catch { }
            }
            ReleaseCom(ref _enumerator);
        }
    }

    private static void ReleaseCom<T>(ref T? obj) where T : class
    {
        if (obj is not null)
        {
            try
            {
                if (Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
            }
            catch { }
            obj = null;
        }
    }
}
