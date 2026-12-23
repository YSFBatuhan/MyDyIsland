using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace MyDyIsland;

/// <summary>
/// Mikrofonu Windows düzeyinde kapatıp açar; bu yüzden bütün uygulamalarda birden geçerlidir.
/// Durum başka yerden değişirse Windows haber verir, düzenli kontrol yapılmaz.
/// </summary>
internal sealed class MicSwitch : IAudioEndpointVolumeCallback, IMMNotificationClient
{
    private const int Capture = 1, Communications = 2, Active = 1, AllContexts = 23;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly HashSet<string> _mutedByUs = [];
    private IMMDeviceEnumerator? _devices;
    private IAudioEndpointVolume? _volume;
    private string? _deviceId;

    public bool IsMuted { get; private set; }
    public event Action? Changed;

    public void Start()
    {
#if !DEMO
        if (_devices is not null) return;
        Try(() =>
        {
            _devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            _devices.RegisterEndpointNotificationCallback(this);
            Attach();
        });
#endif
    }

    /// <returns>Mikrofon yoksa ya da değiştirilemediyse false.</returns>
    public bool Toggle()
    {
#if DEMO
        SetState(!IsMuted);
        return true;
#else
        var mute = !IsMuted;
        var done = false;
        // Uygulamalar varsayılan dışında bir mikrofon kullanıyor olabilir; kapatırken hepsi kapanır.
        foreach (var (id, volume) in Microphones())
        {
            Try(() =>
            {
                var context = Guid.Empty;
                volume.GetMute(out var already);
                // Açarken yalnızca bizim kapattıklarımız ve kullanılan mikrofon açılır; başka nedenle kapalı olana dokunulmaz.
                if (mute ? already : !_mutedByUs.Contains(id) && id != _deviceId) return;
                volume.SetMute(mute, ref context);
                if (mute) _mutedByUs.Add(id);
                if (id == _deviceId) done = true;
            });
        }

        if (!mute) _mutedByUs.Clear();
        if (done) SetState(mute);
        return done;
#endif
    }

    /// <summary>Ada kapanırken mikrofon kapalı unutulmasın diye bizim kapattıklarımız açılır.</summary>
    public void Stop()
    {
        if (_mutedByUs.Count > 0)
        {
            foreach (var (id, volume) in Microphones())
            {
                if (!_mutedByUs.Contains(id)) continue;
                var context = Guid.Empty;
                Try(() => volume.SetMute(false, ref context));
            }
        }

        Try(() => _volume?.UnregisterControlChangeNotify(this));
        Try(() => _devices?.UnregisterEndpointNotificationCallback(this));
        (_volume, _devices, _deviceId) = (null, null, null);
    }

    private List<(string Id, IAudioEndpointVolume Volume)> Microphones()
    {
        var found = new List<(string, IAudioEndpointVolume)>();
        Try(() =>
        {
            if (_devices is null) return;
            _devices.EnumAudioEndpoints(Capture, Active, out var list);
            list.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                list.Item(i, out var device);
                Try(() =>
                {
                    device.GetId(out var id);
                    found.Add((id, VolumeOf(device)));
                });
            }
        });
        return found;
    }

    private static IAudioEndpointVolume VolumeOf(IMMDevice device)
    {
        var type = typeof(IAudioEndpointVolume).GUID;
        device.Activate(ref type, AllContexts, 0, out var volume);
        return (IAudioEndpointVolume)volume;
    }

    private void Attach() => Try(() =>
    {
        if (_devices is null) return;
        if (_devices.GetDefaultAudioEndpoint(Capture, Communications, out var device) != 0 || device is null)
        {
            Try(() => _volume?.UnregisterControlChangeNotify(this));
            (_volume, _deviceId) = (null, null);
            SetState(false);
            return;
        }

        device.GetId(out var id);
        if (id == _deviceId) return;
        Try(() => _volume?.UnregisterControlChangeNotify(this));
        (_volume, _deviceId) = (VolumeOf(device), id);
        _volume.RegisterControlChangeNotify(this);
        _volume.GetMute(out var muted);
        // Mikrofon kapalıyken kulaklık takılırsa yeni mikrofon da kapalı başlar; ses habersizce açılmaz.
        if (_mutedByUs.Count > 0 && !muted)
        {
            var context = Guid.Empty;
            _volume.SetMute(true, ref context);
            _mutedByUs.Add(id);
            muted = true;
        }

        SetState(muted);
    });

    private void SetState(bool muted)
    {
        if (IsMuted == muted) return;
        IsMuted = muted;
        Changed?.Invoke();
    }

    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (AudioWatcher.IsAudioFault(e))
        {
            // Mikrofon tam o anda çıkarılmış ya da sürücüsü desteklemiyor olabilir.
        }
    }

    // ---- Windows'un başka iş parçacığından yaptığı çağrılar ----

    int IAudioEndpointVolumeCallback.OnNotify(nint data)
    {
        var muted = Marshal.ReadInt32(data, 16) != 0;
        _dispatcher.BeginInvoke(() =>
        {
            if (!muted && _deviceId is not null) _mutedByUs.Remove(_deviceId); // Başka yerden açıldı; artık bizim sorumluluğumuzda değil.
            SetState(muted);
        });
        return 0;
    }

    int IMMNotificationClient.OnDefaultDeviceChanged(int flow, int role, string? id)
    {
        if (flow == Capture && role == Communications) _dispatcher.BeginInvoke(Attach);
        return 0;
    }

    int IMMNotificationClient.OnDeviceStateChanged(string id, int state) => 0;
    int IMMNotificationClient.OnDeviceAdded(string id) => 0;
    int IMMNotificationClient.OnDeviceRemoved(string id) => 0;
    int IMMNotificationClient.OnPropertyValueChanged(string id, PropertyKey key) => 0;
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    void GetCount(out int count);
    void Item(int index, out IMMDevice device);
}
