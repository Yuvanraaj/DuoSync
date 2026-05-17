using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace DualBluetoothAudio.Audio;

// Uses the undocumented Windows IPolicyConfig COM interface (same as EarTrumpet / AudioSwitcher).
// Requires the COM class {870AF99C} to be available in AudioSes.dll, which it is on Win 10/11.
internal static class AudioPolicyConfig
{
    public static string? GetDefaultDeviceId()
    {
        try
        {
            using var e = new MMDeviceEnumerator();
            return e.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID;
        }
        catch { return null; }
    }

    /// <summary>Returns null on success, or an error message on failure.</summary>
    public static string? SetDefaultDevice(string deviceId)
    {
        try
        {
            // Use Type.GetTypeFromCLSID so the CLR calls CoCreateInstance with CLSCTX_ALL,
            // which allows activation of out-of-process COM servers (audiodg.exe).
            var clsid = new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9");
            var type = Type.GetTypeFromCLSID(clsid, throwOnError: true)!;
            var obj = Activator.CreateInstance(type) ?? throw new InvalidOperationException("CreateInstance returned null");
            var config = (IPolicyConfig)obj;
            config.SetDefaultEndpoint(deviceId, ERole.eConsole);
            config.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            config.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

internal enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

// Vtable order must exactly match the Windows COM interface — do not reorder.
[ComImport]
[Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string dev, IntPtr pp);
    [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string dev, bool bDefault, IntPtr pp);
    [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string dev);
    [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string dev, IntPtr pFmt, IntPtr pMix);
    [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string dev, bool bDefault, IntPtr pDef, IntPtr pMin);
    [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string dev, IntPtr pPeriod);
    [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string dev, IntPtr pMode);
    [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string dev, IntPtr mode);
    [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string dev, bool bFx, IntPtr key, IntPtr pv);
    [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string dev, bool bFx, IntPtr key, IntPtr pv);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string dev, ERole role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string dev, bool bVisible);
}
