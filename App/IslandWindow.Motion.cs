using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>
/// Bütün hareketler. Her değer bir yaya bağlıdır ve hepsi tek kare döngüsünde ilerler.
/// Yaylar durunca döngü kendini kapatır; ada beklerken hiçbir kare çizilmez.
/// </summary>
public partial class IslandWindow
{
    private const double GhostBlur = 14, FloatingTop = 6, MirrorHeight = 60, SmallFlare = 6;

    private readonly Spring _bodyWidth = new(96, 0.42, 0.8, 0.05), _bodyHeight = new(CompactHeight, 0.42, 0.8, 0.05);
    private readonly Spring _scale = new(1, 0.3, 0.6, 0.0005), _shake = new(0, 0.16, 0.3, 0.05);
    private readonly Spring _swap = new(1, 0.36, 1), _label = new(1, 0.34, 0.8), _check = new(1, 0.45, 1), _glow = new(0, 0.6, 1), _roll = new(1, 0.38, 1);
    private readonly Spring _level = new(0, 0.25, 1), _wave = new(0, 0.7, 1), _track = new(1, 0.4, 0.8), _bubble = new(0, 0.45, 0.68);
    private readonly Spring _tabX = new(0, 0.32, 0.82, 0.05), _tabWidth = new(0, 0.32, 0.82, 0.05);
    private readonly Spring _attach = new(0, 0.5, 1);
    private Spring[] _springs = [];

    private readonly ScaleTransform _bodyScale = new();
    private readonly TranslateTransform _bodyShift = new(), _iconShift = new(), _labelShift = new(), _pillShift = new();
    private readonly TranslateTransform _bubbleShift = new();
    private readonly ScaleTransform _bubbleScale = new(), _iconScale = new(), _enterScale = new(), _ghostScale = new();
    private readonly TranslateTransform _enterShift = new(), _trackShift = new();

    private Color _tint = Colors.White;
    private double _ghostWidth = PanelWidth;
    private bool _moving;
    private TimeSpan _lastFrame;
    private FrameworkElement? _entering;

    /// <summary>Windows'ta animasyonlar kapatılmışsa ada da animasyon yapmaz.</summary>
    private static bool ReduceMotion => !SystemParameters.ClientAreaAnimation;

    private void PrepareMotion()
    {
        _springs = [_bodyWidth, _bodyHeight, _scale, _shake, _swap, _label, _check, _glow, _roll, _level, _wave, _track, _bubble, _tabX, _tabWidth, _attach];
        _attach.Snap(_settings.Attached ? 1 : 0);
        Island.RenderTransformOrigin = new Point(0.5, 0);
        Island.RenderTransform = new TransformGroup { Children = { _bodyScale, _bodyShift } };
        CompactIconHost.RenderTransform = new TransformGroup { Children = { _iconScale, _iconShift } };
        CompactRight.RenderTransform = _labelShift;
        TrackRow.RenderTransform = _trackShift;
        TabPill.RenderTransform = _pillShift;
        Bubble.RenderTransform = new TransformGroup { Children = { _bubbleScale, _bubbleShift } };
        GhostLayer.RenderTransformOrigin = new Point(0.5, 0);
        GhostLayer.RenderTransform = _ghostScale;
        ApplyFrame();
    }

    private void StartMotion()
    {
        if (ReduceMotion)
        {
            foreach (var spring in _springs) spring.Snap(spring.Target);
            ApplyFrame();
            FinishMotion();
            return;
        }

        if (_moving) return;
        _moving = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var time = ((RenderingEventArgs)e).RenderingTime;
        if (time == _lastFrame) return; // WPF aynı kareyi iki kez bildirebiliyor.
        // Yalnızca ses dalgası oynuyorsa saniyede 20 kare yeter; işlemciyi üç kat az yorar.
        var onlyWave = _lastFrame != TimeSpan.Zero && _springs.All(s => s.AtRest);
        if (onlyWave && time - _lastFrame < TimeSpan.FromMilliseconds(45)) return;
        // Bir kare gecikirse hareket sıçramasın, kaldığı yerden aksın.
        var seconds = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Min((time - _lastFrame).TotalSeconds, onlyWave ? 0.1 : 1 / 30.0);
        _lastFrame = time;

        foreach (var spring in _springs) spring.Step(seconds);
        CompactWave.Advance(seconds, _wave.Value);
        PillWave.Advance(seconds, _wave.Value);
        MusicWave.Advance(seconds, _wave.Value);
        ApplyFrame();
        if (_entering is not null && _swap.AtRest) FinishMotion(); // Dalga oynarken döngü sürer; geçiş artıkları beklemesin.
        if (_wave.Target > 0 || !_springs.All(s => s.AtRest)) return;

        CompositionTarget.Rendering -= OnFrame;
        _moving = false;
        FinishMotion();
    }

    private void ApplyFrame()
    {
        double w = Math.Max(_bodyWidth.Value, 1), h = Math.Max(_bodyHeight.Value, 1);
        // Şarkı hapı boyunda uçlar tam yuvarlaktır; ada daha da büyüdükçe köşeler açık hâlin köşesine iner.
        var radius = OpenRadius + (PillHeight / 2 - OpenRadius) * Math.Clamp(2 - h / PillHeight, 0, 1);
        var attach = Math.Clamp(_attach.Value, 0, 1);
        // Bitişik ada küçükken daha köşelidir; çentik gibi durur, hap gibi değil.
        var growth = Math.Clamp((h - CompactHeight) / (PillHeight - CompactHeight), 0, 1);
        radius += (12 + (OpenRadius - 12) * growth - radius) * attach;
        Island.SetShape(w, h, radius, _tint, _glow.Value, attach, SmallFlare + 4 * growth);
        // Yazılar bulanıklaşmasın diye tam piksele oturur.
        var pixel = VisualTreeHelper.GetDpi(this).DpiScaleY;
        _bodyShift.Y = _bubbleShift.Y = Math.Round(FloatingTop * (1 - attach) * pixel) / pixel;
        var gap = 7 + 9 * attach;
        var b = _bubble.Value;
        Bubble.SetShape(CompactHeight, CompactHeight, CompactHeight / 2 - 4 * attach, _tint, 0, attach, SmallFlare);
        Bubble.RenderTransformOrigin = new Point(0.5, 0.4 * (1 - attach));
        _bubbleScale.ScaleX = _bubbleScale.ScaleY = Math.Max(0, 0.6 + 0.4 * b);
        _bubbleShift.X = w / 2 + gap + CompactHeight / 2 - (1 - b) * (CompactHeight + gap);
        Bubble.Opacity = Math.Clamp(b * 4, 0, 1);
        _bodyScale.ScaleX = _bodyScale.ScaleY = _scale.Value;
        _bodyShift.X = _shake.Value;

        // Kapalı hâlin simgesi ve yazısı, gövde büyürken kenarlarla birlikte açılır.
        _iconShift.X = -w / 2 + 20;
        _labelShift.X = w / 2 - 14 - CompactRight.DesiredSize.Width / 2;
        _labelShift.Y = (1 - _label.Value) * 7;
        CompactRight.Opacity = Math.Clamp(_label.Value, 0, 1);
        _iconScale.ScaleX = _iconScale.ScaleY = 0.6 + 0.4 * _label.Value;
        CompactIcon.StrokeDashOffset = 10 * (1 - _check.Value);

        CompactText.Progress = TimerBig.Progress = _roll.Value;

        CompactLevel.Value = _level.Value;
        _trackShift.X = (1 - _track.Value) * 14;
        TrackRow.Opacity = Math.Clamp(_track.Value, 0, 1);

        _pillShift.X = _tabX.Value;
        TabPill.Width = Math.Max(0, _tabWidth.Value);

        // İçerik değişimi: eskisi bulanıklaşarak çekilir, yenisi hafifçe büyüyerek netleşir.
        var p = Math.Clamp(_swap.Value, 0, 1);
        var enter = Math.Clamp((p - 0.15) / 0.6, 0, 1);
        GhostSharp.Opacity = Math.Clamp(1 - p * 3.5, 0, 1);
        GhostSoft.Opacity = Math.Clamp(1 - p * 1.6, 0, 1) * Math.Clamp(p * 6, 0, 1);
        _ghostScale.ScaleX = _ghostScale.ScaleY = Math.Clamp(w / _ghostWidth, 0.4, 1);
        if (_entering is not null)
        {
            _entering.Opacity = enter;
            // Açılırken içerik gövdeyle birlikte büyür, kenarlardan kesilmiş görünmez.
            _enterScale.ScaleX = _enterScale.ScaleY = _entering == OpenView ? Math.Clamp(w / _openWidth, 0.4, 1.05)
                : _entering == MusicPill ? Math.Max(0.4, w / PillWidth) : 0.96 + 0.04 * p;
            _enterShift.Y = (1 - p) * -6;
        }

        CompactView.Opacity = IsOpen || _pill ? Math.Clamp(1 - p * 5, 0, 1) : _entering == CompactView ? enter : 1;
    }

    private void FinishMotion()
    {
        GhostSharp.Source = GhostSoft.Source = null;
        if (_entering is not null) _entering.RenderTransform = Transform.Identity;
        _entering = null;
        _closing = false;
        if (_bubble.Target == 0) Bubble.Visibility = Visibility.Collapsed;
        if (IsOpen || _pill) CompactView.Visibility = Visibility.Collapsed;
    }

    /// <summary>Çekilen içeriğin net ve bulanık birer fotoğrafını alır; canlı bulanıklık her karede hesaplanmaz.</summary>
    private void LeaveGhost(FrameworkElement leaving)
    {
        GhostSharp.Source = GhostSoft.Source = null;
        if (ReduceMotion || leaving.ActualWidth < 1 || leaving.ActualHeight < 1) return;

        _ghostWidth = leaving == MusicPill ? PillWidth : _openWidth;
        leaving.UpdateLayout();
        var origin = leaving.TranslatePoint(default, IslandContent);
        var size = new Size(leaving.ActualWidth, leaving.ActualHeight);
        // VisualBrush, öğenin ebeveyni içindeki kaymasını da çizer; çerçeveyi o kadar kaydırırız.
        var offset = VisualTreeHelper.GetOffset(leaving);
        var brush = new VisualBrush(leaving)
        {
            Stretch = Stretch.None,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(new Point(offset.X, offset.Y), size),
        };
        GhostSharp.Source = Photograph(brush, size, 0, VisualTreeHelper.GetDpi(this).DpiScaleX);
        GhostSoft.Source = Photograph(brush, size, GhostBlur, 0.5);
        Place(GhostSharp, origin, size, 0);
        Place(GhostSoft, origin, size, GhostBlur);
    }

    private static RenderTargetBitmap Photograph(Brush content, Size size, double blur, double scale)
    {
        var picture = new DrawingVisual();
        using (var drawing = picture.RenderOpen()) drawing.DrawRectangle(content, null, new Rect(new Point(blur, blur), size));
        if (blur > 0) picture.Effect = new BlurEffect { Radius = blur, RenderingBias = RenderingBias.Performance };
        var host = new ContainerVisual { Children = { picture } };
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling((size.Width + 2 * blur) * scale), (int)Math.Ceiling((size.Height + 2 * blur) * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Place(Image image, Point origin, Size size, double margin)
    {
        image.Margin = new Thickness(origin.X - margin, origin.Y - margin, 0, 0);
        image.Width = size.Width + 2 * margin;
        image.Height = size.Height + 2 * margin;
    }

    private void Enter(FrameworkElement content)
    {
        if (_entering is not null) (_entering.Opacity, _entering.RenderTransform) = (1, Transform.Identity);
        _entering = content;
        content.RenderTransformOrigin = new Point(0.5, 0);
        content.RenderTransform = new TransformGroup { Children = { _enterScale, _enterShift } };
        _swap.Snap(0);
        _swap.To(1);
    }

    private void MoveBody(double width, double height, double response, double damping)
    {
        // En, boydan bir nefes önde gider; büyüme bu yüzden "akar" gibi görünür.
        _bodyWidth.To(width, response * 0.94, damping);
        _bodyHeight.To(height, response, damping);
        StartMotion();
    }

    private void MoveTabPill()
    {
        var tab = _view switch { View.Note => NoteTab, View.Timer => TimerTab, View.Music => MusicTab, View.Shelf => ShelfTab, View.Settings => SettingsTab, View.Month or View.Day => CalendarTab, _ => null };
        if (tab is null) return;
        var x = tab.TranslatePoint(default, Header).X;
        var wasHidden = _tabWidth.Target == 0;
        _tabX.To(x);
        _tabWidth.To(tab.ActualWidth);
        if (!wasHidden) return;
        _tabX.Snap(x);
        _tabWidth.Snap(tab.ActualWidth);
    }

    /// <summary>iOS'un yanlış şifre titremesi gibi "olmadı" der.</summary>
    private void Shake()
    {
        if (ReduceMotion) return;
        _shake.Push(420);
        StartMotion();
    }

    private void Press(bool down)
    {
        _scale.To(down ? 0.97 : 1, down ? 0.2 : 0.34, down ? 1 : 0.5);
        StartMotion();
    }

    /// <summary>Kapalı adada yazı ve simge değişince yenisi yerine oturur.</summary>
    private void PopLabel()
    {
        _label.Snap(0);
        _label.To(1);
        StartMotion();
    }

    /// <summary>Kenar çizgisini etkin içeriğin rengine boyar; sıfır güç, nötr kenar demektir.</summary>
    private void Tint(string brush, double strength)
    {
        Tint(((SolidColorBrush)FindResource(brush)).Color, strength);
    }

    private void Tint(Color color, double strength)
    {
        var sameColor = strength == 0 || _tint == color;
        if (strength > 0) _tint = color;
        if (_glow.Target == strength && sameColor) return;
        _glow.To(strength);
        StartMotion();
    }

    private void RollDigits()
    {
        _roll.Snap(0);
        _roll.To(1);
        StartMotion();
    }

    /// <summary>Müzik görünümü açıkken şarkı değişirse yeni şarkı yandan kayarak gelir.</summary>
    private void PopTrack()
    {
        _track.Snap(0);
        _track.To(1);
        StartMotion();
    }

    private void DrawCheck()
    {
        _check.Snap(0);
        _check.To(1);
        StartMotion();
    }
}
