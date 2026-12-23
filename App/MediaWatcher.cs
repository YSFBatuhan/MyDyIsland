using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyDyIsland.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace MyDyIsland;

internal sealed record MediaState(string Title, string Artist, BitmapSource? Art, Color Tint, Color Glow, Playhead Playhead, bool CanGoBack, bool CanGoNext, SourceApp? App)
{
    public bool IsPlaying => Playhead.IsPlaying;
    public bool IsSameTrack(MediaState? other) => other is not null && other.Title == Title && other.Artist == Artist;
}

/// <summary>
/// Windows'un "şu an çalan" bilgisini izler (Spotify, tarayıcı, Apple Music...). Yoklama yapmaz; Windows haber verince okur.
/// </summary>
internal sealed class MediaWatcher
{
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _running;
    private int _version;
    private string? _appId;
    private Task<SourceApp?> _app = Task.FromResult<SourceApp?>(null);

    public MediaState? State { get; private set; }
    public event Action? Changed;

    public MediaWatcher() => _refresh.Tick += async (_, _) => await Guard(ReadAsync);

    public async void Start()
    {
        if (_running) return;
        _running = true;
#if DEMO
        DemoTrack(0);
        await Task.CompletedTask;
#else
        await Guard(async () =>
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (!_running) return; // Beklerken ayarlardan kapatılmış olabilir.
            _manager.CurrentSessionChanged += OnSessionChanged;
            Attach();
        });
#endif
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _refresh.Stop();
        if (_manager is not null) _manager.CurrentSessionChanged -= OnSessionChanged;
        Detach();
        Publish(null);
    }

#if DEMO
    private int _demo;
    private async void DemoTrack(int step)
    {
        (string, string, Color)[] tracks = [("Gece Yolcusu", "Deniz Aras", Colors.MediumOrchid), ("Uzun Bir Şarkı Adı Olsun Diye Yazıldı", "Kuzey Işıkları", Colors.Teal)];
        _demo = (_demo + step + tracks.Length) % tracks.Length;
        var (title, artist, color) = tracks[_demo];
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.DrawRectangle(new LinearGradientBrush(color, Colors.Navy, 60), null, new Rect(0, 0, 320, 320));
            d.DrawEllipse(Brushes.Gold, null, new Point(210, 120), 55, 55);
        }
        var art = new RenderTargetBitmap(320, 320, 96, 96, PixelFormats.Pbgra32);
        art.Render(visual);
        art.Freeze();
        // Birinci şarkıda çizilmiş yuvarlak bir simge, ikincide bu programın gerçekten Windows'tan okunan simgesi.
        var app = _demo == 0 ? DemoApp() : await SourceApp.FindAsync("MyDyIsland.exe");
        Publish(new(title, artist, art, app?.Tint ?? Palette.Accent(art), Palette.Accent(art), new(TimeSpan.FromSeconds(51), TimeSpan.FromSeconds(214), DateTimeOffset.Now, true), true, true, app));
    }

    private static SourceApp? DemoApp()
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x1E, 0xD7, 0x60)), null, new Point(48, 48), 40, 40);
            d.DrawGeometry(Brushes.Black, null, Geometry.Parse("M38,30 L66,24 L66,59 A8,7 0 1 1 60,52.5 L60,37 L44,40.5 L44,65 A8,7 0 1 1 38,58.5 Z"));
        }

        var icon = new RenderTargetBitmap(96, 96, 96, 96, PixelFormats.Pbgra32);
        icon.Render(visual);
        icon.Freeze();
        return SourceApp.Create("Örnek Müzik", icon);
    }

    public void Next() => DemoTrack(1);
    public void Previous() => DemoTrack(-1);
    private void SendPlayPause() { }
#else
    public void Next() => Send(s => s.TrySkipNextAsync().AsTask());
    public void Previous() => Send(s => s.TrySkipPreviousAsync().AsTask());
    private void SendPlayPause() => Send(s => s.TryTogglePlayPauseAsync().AsTask());
#endif

    public void PlayPause()
    {
        if (State is null) return;
        // Düğme anında değişsin; uygulama komutu kabul etmezse sonraki okuma gerçeği geri getirir.
        var now = DateTimeOffset.Now;
        var head = State.Playhead;
        Publish(State with { Playhead = head with { Position = head.At(now), UpdatedAt = now, IsPlaying = !head.IsPlaying } });
        SendPlayPause();
        if (_session is not null) Poke();
    }

    private async void Send(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
    {
        if (_session is { } session) await Guard(() => command(session));
    }

    private void Attach()
    {
        Detach();
        _session = _manager?.GetCurrentSession();
        if (_session is not null)
        {
            _session.MediaPropertiesChanged += OnMediaChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        Poke();
    }

    private void Detach()
    {
        _version++;
        if (_session is null) return;
        _session.MediaPropertiesChanged -= OnMediaChanged;
        _session.PlaybackInfoChanged -= OnPlaybackChanged;
        _session.TimelinePropertiesChanged -= OnTimelineChanged;
        _session = null;
    }

    // Bu haberler başka iş parçacığından gelir.
    private void OnSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        _dispatcher.BeginInvoke(async () => await Guard(() =>
        {
            if (_running) Attach();
            return Task.CompletedTask;
        }));

    private void OnMediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _dispatcher.BeginInvoke(Poke);
    private void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _dispatcher.BeginInvoke(Poke);
    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => _dispatcher.BeginInvoke(Poke);

    /// <summary>Şarkı değişirken arka arkaya gelen haberleri tek okumada toplar.</summary>
    private void Poke()
    {
        if (!_running || _refresh.IsEnabled) return;
        _refresh.Start();
    }

    private async Task ReadAsync()
    {
        _refresh.Stop();
        var version = ++_version;
        if (_session is not { } session)
        {
            Publish(null);
            return;
        }

        var media = await session.TryGetMediaPropertiesAsync();
        if (version != _version) return;
        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        if (media is null || playback is null || string.IsNullOrWhiteSpace(media.Title))
        {
            Publish(null);
            return;
        }

        var playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var head = timeline is null
            ? new Playhead(default, default, DateTimeOffset.Now, playing)
            : new Playhead(timeline.Position - timeline.StartTime, timeline.EndTime - timeline.StartTime, timeline.LastUpdatedTime, playing);
        var finding = FindApp(session.SourceAppUserModelId);
        var next = new MediaState(media.Title, media.Artist ?? "", null, Colors.White, Colors.White, head,
            playback.Controls?.IsPreviousEnabled == true, playback.Controls?.IsNextEnabled == true, null);

        if (next.IsSameTrack(State) && State!.Art is not null) next = next with { Art = State.Art };
        else next = next with { Art = await LoadArtAsync(media.Thumbnail) };

        // Simge gecikirse şarkı onu beklemez; bulununca yeniden okunur.
        if (await Task.WhenAny(finding, Task.Delay(400)) != finding) _ = finding.ContinueWith(_ => _dispatcher.BeginInvoke(Poke));
        var app = finding.IsCompletedSuccessfully ? finding.Result : null;
        if (version != _version) return;
        // Dalga uygulamanın, kenar parıltısı kapağın rengini alır; biri yoksa ikisi de diğerini kullanır.
        Color? cover = next.Art is { } art ? Palette.Accent(art) : null;
        Publish(next with { App = app, Tint = app?.Tint ?? cover ?? Colors.White, Glow = cover ?? app?.Tint ?? Colors.White });
    }

    /// <summary>Simge uygulama başına bir kez aranır.</summary>
    private Task<SourceApp?> FindApp(string? id)
    {
        if (id != _appId) (_appId, _app) = (id, SourceApp.FindAsync(id ?? ""));
        return _app;
    }

    private static async Task<BitmapSource?> LoadArtAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var stream = await thumbnail.OpenReadAsync();
            using var memory = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 320;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null; // Kapak bozuk ya da erişilemezse şarkı kapaksız gösterilir.
        }
    }

    private void Publish(MediaState? state)
    {
        if (state is null && State is null) return;
        State = state;
        Changed?.Invoke();
    }

    /// <summary>Bilgi başka programlardan geliyor; onların hatası ya da aniden kapanması adayı düşürmemeli.</summary>
    private static async Task Guard(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception e)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }
}

internal static class Palette
{
    /// <summary>Kapağın baskın canlı rengi; siyah üstünde okunacak kadar açılır.</summary>
    public static Color Accent(BitmapSource art)
    {
        const int size = 12;
        var small = new FormatConvertedBitmap(
            new TransformedBitmap(art, new ScaleTransform((double)size / art.PixelWidth, (double)size / art.PixelHeight)),
            PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var pixels = new byte[w * h * 4];
        small.CopyPixels(pixels, w * 4, 0);

        double r = 0, g = 0, b = 0, total = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            int max = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])), min = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2]));
            var weight = 1 + (max - min) * (max - min) / 64.0;
            b += pixels[i] * weight;
            g += pixels[i + 1] * weight;
            r += pixels[i + 2] * weight;
            total += weight;
        }

        (r, g, b) = (r / total, g / total, b / total);
        var peak = Math.Max(r, Math.Max(g, b));
        if (peak < 1) return Colors.White;
        var lift = 225 / peak;
        byte Soft(double c) => (byte)Math.Clamp(c * lift * 0.85 + 225 * 0.15, 0, 255);
        return Color.FromRgb(Soft(r), Soft(g), Soft(b));
    }
}
