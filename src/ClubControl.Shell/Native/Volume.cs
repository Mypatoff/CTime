using System;
using System.Runtime.InteropServices;

namespace ClubControl.Shell.Native;

/// <summary>The main volume of the PC (Windows Core Audio). Every call asks for the current device, so plugging in a headset just works.</summary>
public static class Volume
{
    /// <summary>0-100 and muted or not; null when the PC has no sound device.</summary>
    public static (int Percent, bool Muted)? Get()
    {
        try
        {
            var volume = Open();
            Check(volume.GetMasterVolumeLevelScalar(out var level));
            Check(volume.GetMute(out var muted));
            return ((int)Math.Round(level * 100), muted);
        }
        catch (COMException)
        {
            return null;
        }
    }

    public static void Set(int percent) => Change(volume =>
    {
        var context = Guid.Empty;
        Check(volume.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref context));
    });

    public static void SetMuted(bool muted) => Change(volume =>
    {
        var context = Guid.Empty;
        Check(volume.SetMute(muted, ref context));
    });

    private static void Change(Action<IAudioEndpointVolume> change)
    {
        try
        {
            change(Open());
        }
        catch (COMException)
        {
            // No sound device (any more).
        }
    }

    private static IAudioEndpointVolume Open()
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Check(devices.GetDefaultAudioEndpoint(0 /* playback */, 1 /* games, music */, out var device));
        var id = typeof(IAudioEndpointVolume).GUID;
        Check(device.Activate(ref id, 1 /* in this process */, IntPtr.Zero, out var volume));
        return (IAudioEndpointVolume)volume;
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator { }

    // The methods must stay in Windows' order, also those not used here. The ones after the last used method are left out.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid interfaceId, int classContext, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out int count);
        [PreserveSig] int SetMasterVolumeLevel(float decibel, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float decibel);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(int channel, float decibel, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(int channel, out float decibel);
        [PreserveSig] int GetChannelVolumeLevelScalar(int channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
