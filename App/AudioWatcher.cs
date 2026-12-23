using System.Runtime.InteropServices;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Ana ses seviyesini ve ses aygıtı değişimini Windows'tan haber alarak izler, seviyeyi değiştirir.</summary>
internal sealed class AudioWatcher : IAudioEndpointVolumeCallback, IMMNotificationClient
{
    private const int Render = 0, Multimedia = 1, AllContexts = 23, Headphones = 3, Headset = 5;
    private static readonly PropertyKey KindName = new(new("a45c254e-df1c-4efd-8020-67d146a850e0"), 2);
    private static readonly PropertyKey AdapterName = new(new("026e516e-b814-414b-83cd-856d6fef4822"), 2);
    private static readonly PropertyKey FormFactor = new(new("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private IMMDeviceEnumerator? _devices;
    private IAudioEndpointVolume? _volume;
    private string? _deviceId;

    public double Level { get; private set; }
    public bool IsMuted { get; private set; }
    public bool IsAvailable => _volume is not null;

    public event Action? VolumeChanged;
    public event Action<string, bool>? DeviceChanged;

    /// <summary>Aygıt o anda çıkarılmış ya da sürücüsü bu isteği desteklemiyor olabilir; ikisi de adayı düşürmemeli.</summary>
    internal static bool IsAudioFault(Exception e) => e is COMException or InvalidCastException or NotImplementedException;

    public void Start()
    {
        if (_devices is not null) return;
        try
        {
            _devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _devices.RegisterEndpointNotificationCallback(this);
            Attach(announce: false);
        }
        catch (Exception e) when (IsAudioFault(e))
        {
            // Ses hizmeti kapalı; ada sessiz çalışır.
        }
    }

    public void Stop()
    {
        Detach();
        _deviceId = null;
        try
        {
            _devices?.UnregisterEndpointNotificationCallback(this);
        }
        catch (Exception e) when (IsAudioFault(e))
        {
            // Hizmet zaten gitmiş.
        }

        _devices = null;
    }

    public void SetLevel(double level)
    {
        try
        {
            var context = Guid.Empty;
            _volume?.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref context);
            if (IsMuted && level > 0) _volume?.SetMute(false, ref context);
        }
        catch (Exception e) when (IsAudioFault(e))
        {
            // Aygıt tam bu anda çıkarıldı; yenisi için haber gelecek.
        }
    }

    private void Attach(bool announce)
    {
        if (_devices is null) return;
        try
        {
            if (_devices.GetDefaultAudioEndpoint(Render, Multimedia, out var device) != 0 || device is null)
            {
                Detach();
                _deviceId = null;
                return;
            }

            device.GetId(out var id);
            if (id == _deviceId) return;
            Detach();
            _deviceId = id;

            var type = typeof(IAudioEndpointVolume).GUID;
            device.Activate(ref type, AllContexts, 0, out var volume);
            _volume = (IAudioEndpointVolume)volume;
            _volume.RegisterControlChangeNotify(this);
            _volume.GetMasterVolumeLevelScalar(out var level);
            _volume.GetMute(out var muted);
            (Level, IsMuted) = (level, muted);
            if (announce) Announce(device);
        }
        catch (Exception e) when (IsAudioFault(e))
        {
            _volume = null;
        }
    }

    private void Detach()
    {
        try
        {
            _volume?.UnregisterControlChangeNotify(this);
        }
        catch (Exception e) when (IsAudioFault(e))
        {
            // Aygıt çıkarılmış.
        }

        _volume = null;
    }

    private void Announce(IMMDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        var isHeadphones = ReadNumber(store, FormFactor) is Headphones or Headset;
        DeviceChanged?.Invoke(AudioDeviceName.Pick(ReadText(store, KindName), ReadText(store, AdapterName), isHeadphones), isHeadphones);
    }

    private static string ReadText(IPropertyStore store, PropertyKey key)
    {
        if (store.GetValue(ref key, out var value) != 0) return "";
        var text = value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; // VT_LPWSTR
        PropVariantClear(ref value);
        return text;
    }

    private static int ReadNumber(IPropertyStore store, PropertyKey key) =>
        store.GetValue(ref key, out var value) == 0 && value.Type == 19 ? (int)value.Pointer : -1; // VT_UI4

    // ---- Windows'un başka iş parçacığından yaptığı çağrılar ----

    int IAudioEndpointVolumeCallback.OnNotify(nint data)
    {
        var (muted, level) = (Marshal.ReadInt32(data, 16) != 0, BitConverter.Int32BitsToSingle(Marshal.ReadInt32(data, 20)));
        _dispatcher.BeginInvoke(() =>
        {
            if (Math.Abs(Level - level) < 0.001 && IsMuted == muted) return;
            (Level, IsMuted) = (level, muted);
            VolumeChanged?.Invoke();
        });
        return 0;
    }

    int IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id)
    {
        if (flow == Render && role == Multimedia) _dispatcher.BeginInvoke(() => Attach(announce: true));
        return 0;
    }

    int IMMNotificationClient.OnDeviceStateChanged(string id, int state) => 0;
    int IMMNotificationClient.OnDeviceAdded(string id) => 0;
    int IMMNotificationClient.OnDeviceRemoved(string id) => 0;
    int IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) => 0;

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal readonly struct PropertyKey(Guid set, int id)
{
    public readonly Guid Set = set;
    public readonly int Id = id;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort Type;
    private readonly ushort _r1, _r2, _r3;
    public nint Pointer;
    private readonly nint _extra;
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    void RegisterEndpointNotificationCallback(IMMNotificationClient client);
    void UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(ref Guid type, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    void OpenPropertyStore(int access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out int state);
}

[ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    void GetCount(out int count);
    void GetAt(int index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    void SetValue(ref PropertyKey key, ref PropVariant value);
    void Commit();
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    void RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    void UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    void GetChannelCount(out int count);
    void SetMasterVolumeLevel(float decibels, ref Guid context);
    void SetMasterVolumeLevelScalar(float level, ref Guid context);
    void GetMasterVolumeLevel(out float decibels);
    void GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel(int channel, float decibels, ref Guid context);
    void SetChannelVolumeLevelScalar(int channel, float level, ref Guid context);
    void GetChannelVolumeLevel(int channel, out float decibels);
    void GetChannelVolumeLevelScalar(int channel, out float level);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
    void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
}

[ComVisible(true), Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolumeCallback
{
    [PreserveSig] int OnNotify(nint data);
}

[ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMNotificationClient
{
    [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
    [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
    [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
    [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PropertyKey key);
}
