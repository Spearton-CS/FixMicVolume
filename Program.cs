//V2

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

unsafe
{
    int hr = Imports.CoInitializeEx(null, CoInit.Multithreaded);
    if (hr < 0 && hr != unchecked((int)0x80010106)) // RPC_E_CHANGED_MODE
        Marshal.ThrowExceptionForHR(hr);
}

StreamWriter logWriter;
try
{
    if (File.Exists("FixMicVolume.log")) File.Move("FixMicVolume.log", "FixMicVolume.old.log", true);
    logWriter = new(File.Open("FixMicVolume.log", FileMode.Create, FileAccess.Write, FileShare.Read), System.Text.Encoding.UTF8)
    {
        AutoFlush = true
    };
}
catch
{
    logWriter = StreamWriter.Null;
}

float fixVolume = 1f;
try
{

}
catch (Exception ex)
{
    fixVolume = 1f;
    logWriter.WriteLine($"FixMicVolume.volume.txt can't be readen: {ex}");
}

logWriter.WriteLine($"Mic volume will be fixed at {(int)(fixVolume * 100)}%.");
logWriter.WriteLine("To close console press Ctrl+C\r\n");

ReEnterWork:;
try
{
    using var enumerator = new ComScope<IMMDeviceEnumerator>(Imports.CreateDeviceEnumerator());

    enumerator.Value.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia, out var rawMic);
    using var defaultMicrophone = new ComScope<IMMDevice>(rawMic);

    string currentId = Imports.GetDeviceId(defaultMicrophone.Value);
    string friendlyName = Imports.GetFriendlyName(defaultMicrophone.Value);

    IAudioEndpointVolume rawVolume;
    unsafe
    {
        defaultMicrophone.Value.Activate(Imports.IidIAudioEndpointVolume, ClsCtx.All, null, out rawVolume);
    }
    using var endpointVolume = new ComScope<IAudioEndpointVolume>(rawVolume);

    logWriter.WriteLine($"Device under control: {friendlyName}");
    logWriter.WriteLine("Monitoring is started\r\n");

    int sleptMs = 0;
    while (true)
    {
        if ((sleptMs % 1000) == 0)
        {
            defaultMicrophone.Value.GetState(out var state);
            if (state is not DeviceState.Active)
            {
                logWriter.WriteLine($"Device.State isn't active: {state}. Sleep for a sec");
                Thread.Sleep(1000);
                goto ReEnterWork;
            }
        }

        if (sleptMs == 5000)
        {
            sleptMs = 0;
            enumerator.Value.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia, out var rawNewMic);
            using var newDefaultMicrophone = new ComScope<IMMDevice>(rawNewMic);
            if (currentId != Imports.GetDeviceId(newDefaultMicrophone.Value))
                goto ReEnterWork;
        }

        endpointVolume.Value.GetMasterVolumeLevelScalar(out float volume);
        if (volume <= (fixVolume - 0.05f) || volume >= (fixVolume + 0.05f))
        {
            logWriter.WriteLine($"[{DateTime.Now:dd:hh:mm:ss}] Fix volume from {(int)(volume * 100)}% to {(int)(fixVolume * 100)}%");
            unsafe
            {
                endpointVolume.Value.SetMasterVolumeLevelScalar(fixVolume, null);
            }
        }

        Thread.Sleep(500);
        sleptMs += 500;
    }
}
catch (COMException ex)
{
    logWriter.WriteLine($"\r\nDevice access exception. Make sure, that mic is plugged and available.\nExpected exception: {ex.Message}");
    logWriter.Dispose();
}
catch (Exception ex)
{
    logWriter.WriteLine($"\r\nUnexpected exception: {ex.Message}");
    logWriter.Dispose();
}

internal static unsafe partial class Imports
{
    public static readonly Guid ClsidMMDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    public static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    [LibraryImport("ole32.dll")]
    public static partial int CoInitializeEx(void* pvReserved, CoInit dwCoInit);

    [LibraryImport("ole32.dll")]
    public static partial int CoCreateInstance(
        in Guid rclsid,
        void* pUnkOuter,
        ClsCtx dwClsContext,
        in Guid riid,
        [MarshalUsing(typeof(ComInterfaceMarshaller<IMMDeviceEnumerator>))] out IMMDeviceEnumerator ppv);

    [LibraryImport("ole32.dll")]
    public static partial void CoTaskMemFree(void* pv);

    [LibraryImport("ole32.dll")]
    public static partial int PropVariantClear(ref PropVariant pvar);

    public static IMMDeviceEnumerator CreateDeviceEnumerator()
    {
        int hr = CoCreateInstance(ClsidMMDeviceEnumerator, null, ClsCtx.All, IidIMMDeviceEnumerator, out var enumerator);
        Marshal.ThrowExceptionForHR(hr);
        return enumerator;
    }

    public static string GetDeviceId(IMMDevice device)
    {
        device.GetId(out char* ptr);
        try { return new string(ptr); }
        finally { CoTaskMemFree(ptr); }
    }

    public static string GetFriendlyName(IMMDevice device)
    {
        device.OpenPropertyStore(StgmAccess.Read, out var store);
        using var _ = new ComScope<IPropertyStore>(store);
        store.GetValue(PropertyKey.DeviceFriendlyName, out var pv);
        try { return pv.Vt == VarEnum.LpWStr && pv.PwszVal != null ? new string(pv.PwszVal) : "<Unknown>"; }
        finally { PropVariantClear(ref pv); }
    }
}

internal readonly struct ComScope<T>(T value) : IDisposable where T : class
{
    public T Value { get; } = value;
    public void Dispose() => (Value as ComObject)?.FinalRelease();
}

[Flags]
internal enum CoInit : uint
{
    Multithreaded = 0x0,
    ApartmentThreaded = 0x2,
}

[Flags]
internal enum ClsCtx : uint
{
    InprocServer = 0x1,
    InprocHandler = 0x2,
    LocalServer = 0x4,
    RemoteServer = 0x10,
    All = InprocServer | InprocHandler | LocalServer | RemoteServer,
}

internal enum DataFlow : uint
{
    Render = 0,
    Capture = 1,
    All = 2,
}

internal enum Role : uint
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

[Flags]
internal enum DeviceState : uint
{
    Active = 0x1,
    Disabled = 0x2,
    NotPresent = 0x4,
    Unplugged = 0x8,
    All = 0xF,
}

internal enum StgmAccess : uint
{
    Read = 0x0,
}

internal enum VarEnum : ushort
{
    LpWStr = 31,
}

[StructLayout(LayoutKind.Sequential)]
internal readonly struct PropertyKey(Guid fmtid, uint pid)
{
    public readonly Guid Fmtid = fmtid;
    public readonly uint Pid = pid;

    public static readonly PropertyKey DeviceFriendlyName =
        new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal unsafe struct PropVariant
{
    [FieldOffset(0)] public VarEnum Vt;
    [FieldOffset(8)] public char* PwszVal;
}

[GeneratedComInterface]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
internal unsafe partial interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(DataFlow dataFlow, DeviceState dwStateMask, out void* ppDevices);
    void GetDefaultAudioEndpoint(DataFlow dataFlow, Role role, out IMMDevice ppEndpoint);
}

[GeneratedComInterface]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
internal unsafe partial interface IMMDevice
{
    void Activate(in Guid iid, ClsCtx dwClsCtx, PropVariant* pActivationParams, out IAudioEndpointVolume ppInterface);
    void OpenPropertyStore(StgmAccess stgmAccess, out IPropertyStore ppProperties);
    void GetId(out char* ppstrId);
    void GetState(out DeviceState pdwState);
}

[GeneratedComInterface]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal partial interface IPropertyStore
{
    void GetCount(out uint cProps);
    void GetAt(uint iProp, out PropertyKey pkey);
    void GetValue(in PropertyKey key, out PropVariant pv);
}

[GeneratedComInterface]
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
internal unsafe partial interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify(void* pNotify);
    void UnregisterControlChangeNotify(void* pNotify);
    void GetChannelCount(out uint pnChannelCount);
    void SetMasterVolumeLevel(float fLevelDB, Guid* pguidEventContext);
    void SetMasterVolumeLevelScalar(float fLevel, Guid* pguidEventContext);
    void GetMasterVolumeLevel(out float pfLevelDB);
    void GetMasterVolumeLevelScalar(out float pfLevel);
}