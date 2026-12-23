using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Kapalı adada kısa süre görünüp kaybolan bilgi. Level doluysa yazı yerine seviye çubuğu çıkar.</summary>
internal sealed record Peek(string Kind, string Icon, string Brush, string Text, double Seconds, double? Level = null);

/// <summary>Müzik ve anlık bilgiler. Hepsi Windows'un haberiyle çalışır, hiçbiri düzenli yoklama yapmaz.</summary>
public partial class IslandWindow
{
    private const double WaveSeconds = 5, PillWidth = 420, PillHeight = 72;

    private readonly MediaWatcher _media = new();
    private readonly AudioWatcher _audio = new();
    private readonly DispatcherTimer _peekEnd = new();
    private readonly DispatcherTimer _waveEnd = new() { Interval = TimeSpan.FromSeconds(WaveSeconds) };
    private readonly DispatcherTimer _pillStart = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly DispatcherTimer _pillEnd = new();
    private bool _pill;
    private View _bubbleView;
    private Peek? _peek;
    private MediaState? _shownMedia;
    private PowerState _power;

    private bool MusicPlaying => _media.State?.IsPlaying == true;

    /// <summary>Odak modunda ada, süre bitene kadar müzik ve ses gibi dikkat dağıtan bilgileri göstermez.</summary>
    private bool Quiet => _quiet && _countdown.IsActive;

    private void PrepareLive()
    {
        _peekEnd.Tick += (_, _) => EndPeek();
        _waveEnd.Tick += (_, _) => RestWave();
        _pillStart.Tick += (_, _) =>
        {
            _pillStart.Stop();
            if (Island.IsMouseOver && !_pressed && _peek is null && MusicPlaying) ShowPill();
        };
        _pillEnd.Tick += (_, _) => ClosePill();
        _media.Changed += OnMediaStateChanged;
        _audio.VolumeChanged += OnVolumeChanged;
        _audio.DeviceChanged += (name, isHeadphones) =>
        {
            ShowVolume();
            ShowInfo(new("device", isHeadphones ? "IconHeadphones" : "IconSpeaker", "Ink", name, 2.6));
        };
        VolumeBar.Changed += _audio.SetLevel;
        _power = Native.ReadPower();
        RunDemo();
    }

    partial void RunDemo();

    /// <summary>Ayarlardan kapatılan özelliğin izleyicisi de durur.</summary>
    private void UpdateWatchers()
    {
        if (_settings.ShowMusic) _media.Start();
        else _media.Stop();
        if (_settings.ShowMusic || _settings.ShowInfo) _audio.Start();
        else _audio.Stop();
        WatchClipboard(_settings.KeepClips);
        WatchDownloads(_settings.ShowDownloads);
        CountUsage(_settings.CountUsage);
    }

    // ---- Kısa bilgiler ----

    private void ShowInfo(Peek peek)
    {
        // Pilin azalması odak modunda da önemlidir.
        if (_settings.ShowInfo && (!Quiet || peek.Brush == "Error")) ShowPeek(peek);
    }

    private void ShowPeek(Peek peek)
    {
        if (IsOpen || !IsVisible) return;
        ClosePill();
        _peek = peek;
        _peekEnd.Stop();
        _peekEnd.Interval = TimeSpan.FromSeconds(peek.Seconds);
        _peekEnd.Start();
        if (peek.Level is { } level) _level.To(level);
        RefreshClock();
        Resize();
        if (peek.Icon == "IconCheck") DrawCheck();
    }

    private void EndPeek()
    {
        _peekEnd.Stop();
        if (_peek is null) return;
        _peek = null;
        if (IsOpen) return;
        if (Island.IsMouseOver && MusicPlaying && !_settings.OpenOnHover) _pillStart.Start(); // Fare zaten üstündeyse hap bilgiden sonra açılır.
        RefreshClock();
        Resize();
    }

    private void OnVolumeChanged()
    {
        ShowVolume();
        if (_peek?.Kind != "volume") _level.Snap(_audio.IsMuted ? 0 : _audio.Level);
        ShowInfo(new("volume", _audio.IsMuted ? "IconMuted" : "IconSpeaker", "Ink", "", 1.6, _audio.IsMuted ? 0 : _audio.Level));
    }

    private void OnPowerChanged()
    {
        var before = _power;
        _power = Native.ReadPower();
        var notice = _power.ChangeFrom(before);
        if (notice == PowerNotice.None) return;
        var percent = T($"%{_power.Percent}", $"{_power.Percent}%");
        ShowInfo(notice switch
        {
            PowerNotice.PluggedIn => new("power", "IconBolt", "Done", T("Şarj oluyor ", "Charging ") + percent, 2.6),
            PowerNotice.Unplugged => new("power", "IconBattery", "Ink", T("Pilde ", "On battery ") + percent, 2.6),
            _ => new("power", "IconBattery", "Error", T("Pil azaldı ", "Low battery ") + percent, 5),
        });
    }

    // ---- Müzik ----

    private void OnMediaStateChanged()
    {
        var state = _media.State;
        var newTrack = state is not null && !state.IsSameTrack(_shownMedia);
        var started = MusicPlaying && _shownMedia?.IsPlaying != true;
        var looksChanged = state?.Art != _shownMedia?.Art || state?.App != _shownMedia?.App;
        _shownMedia = state;

        MusicTab.Visibility = state is null ? Visibility.Collapsed : Visibility.Visible;
        if (state is null)
        {
            RestWave();
            ClosePill();
            if (_view == View.Music) Open(DefaultView, takeFocus: false);
        }
        else
        {
            if (newTrack || looksChanged) ShowTrack(state, newTrack);
            PlayIcon.Data = PillPlayIcon.Data = (Geometry)FindResource(state.IsPlaying ? "IconPause" : "IconPlay");
            LabelPlayButtons();
            PreviousButton.IsEnabled = state.CanGoBack;
            NextButton.IsEnabled = state.CanGoNext;
            if (!state.IsPlaying) RestWave();
        }

        RefreshClock();
        if (!IsOpen)
        {
            if (MusicPlaying && (newTrack || started))
            {
                ShowPill();
                PlayWave();
            }

            Resize();
        }
        else if (_view == View.Music && MusicPlaying) PlayWave();
    }

    private void LabelPlayButtons()
    {
        var name = MusicPlaying ? T("Duraklat", "Pause") : T("Çal", "Play");
        PlayButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, name);
        PillPlayButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, name);
    }

    private void ShowTrack(MediaState state, bool isNew)
    {
        TrackTitle.Text = PillTitle.Text = state.Title;
        TrackTitle.ToolTip = state.Title;
        TrackArtist.Text = PillArtist.Text = state.Artist;
        PillArtist.Visibility = state.Artist == "" ? Visibility.Collapsed : Visibility.Visible;
        Brush art = state.Art is null ? (Brush)FindResource("SurfaceHover") : new ImageBrush(state.Art) { Stretch = Stretch.UniformToFill };
        BubbleArt.Background = CompactArt.Background = PillArt.Background = MusicArt.Background = art;
        BubbleArtNote.Visibility = CompactArtNote.Visibility = PillArtNote.Visibility = MusicArtNote.Visibility = state.Art is null ? Visibility.Visible : Visibility.Collapsed;
        CompactWave.Color = PillWave.Color = MusicWave.Color = Readable(state.Tint);
        var tint = new SolidColorBrush(Readable(state.Tint));
        tint.Freeze();
        ProgressBar.Fill = TrackArtist.Foreground = tint;
        foreach (var host in new[] { CompactApp, PillApp, MusicApp }) ShowApp(host, state.App);
        if (isNew && _view == View.Music) PopTrack();
    }

    private static void ShowApp(Border host, SourceApp? app)
    {
        host.Visibility = app is null ? Visibility.Collapsed : Visibility.Visible;
        if (app is null) return;
        var brush = new ImageBrush(app.Icon) { Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(host, BitmapScalingMode.HighQuality);
        host.Background = brush;
        // Yalnızca tam kare simgelerin köşesi yuvarlanır; yuvarlak ya da serbest biçimliler olduğu gibi kalır.
        host.CornerRadius = new(app.IsFullSquare ? host.Width * 0.225 : 0);
        host.ToolTip = app.Name == "" ? null : app.Name;
    }

    // ---- İkinci baloncuk ----

    /// <summary>Ada tek şey gösterir; aynı anda süren sıradaki iş yanındaki baloncuğa geçer.</summary>
    private void ShowBubble()
    {
        View? second = IsOpen || _pill ? null
            : Recording && _countdown.IsActive ? View.Timer
            : (Recording || _countdown.IsActive) && MusicPlaying && !Quiet ? View.Music
            : null;
        if (second is not null)
        {
            _bubbleView = second.Value;
            Bubble.Visibility = Visibility.Visible;
            BubbleRing.Visibility = second == View.Timer ? Visibility.Visible : Visibility.Collapsed;
            BubbleArt.Visibility = second == View.Music ? Visibility.Visible : Visibility.Collapsed;
        }

        var target = second is null ? 0 : 1;
        if (_bubble.Target == target) return;
        _bubble.To(target, 0.45, target == 1 ? 0.68 : 1);
        StartMotion();
    }

    private void OnBubbleClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => Open(_bubbleView);

    // ---- Şarkı hapı ----

    private void ShowPill()
    {
        if (IsOpen || !IsVisible || _countdown.IsActive || Recording) return;
        EndPeek();
        _pillEnd.Stop();
        if (!Island.IsMouseOver) ClosePillAfter(4.5);
        if (_pill) return;
        SwapPill(true);
    }

    private void ClosePillAfter(double seconds)
    {
        _pillEnd.Stop();
        _pillEnd.Interval = TimeSpan.FromSeconds(seconds);
        _pillEnd.Start();
    }

    private void ClosePill()
    {
        _pillEnd.Stop();
        if (_pill) SwapPill(false);
    }

    private void SwapPill(bool on)
    {
        if (!on) LeaveGhost(MusicPill);
        _pill = on;
        _closing = !on;
        MusicPill.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        CompactView.Visibility = Visibility.Visible; // Hap açılırken kısa süre görünür kalıp söner.
        RefreshClock();
        Enter(on ? MusicPill : CompactView);
        Resize();
    }

    private void ShowProgress()
    {
        if (_media.State is not { } state) return;
        var now = DateTimeOffset.Now;
        var head = state.Playhead;
        PillElapsed.Visibility = ProgressRow.Visibility = head.Duration > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        ProgressBar.Value = head.Fraction(now);
        static string Clock(TimeSpan t) => Countdown.Format(TimeSpan.FromSeconds(Math.Floor(t.TotalSeconds)));
        PillElapsed.Text = ElapsedText.Text = Clock(head.At(now));
        DurationText.Text = "-" + Clock(head.Duration - head.At(now));
    }

    private void ShowVolume()
    {
        VolumeRow.Visibility = _audio.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (!VolumeBar.IsDragging) VolumeBar.Value = _audio.IsMuted ? 0 : _audio.Level;
        VolumeIcon.Data = (Geometry)FindResource(_audio.IsMuted ? "IconMuted" : "IconSpeaker");
    }

    private void PrepareMusic()
    {
        ShowProgress();
        ShowVolume();
        if (MusicPlaying) PlayWave();
    }

    /// <summary>
    /// Dalga sürekli oynasaydı işlemciyi sürekli uyandırırdı. Bu yüzden şarkı başlayınca, üstüne gelince
    /// ve müzik görünümü açıkken oynar, sonra yumuşakça durulur.
    /// </summary>
    private void PlayWave()
    {
        if (ReduceMotion || !IsVisible) return;
        _wave.To(1);
        _waveEnd.Stop();
        if (_view != View.Music) _waveEnd.Start();
        StartMotion();
    }

    private void RestWave()
    {
        _waveEnd.Stop();
        if (_wave.Target == 0) return;
        _wave.To(0);
        StartMotion();
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => _media.PlayPause();
    private void OnNextClick(object sender, RoutedEventArgs e) => _media.Next();
    private void OnPreviousClick(object sender, RoutedEventArgs e) => _media.Previous();

    /// <summary>Müzik ya da geri sayım açıkken yazmaya başlayan kişi not almak istiyordur; ilk harf kaybolmaz.</summary>
    private void OnWindowTextInput(object sender, TextCompositionEventArgs e)
    {
        var typing = _view == View.Music || (_view == View.Timer && _countdown.IsActive);
        if (!typing || _settings.NotesFolder is null || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        e.Handled = true;
        Open(View.Note);
        NoteInput.Focus();
        NoteInput.AppendText(e.Text);
        NoteInput.CaretIndex = NoteInput.Text.Length;
    }
}
