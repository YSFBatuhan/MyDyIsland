using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using MyDyIsland.Core;
#if !DEMO
using System.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using WinRT;
#endif

namespace MyDyIsland;

/// <summary>
/// Ekranı MP4 olarak kaydeder. Görüntü baştan sona ekran kartında kalır ve ekran kartının kendi kodlayıcısıyla sıkıştırılır,
/// işlemciye kopyalanmaz. Ekranda bir şey değişmiyorsa saniyede bir kareye kadar yavaşlar.
/// </summary>
internal sealed partial class ScreenRecorder : IDisposable
{
    public const int FramesPerSecond = 30;
    private readonly CancellationTokenSource _stop = new();

#if DEMO
    public void Stop() => _stop.Cancel();

    /// <summary>Örnek derleme: gerçek kayıt yapmadan dosya oluşturur.</summary>
    public async Task RecordAsync(nint monitor, PixelRect area, string path, SoundCapture? sound)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, _stop.Token);
        }
        catch (OperationCanceledException)
        {
            await File.WriteAllBytesAsync(path, new byte[2_400_000]);
        }
    }

    public void Dispose() => _stop.Dispose();
#else
    private const int TextureCount = 6;
    private static readonly TimeSpan SoundBlock = TimeSpan.FromMilliseconds(40), SoundDelay = TimeSpan.FromMilliseconds(160);

    private readonly TaskCompletionSource _firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private SoundCapture? _sound;
    private TimeSpan _soundPosition;
    private TimeSpan? _stopAt;

    private readonly Lock _gpu = new();
    private readonly SemaphoreSlim _newFrame = new(0, 1);
    private readonly Stopwatch _clock = new();
    private readonly (ID3D11Texture2D Texture, IDirect3DSurface Surface)[] _ring = new (ID3D11Texture2D, IDirect3DSurface)[TextureCount];
    private ID3D11Device? _device;
    private ID3D11Texture2D? _latest;
    private IDirect3DDevice? _winrtDevice;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Box _box;
    private TimeSpan _lastSample = TimeSpan.MinValue;
    private int _next;
    private bool _hasFrame, _finished;

    public void Stop()
    {
        _stopAt ??= _clock.Elapsed; // Ses ve görüntü aynı anda bitsin.
        _stop.Cancel();
    }

    /// <summary>Stop çağrılana kadar kaydeder; dosya tamamlanınca döner. sound boşsa video sessiz olur.</summary>
    public async Task RecordAsync(nint monitor, PixelRect area, string path, SoundCapture? sound)
    {
        _sound = sound;
        if (!GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException("Bu Windows sürümü ekran kaydını desteklemiyor.");

        // MTA iş parçacığında kur; arayüz bu sırada donmasın.
        await Task.Run(async () =>
        {
            StartCapture(monitor, area);
            var video = VideoSettings.For(area.Width, area.Height, FramesPerSecond);
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
            profile.Audio = sound is null ? null : AudioEncodingProperties.CreateAac(AudioTimeline.Rate, AudioTimeline.Channels, 160_000);
            (profile.Video.Width, profile.Video.Height, profile.Video.Bitrate) = (video.Width, video.Height, video.Bitrate);
            (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = (FramesPerSecond, 1);
            (profile.Video.PixelAspectRatio.Numerator, profile.Video.PixelAspectRatio.Denominator) = (1, 1);

            var raw = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)area.Width, (uint)area.Height);
            var picture = new VideoStreamDescriptor(raw);
            var source = sound is null
                ? new MediaStreamSource(picture)
                : new MediaStreamSource(picture, new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(AudioTimeline.Rate, AudioTimeline.Channels, 16)));
            source.BufferTime = TimeSpan.Zero;
            source.Starting += (_, args) => args.Request.SetActualStartPosition(TimeSpan.Zero);
            source.SampleRequested += OnSampleRequested;

            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(path)!);
            var file = await folder.CreateFileAsync(Path.GetFileName(path), CreationCollisionOption.ReplaceExisting);
            using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            if (!prepared.CanTranscode)
                throw new NotSupportedException($"Video kodlayıcı başlatılamadı ({prepared.FailureReason}).");
            await prepared.TranscodeAsync();
        });
    }

    private void StartCapture(nint monitor, PixelRect area)
    {
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
            [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out _device).CheckError();
        using (var multithread = _device!.QueryInterface<ID3D11Multithread>()) multithread.SetMultithreadProtected(true);
        using (var dxgi = _device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var pointer));
            _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(pointer);
            Marshal.Release(pointer);
        }

        _box = new Box(area.X, area.Y, 0, area.X + area.Width, area.Y + area.Height, 1);
        var description = new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)area.Width, (uint)area.Height, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource);
        _latest = _device.CreateTexture2D(description);
        for (var i = 0; i < TextureCount; i++)
        {
            var texture = _device.CreateTexture2D(description);
            using var surface = texture.QueryInterface<IDXGISurface>();
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(surface.NativePointer, out var pointer));
            _ring[i] = (texture, MarshalInterface<IDirect3DSurface>.FromAbi(pointer));
            Marshal.Release(pointer);
        }

        var item = CaptureItemFor(monitor);
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        _pool.FrameArrived += OnFrameArrived;
        item.Closed += (_, _) => Stop(); // Ekran çıkarıldı.
        _session = _pool.CreateCaptureSession(item);
        if (Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent(typeof(GraphicsCaptureSession).FullName, nameof(GraphicsCaptureSession.IsBorderRequired)))
        {
            try
            {
                _session.IsBorderRequired = false;
            }
            catch (Exception e) when (e is UnauthorizedAccessException or COMException)
            {
                // Windows izin vermezse kayıt sırasında sarı çerçeve görünür; kaydı engellemez.
            }
        }

        _session.StartCapture();
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool pool, object args)
    {
        lock (_gpu)
        {
            if (_finished) return;
            using var frame = pool.TryGetNextFrame();
            if (frame is null) return;
            using var texture = TextureOf(frame.Surface);
            _device!.ImmediateContext.CopySubresourceRegion(_latest!, 0, 0, 0, 0, texture, 0, _box);
            _hasFrame = true;
        }

        try
        {
            if (_newFrame.CurrentCount == 0) _newFrame.Release();
        }
        catch (SemaphoreFullException)
        {
            // Aynı anda iki kare geldi; kodlayıcı zaten haberdar.
        }
    }

    /// <summary>Kodlayıcı yeni kare istediğinde çağrılır; hızı burada 30 kareyle sınırlarız.</summary>
    private async void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
    {
        var request = args.Request;
        if (request.StreamDescriptor is AudioStreamDescriptor)
        {
            await GiveSoundAsync(sender, request);
            return;
        }

        var deferral = request.GetDeferral();
        try
        {
            if (_finished)
            {
                request.Sample = null; // Yayının sonu.
                return;
            }

            await WaitForNextFrameAsync();
            lock (_gpu)
            {
                // Durdurulunca son görüntü bir kez daha yazılır ki video tam o anda bitsin.
                if (_stop.IsCancellationRequested) _finished = true;
                if (!_hasFrame)
                {
                    request.Sample = null;
                    return;
                }

                var (texture, surface) = _ring[_next];
                _next = (_next + 1) % TextureCount;
                _device!.ImmediateContext.CopyResource(texture, _latest!);
                if (!_clock.IsRunning)
                {
                    _clock.Start();
                    _sound?.Begin();
                    _firstFrame.TrySetResult();
                }

                var time = _lastSample == TimeSpan.MinValue ? TimeSpan.Zero : _clock.Elapsed;
                _lastSample = time;
                var sample = MediaStreamSample.CreateFromDirect3D11Surface(surface, time);
                sample.Duration = TimeSpan.FromSeconds(1.0 / FramesPerSecond);
                request.Sample = sample;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            _finished = true;
            _firstFrame.TrySetResult();
            sender.NotifyError(MediaStreamSourceErrorStatus.Other);
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Sesi küçük parçalar hâlinde verir; her parça, Windows'tan gelmesi için kısa bir pay bırakılarak okunur.</summary>
    private async Task GiveSoundAsync(MediaStreamSource sender, MediaStreamSourceSampleRequest request)
    {
        var deferral = request.GetDeferral();
        try
        {
            // Hiç kare gelmeden durdurulursa ses de beklemeyi bırakır.
            await Task.WhenAny(_firstFrame.Task, Task.Delay(Timeout.Infinite, _stop.Token));
            var start = _soundPosition;
            if (!_clock.IsRunning || start >= _stopAt || (_finished && _stopAt is null))
            {
                request.Sample = null;
                return;
            }

            var due = start + SoundBlock + SoundDelay - _clock.Elapsed;
            if (due > TimeSpan.Zero) await Task.Delay(due);
            var samples = new short[(int)(SoundBlock.TotalSeconds * AudioTimeline.Rate) * AudioTimeline.Channels];
            _sound!.Read(samples);
            var sample = MediaStreamSample.CreateFromBuffer(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray().AsBuffer(), start);
            sample.Duration = SoundBlock;
            sample.KeyFrame = true;
            request.Sample = sample;
            _soundPosition = start + SoundBlock;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            sender.NotifyError(MediaStreamSourceErrorStatus.Other);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task WaitForNextFrameAsync()
    {
        try
        {
            if (_lastSample == TimeSpan.MinValue)
            {
                await _newFrame.WaitAsync(_stop.Token);
                return;
            }

            var due = _lastSample + TimeSpan.FromSeconds(1.0 / FramesPerSecond) - _clock.Elapsed;
            if (due > TimeSpan.Zero) await Task.Delay(due, _stop.Token);
            await _newFrame.WaitAsync(TimeSpan.FromSeconds(1), _stop.Token);
        }
        catch (OperationCanceledException)
        {
            // Durduruldu; son kare yazılacak.
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _pool?.Dispose();
        lock (_gpu)
        {
            _finished = true;
            foreach (var (texture, surface) in _ring)
            {
                surface?.Dispose();
                texture?.Dispose();
            }

            _latest?.Dispose();
            _winrtDevice?.Dispose();
            _device?.Dispose();
        }

        _stop.Dispose();
    }

    // ---- WinRT ile Direct3D arasındaki köprü ----

    private static GraphicsCaptureItem CaptureItemFor(nint monitor)
    {
        const string name = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(name, name.Length, out var text));
        try
        {
            var factoryId = typeof(IGraphicsCaptureItemInterop).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(text, ref factoryId, out var factory));
            var itemId = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            Marshal.ThrowExceptionForHR(factory.CreateForMonitor(monitor, ref itemId, out var pointer));
            var item = GraphicsCaptureItem.FromAbi(pointer);
            Marshal.Release(pointer);
            return item;
        }
        finally
        {
            WindowsDeleteString(text);
        }
    }

    private static unsafe ID3D11Texture2D TextureOf(IDirect3DSurface surface)
    {
        var accessId = new Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"); // IDirect3DDxgiInterfaceAccess
        var unknown = ((IWinRTObject)surface).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in accessId, out var access));
        try
        {
            var textureId = typeof(ID3D11Texture2D).GUID;
            nint pointer;
            var getInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)access)[3];
            Marshal.ThrowExceptionForHR(getInterface(access, &textureId, &pointer));
            return new ID3D11Texture2D(pointer);
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig] int CreateForWindow(nint window, ref Guid id, out nint result);
        [PreserveSig] int CreateForMonitor(nint monitor, ref Guid id, out nint result);
    }

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out nint result);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(nint text);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(nint name, ref Guid id, out IGraphicsCaptureItemInterop factory);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint device, out nint result);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11SurfaceFromDXGISurface(nint surface, out nint result);
#endif
}
