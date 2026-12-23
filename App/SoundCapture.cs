using System.Diagnostics;
using System.Runtime.InteropServices;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Video kaydı sürerken bilgisayarın çaldığı sesi ve istenirse mikrofonu alıp karıştırır.</summary>
internal sealed class SoundCapture : IDisposable
{
    private const int Render = 0, Microphone = 1, Multimedia = 1, Communications = 2, AllContexts = 23;
    private const int Loopback = 0x20000, Convert = unchecked((int)0x80000000), GoodConversion = 0x08000000;
    private const int SilentPacket = 2, WrongTime = 4;
    private const int TicksPerSecond = 10_000_000;

    private readonly (int Flow, int Role, int Flags)[] _wanted;
    private readonly AudioTimeline _timeline;
    private readonly ManualResetEventSlim _stop = new();
    private readonly TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _thread;
    private long _origin = -1;

    private sealed class Source
    {
        public required string DeviceId;
        public required IAudioClient Client;
        public required IAudioCaptureClient Capture;
    }

    public SoundCapture(bool computer, bool microphone)
    {
        var wanted = new List<(int, int, int)>();
        if (computer) wanted.Add((Render, Multimedia, Loopback));
        if (microphone) wanted.Add((Microphone, Communications, 0));
        _wanted = [.. wanted];
        _timeline = new AudioTimeline(_wanted.Length);
        _thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Kayıt sesi" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    /// <summary>En az bir ses kaynağı açılabildiyse true.</summary>
    public Task<bool> ReadyAsync() => _ready.Task;

    /// <summary>Videonun ilk karesiyle çağrılır; sesin sıfır noktası burasıdır.</summary>
    public void Begin() => Interlocked.Exchange(ref _origin, Now());

    public void Read(Span<short> output) => _timeline.Read(output);

    private static long Now() => (long)(Stopwatch.GetTimestamp() * ((double)TicksPerSecond / Stopwatch.Frequency));

    private void Run()
    {
        var sources = new Source?[_wanted.Length];
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            for (var i = 0; i < sources.Length; i++) sources[i] = Open(devices, i);
            _ready.TrySetResult(sources.Any(s => s is not null));
            for (var round = 1; !_stop.Wait(15); round++)
            {
                for (var i = 0; i < sources.Length; i++)
                {
                    // Kayıt sırasında kulaklık takılınca ses yeni aygıttan devam eder.
                    if (round % 64 == 0 && DefaultId(devices, i) != sources[i]?.DeviceId) Reopen(i);
                    if (sources[i] is { } source && !Drain(source, i)) Reopen(i);
                }
            }

            void Reopen(int i)
            {
                Close(sources[i]);
                sources[i] = Open(devices, i);
            }
        }
        catch (Exception e) when (AudioWatcher.IsAudioFault(e))
        {
            Debug.WriteLine(e); // Ses hizmeti gitti; kayıt sessiz sürer.
        }
        finally
        {
            _ready.TrySetResult(false);
            foreach (var source in sources) Close(source);
        }
    }

    private string? DefaultId(IMMDeviceEnumerator devices, int index)
    {
        if (devices.GetDefaultAudioEndpoint(_wanted[index].Flow, _wanted[index].Role, out var device) != 0 || device is null) return null;
        device.GetId(out var id);
        return id;
    }

    private Source? Open(IMMDeviceEnumerator devices, int index)
    {
        try
        {
            if (devices.GetDefaultAudioEndpoint(_wanted[index].Flow, _wanted[index].Role, out var device) != 0 || device is null) return null;
            device.GetId(out var id);
            var type = typeof(IAudioClient).GUID;
            device.Activate(ref type, AllContexts, 0, out var activated);
            var client = (IAudioClient)activated;
            var format = new WaveFormat
            {
                Tag = 1, Channels = AudioTimeline.Channels, Rate = AudioTimeline.Rate, BytesPerSecond = AudioTimeline.Rate * AudioTimeline.BytesPerFrame,
                BlockAlign = AudioTimeline.BytesPerFrame, BitsPerSample = 16,
            };
            // Biçim dönüşümünü Windows yapar: aygıt ne kullanırsa kullansın 48 kHz stereo alırız.
            client.Initialize(0, _wanted[index].Flags | Convert | GoodConversion, TicksPerSecond / 2, 0, ref format, 0);
            var service = typeof(IAudioCaptureClient).GUID;
            client.GetService(ref service, out var capture);
            client.Start();
            return new() { DeviceId = id, Client = client, Capture = (IAudioCaptureClient)capture };
        }
        catch (Exception e) when (AudioWatcher.IsAudioFault(e) || e is UnauthorizedAccessException or ArgumentException)
        {
            Debug.WriteLine(e); // Mikrofon izni kapalı ya da aygıt meşgul.
            return null;
        }
    }

    private static void Close(Source? source)
    {
        if (source is null) return;
        try
        {
            source.Client.Stop();
        }
        catch (Exception e) when (AudioWatcher.IsAudioFault(e))
        {
            // Aygıt çıkarılmış.
        }

        Marshal.ReleaseComObject(source.Capture);
        Marshal.ReleaseComObject(source.Client);
    }

    /// <returns>Aygıt artık yoksa false.</returns>
    private unsafe bool Drain(Source source, int index)
    {
        while (true)
        {
            if (source.Capture.GetNextPacketSize(out var waiting) < 0) return false;
            if (waiting == 0) return true;
            var result = source.Capture.GetBuffer(out var data, out var frames, out var flags, out _, out var time);
            if (result < 0) return false;
            if (frames == 0) return true;
            var origin = Interlocked.Read(ref _origin);
            if (origin >= 0 && (flags & SilentPacket) == 0)
            {
                if ((flags & WrongTime) != 0 || time == 0) time = Now() - (long)frames * TicksPerSecond / AudioTimeline.Rate;
                _timeline.Write(index, TimeSpan.FromTicks(time - origin), new ReadOnlySpan<short>((void*)data, frames * AudioTimeline.Channels));
            }

            if (source.Capture.ReleaseBuffer(frames) < 0) return false;
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join(1000);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public short Tag, Channels;
        public int Rate, BytesPerSecond;
        public short BlockAlign, BitsPerSample, Extra;
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int shareMode, int flags, long buffer, long period, ref WaveFormat format, nint session);
        void GetBufferSize(out int frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormat format, nint closest);
        void GetMixFormat(out nint format);
        void GetDevicePeriod(out long normal, out long smallest);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(nint handle);
        void GetService(ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out int frames, out int flags, out long position, out long time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
}
