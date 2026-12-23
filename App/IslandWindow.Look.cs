using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Fareyle açılma, cam görünüm ve dil.</summary>
public partial class IslandWindow
{
    private const double PanelWidth = 600, CardWidth = 472, SideMargin = 17, DarkOpacity = 0.93, LightOpacity = 0.95;

    private readonly DispatcherTimer _hoverStart = new() { Interval = TimeSpan.FromMilliseconds(320) };
    private readonly DispatcherTimer _hoverEnd = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private Native.Point _enteredAt;
    private bool _openedByHover, _reachedByGrowing;
    private string? _glassStamp;
    private ImageSource? _glass;
    private double _glassOpacity = 1;

    /// <summary>Açık adanın eni: sekmeler geniş, uyarı ve çekilen görüntü gibi tek işlik görünümler dardır.</summary>
    private double _openWidth = PanelWidth;

    private void PrepareLook()
    {
        _hoverStart.Tick += (_, _) => OpenByHover();
        _hoverEnd.Tick += (_, _) => CloseByHover();
        UiLanguage.Current.Use(_settings.Language);
        LabelByCode();
        ApplyColors();
    }

    // ---- Fareyle açılma ----

    private void WatchHover()
    {
        _hoverEnd.Stop();
        _hoverStart.Stop();
        if (!Island.IsMouseOver)
        {
            if (_openedByHover) _hoverEnd.Start();
            return;
        }

        if (IsOpen || !_settings.OpenOnHover) return;
        Native.GetCursorPos(out _enteredAt);
        // Fare dururken ada büyüyüp altına geldiyse kimse açmak istememiştir; fare kıpırdayana kadar beklenir.
        _reachedByGrowing = !_bodyWidth.AtRest || _peek is not null;
        if (!_reachedByGrowing) WaitToOpen();
    }

    private void WaitToOpen()
    {
        // Şarkı hapında düğmeye gidiliyor olabilir; ona biraz daha zaman tanınır.
        _hoverStart.Interval = TimeSpan.FromMilliseconds(_pill ? 700 : 320);
        _hoverStart.Start();
    }

    private void WatchHoverMove()
    {
        if (!_reachedByGrowing || IsOpen) return;
        Native.GetCursorPos(out var now);
        if (Math.Abs(now.X - _enteredAt.X) + Math.Abs(now.Y - _enteredAt.Y) < 4) return;
        _reachedByGrowing = false;
        WaitToOpen();
    }

    private void OpenByHover()
    {
        _hoverStart.Stop();
        // Kayıt sürerken ada "durdur" düğmesidir; açılırsa tıklama yerini bulamaz.
        if (IsOpen || !Island.IsMouseOver || _pressed || _picking || Recording || Mouse.LeftButton == MouseButtonState.Pressed) return;
        _openedByHover = true;
        Open(ViewToOpen, takeFocus: false); // Yazdığın pencere odağını kaybetmez.
    }

    private void CloseByHover()
    {
        _hoverEnd.Stop();
        if (!_openedByHover || !IsOpen || Island.IsMouseOver || _dialogOpen || _draggingOut || _openedByDrag || _pressed) return;
        // Tıklanıp içine girilmiş not, süre ve ayar görünümü fare uzaklaşınca kapanmaz; başka yere tıklanınca kapanır.
        if (IsActive && _view is not (View.Music or View.Shelf or View.Download or View.Day or View.Month)) return;
        Collapse(returnFocus: true);
    }

    private View ViewToOpen => _peek?.Kind == DownloadPeek ? View.Download : _countdown.IsActive ? View.Timer : MusicPlaying ? View.Music : DefaultView;

    // ---- Cam ----

    /// <summary>Duvar kâğıdı değişmişse zemini yeniler. Değişmemişse yalnızca dosyanın tarihine bakılmış olur.</summary>
    private async void RefreshGlass()
    {
        var on = _settings.Glass;
        if (!on)
        {
            _glassStamp = null;
            _glass = null;
            Island.SetGlass(null, 1, default);
            Bubble.SetGlass(null, 1, default);
            return;
        }

        var monitor = Native.PrimaryMonitor();
        var stamp = $"{Wallpaper.Stamp()}|{monitor.Right - monitor.Left}x{monitor.Bottom - monitor.Top}|{_settings.Light}";
        _glassOpacity = !Wallpaper.TransparencyIsOn ? 1 : _settings.Light ? LightOpacity : DarkOpacity;
        if (stamp != _glassStamp)
        {
            _glassStamp = stamp;
            var glass = await Wallpaper.LoadGlassAsync(monitor.Right - monitor.Left, monitor.Bottom - monitor.Top, _settings.Light);
            if (stamp != _glassStamp) return; // Beklerken kapatılmış ya da yeniden değişmiş olabilir.
            _glass = glass;
        }

        PlaceGlass();
    }

    /// <summary>Zemin, duvar kâğıdının tam adanın arkasındaki yerini gösterir.</summary>
    private void PlaceGlass()
    {
        if (_glassStamp is null || _glass is null) return;
        var monitor = Native.PrimaryMonitor();
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double width = (monitor.Right - monitor.Left) / dpi, height = (monitor.Bottom - monitor.Top) / dpi;
        var left = -((width - Width) / 2 + _settings.OffsetX / dpi);
        Island.SetGlass(_glass, _glassOpacity, new Rect(left, 0, width, height));
        Bubble.SetGlass(_glass, _glassOpacity, new Rect(left - (Width - Bubble.Width) / 2, 0, width, height));
    }

    private void OnLookClick(object sender, RoutedEventArgs e)
    {
        _settings.Glass = GlassChoice.IsChecked == true;
        _settings.Light = LightChoice.IsChecked == true;
        _settings.Save();
        ApplyColors();
        PrepareSettings();
        RefreshGlass();
    }

    // ---- Renkler ----

    private static readonly (string Name, string Dark, string Light)[] Colours =
    [
        ("Ink", "#F5F5F7", "#1A1A1E"), ("Muted", "#B4B4BE", "#55555E"), ("Surface", "#1CFFFFFF", "#12000000"), ("SurfaceHover", "#2EFFFFFF", "#21000000"),
        ("Note", "#B9A5FF", "#6A48D7"), ("Time", "#FF9F0A", "#B25000"), ("Music", "#FF6482", "#D1294B"), ("Shelf", "#64D2FF", "#0069A8"),
        ("Meeting", "#0A84FF", "#0060DF"), ("Record", "#FF453A", "#D70015"), ("Done", "#32D74B", "#1F8A3B"), ("Error", "#FF6961", "#C41E24"),
        ("Body", "#000000", "#F6F6F8"), ("OnInk", "#000000", "#FFFFFF"), ("Hairline", "#30FFFFFF", "#24000000"), ("Track", "#3AFFFFFF", "#26000000"),
        ("TimeTrack", "#40FF9F0A", "#33B25000"),
    ];

    /// <summary>Koyu ve beyaz tema arasında geçer. XAML'deki renkler kendiliğinden değişir, kodda verilenler burada yenilenir.</summary>
    private void ApplyColors()
    {
        foreach (var (name, dark, light) in Colours)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(_settings.Light ? light : dark));
            brush.Freeze();
            Application.Current.Resources[name] = brush;
        }

        var body = (Brush)FindResource("Body");
        Island.SetTheme(body, _settings.Light);
        Bubble.SetTheme(body, _settings.Light);
        TimerBig.Foreground = (Brush)FindResource("Time");
        MicIcon.Stroke = (Brush)FindResource(_mic.IsMuted ? "Record" : "Ink");
        foreach (var bar in new[] { CompactLevel, VolumeBar, InstallBar, ProgressBar }) bar.InvalidateVisual();
        if (_media.State is { } state) ShowTrack(state, isNew: false);
        RefreshClock();
    }

    /// <summary>Kapaktan ve simgeden bulunan canlı renkler beyaz temada koyultulur.</summary>
    private Color Readable(Color color)
    {
        if (!_settings.Light) return color;
        var (r, g, b) = Tones.ForLight(color.R, color.G, color.B);
        return Color.FromRgb(r, g, b);
    }

    // ---- Dil ----

    private void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        _settings.Language = EnglishChoice.IsChecked == true ? "en" : "tr";
        _settings.Save();
        UiLanguage.Current.Use(_settings.Language);
        LabelByCode();
        PrepareSettings();
        OpenView.UpdateLayout();
        MoveTabPill();
        Resize();
    }

    /// <summary>XAML'de değil kodda yazılan ve bir sonraki açılışta kendiliğinden yenilenmeyen metinler.</summary>
    private void LabelByCode()
    {
        if (!_countdown.IsActive) TimerTabText.Text = T("Süre", "Timer");
        else if (_countdown.Label.Length == 0) TimerLabel.Text = T("Zamanlayıcı", "Timer");
        PauseButton.Content = PauseText;
        CalendarConnect.Content = T("Bağla", "Connect");
        ShowShelfCount();
        LabelPlayButtons();
    }
}
