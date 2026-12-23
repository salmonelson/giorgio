using System.Runtime.InteropServices;

namespace Giorgio.Interop;

/// <summary>Dźwięk poszczególnych aplikacji, ten sam co w mikserze głośności Windows.</summary>
/// <remarks>Kolejność metod musi odpowiadać interfejsom systemowym, także tych nieużywanych.</remarks>
internal static class CoreAudio
{
    public const int Render = 0;
    public const int ActiveDevices = 1;
    public const uint ClsCtxAll = 23;
    public const int SessionActive = 1;
    public const int SessionExpired = 2;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class DeviceEnumerator;

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    public interface IDeviceEnumerator
    {
        IDeviceCollection EnumAudioEndpoints(int flow, int states);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    public interface IDeviceCollection
    {
        int GetCount();
        IDevice Item(int index);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    public interface IDevice
    {
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object Activate(in Guid interfaceId, uint context, IntPtr parameters);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    public interface ISessionManager
    {
        void GetAudioSessionControl(IntPtr sessionId, uint flags, out IntPtr control);
        void GetSimpleAudioVolume(IntPtr sessionId, uint flags, out IntPtr volume);
        ISessionEnumerator GetSessionEnumerator();
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    public interface ISessionEnumerator
    {
        int GetCount();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object GetSession(int index);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
    public interface ISessionControl
    {
        int GetState();
        void GetDisplayName(out IntPtr name);
        void SetDisplayName(IntPtr name, IntPtr context);
        void GetIconPath(out IntPtr path);
        void SetIconPath(IntPtr path, IntPtr context);
        void GetGroupingParam(out Guid group);
        void SetGroupingParam(in Guid group, IntPtr context);
        void RegisterAudioSessionNotification(IntPtr events);
        void UnregisterAudioSessionNotification(IntPtr events);
        void GetSessionIdentifier(out IntPtr id);
        void GetSessionInstanceIdentifier(out IntPtr id);
        // Dla sesji dzielonej przez kilka procesów wynik jest poprawny mimo kodu innego niż S_OK.
        [PreserveSig] int GetProcessId(out uint processId);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
    public interface ISimpleVolume
    {
        void SetMasterVolume(float level, IntPtr context);
        float GetMasterVolume();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, IntPtr context);
        [return: MarshalAs(UnmanagedType.Bool)]
        bool GetMute();
    }
}
