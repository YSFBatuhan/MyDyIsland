using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>
/// Farenin bulunduğu ekranın donmuş hâlini gösterir ve alan seçtirir. Sürükleme alanı, tek tıklama bütün ekranı seçer.
/// Görüntü canlı değil fotoğraf olduğu için seçerken ekrandaki hiçbir şey kaybolmaz.
/// </summary>
internal sealed class ScreenPicker : Window
{
    private readonly Native.Rect _monitor;
    private readonly BitmapSource _frozen;
    private readonly Canvas _canvas = new();
    private readonly System.Windows.Shapes.Rectangle[] _shades = new System.Windows.Shapes.Rectangle[4];
    private readonly System.Windows.Shapes.Rectangle _outline;
    private readonly Border _hint, _sizeTag;
    private readonly TextBlock _sizeText = new() { FontSize = 12 };
    private readonly TaskCompletionSource<PixelRect?> _picked = new();
    private Point? _start;

    public nint MonitorHandle { get; }
    public int PixelWidth => _frozen.PixelWidth;
    public int PixelHeight => _frozen.PixelHeight;

    /// <param name="recording">Video için ses seçimleri; ekran görüntüsünde boş.</param>
    public ScreenPicker(Settings? recording, Brush accent)
    {
        (MonitorHandle, _monitor) = Native.MonitorAtCursor();
        _frozen = Native.CaptureScreen(_monitor);

        Title = "MyDyIsland alan seçimi";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");

        var shade = new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0));
        shade.Freeze();
        for (var i = 0; i < 4; i++) _canvas.Children.Add(_shades[i] = new() { Fill = shade });
        _outline = new() { Stroke = accent, StrokeThickness = 1.5, Visibility = Visibility.Collapsed };
        _canvas.Children.Add(_outline);
        _sizeTag = Label(_sizeText, 8);
        _sizeTag.IsHitTestVisible = false;
        _sizeTag.Visibility = Visibility.Collapsed;
        _canvas.Children.Add(_sizeTag);
        var hint = new StackPanel();
        hint.Children.Add(new TextBlock
        {
            Text = (recording is not null ? T("Kaydedilecek alanı sürükle", "Drag over the area to record") : T("Alanı sürükleyerek seç", "Drag to select an area")) + T("    Tıkla: tüm ekran    Esc: vazgeç", "    Click: full screen    Esc: cancel"), FontSize = 14,
        });
        if (recording is not null)
        {
            var sounds = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 2) };
            sounds.Children.Add(SoundChoice(T("Bilgisayar sesi", "Computer sound"), accent, recording.RecordSound, on => recording.RecordSound = on, recording));
            sounds.Children.Add(SoundChoice(T("Mikrofon", "Microphone"), accent, recording.RecordMicrophone, on => recording.RecordMicrophone = on, recording));
            hint.Children.Add(sounds);
        }

        _hint = Label(hint, 16);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Bottom;
        _hint.Margin = new Thickness(0, 0, 0, 72);

        var picture = new Image { Source = _frozen, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
        Content = new Grid { Children = { picture, _canvas, _hint } };
    }

    private static Border SoundChoice(string name, Brush accent, bool on, Action<bool> save, Settings settings)
    {
        var text = new TextBlock { FontSize = 13, Foreground = Brushes.White };
        var choice = new Border { CornerRadius = new(13), Padding = new(12, 5, 12, 6), Margin = new(4, 0, 4, 0), Cursor = Cursors.Hand, Child = text };
        void Show()
        {
            text.Text = name + (on ? T(": açık", ": on") : T(": kapalı", ": off"));
            choice.Background = on ? accent : new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x40));
        }

        choice.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // Alan seçimi başlamasın.
            on = !on;
            save(on);
            settings.Save();
            Show();
        };
        Show();
        return choice;
    }

    /// <returns>Ekrana göre piksel cinsinden alan; vazgeçilirse null.</returns>
    public Task<PixelRect?> PickAsync()
    {
        Show();
        Activate();
        Shade(new Rect(0, 0, 0, 0));
        return _picked.Task;
    }

    public BitmapSource Crop(PixelRect area)
    {
        // Kopyası alınır ki koca ekran görüntüsü bellekte tutulmasın.
        var copy = new WriteableBitmap(new CroppedBitmap(_frozen, new Int32Rect(area.X, area.Y, area.Width, area.Height)));
        copy.Freeze();
        return copy;
    }

    /// <summary>Seçilen görüntüyü küçülterek verilen ekran noktasına (adaya) uçurur.</summary>
    public async Task FlyAsync(BitmapSource image, PixelRect area, Point targetOnScreen)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        double sx = ActualWidth / PixelWidth, sy = ActualHeight / PixelHeight;
        double width = area.Width * sx, height = area.Height * sy;
        var target = new Point((targetOnScreen.X - _monitor.Left) * sx, (targetOnScreen.Y - _monitor.Top) * sy);

        var flying = new Border
        {
            Width = width, Height = height, BorderBrush = Brushes.White, BorderThickness = new Thickness(2),
            Background = new ImageBrush(image), RenderTransformOrigin = new Point(0.5, 0.5),
        };
        var scale = new ScaleTransform();
        var move = new TranslateTransform();
        flying.RenderTransform = new TransformGroup { Children = { scale, move } };
        Canvas.SetLeft(flying, area.X * sx);
        Canvas.SetTop(flying, area.Y * sy);
        _canvas.Children.Clear();
        _hint.Visibility = Visibility.Collapsed;
        _canvas.Children.Add(flying);
        Cursor = Cursors.Arrow;

        var smallest = Math.Min(1, 90 / Math.Max(width, height));
        double dx = target.X - (area.X * sx + width / 2), dy = target.Y - (area.Y * sy + height / 2);
        // Yukarı çıkış yana kaymadan biraz geç başlar gibi görünsün diye ayrı yaylar: yol hafif kavisli olur.
        Spring size = new(0, 0.42, 1), across = new(0, 0.36, 1), up = new(0, 0.48, 1);
        foreach (var spring in new[] { size, across, up }) spring.To(1);

        var done = new TaskCompletionSource();
        var last = TimeSpan.Zero;
        void Frame(object? sender, EventArgs e)
        {
            var time = ((RenderingEventArgs)e).RenderingTime;
            if (time == last) return;
            var seconds = last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((time - last).TotalSeconds, 1 / 30.0);
            last = time;
            foreach (var spring in new[] { size, across, up }) spring.Step(seconds);
            scale.ScaleX = scale.ScaleY = 1 + (smallest - 1) * size.Value;
            (move.X, move.Y) = (dx * across.Value, dy * up.Value);
            if (up.Value > 0.985) done.TrySetResult();
        }

        CompositionTarget.Rendering += Frame;
        await done.Task;
        CompositionTarget.Rendering -= Frame;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        Native.HideFromAltTab(handle);
        // Önce doğru ekrana taşı (ölçek değişebilir), sonra o ekranın tam boyunu ver.
        Native.Cover(handle, _monitor);
        Native.Cover(handle, _monitor);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_picked.Task.IsCompleted) return;
        _start = e.GetPosition(this);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_start is not { } start || _picked.Task.IsCompleted) return;
        var area = Pixels(start, e.GetPosition(this));
        var rect = new Rect(start, e.GetPosition(this));
        rect.Intersect(new Rect(RenderSize));
        if (rect.IsEmpty) return;
        _hint.Visibility = Visibility.Collapsed;
        _outline.Visibility = _sizeTag.Visibility = Visibility.Visible;
        Shade(rect);
        Put(_outline, new Rect(rect.X - 1, rect.Y - 1, rect.Width + 2, rect.Height + 2));
        _sizeText.Text = $"{area.Width} × {area.Height}";
        Canvas.SetLeft(_sizeTag, rect.X);
        Canvas.SetTop(_sizeTag, rect.Bottom + 34 < ActualHeight ? rect.Bottom + 8 : Math.Max(0, rect.Bottom - 34));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_start is not { } start) return;
        _start = null;
        ReleaseMouseCapture();
        var area = Pixels(start, e.GetPosition(this));
        _picked.TrySetResult(area.Width < 6 || area.Height < 6 ? new PixelRect(0, 0, PixelWidth, PixelHeight) : area);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => _picked.TrySetResult(null);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) _picked.TrySetResult(null);
    }

    protected override void OnDeactivated(EventArgs e) => _picked.TrySetResult(null);
    protected override void OnClosed(EventArgs e) => _picked.TrySetResult(null);

    private PixelRect Pixels(Point a, Point b)
    {
        double sx = PixelWidth / ActualWidth, sy = PixelHeight / ActualHeight;
        return PixelRect.Between(a.X * sx, a.Y * sy, b.X * sx, b.Y * sy, PixelWidth, PixelHeight);
    }

    private void Shade(Rect hole)
    {
        double w = ActualWidth, h = ActualHeight;
        Put(_shades[0], new Rect(0, 0, w, hole.Top));
        Put(_shades[1], new Rect(0, hole.Bottom, w, h - hole.Bottom));
        Put(_shades[2], new Rect(0, hole.Top, hole.Left, hole.Height));
        Put(_shades[3], new Rect(hole.Right, hole.Top, w - hole.Right, hole.Height));
    }

    private static void Put(FrameworkElement element, Rect rect)
    {
        Canvas.SetLeft(element, rect.X);
        Canvas.SetTop(element, rect.Y);
        (element.Width, element.Height) = (Math.Max(0, rect.Width), Math.Max(0, rect.Height));
    }

    private static Border Label(FrameworkElement content, double padding)
    {
        var label = new Border
        {
            Background = Brushes.Black, CornerRadius = new CornerRadius(padding),
            Padding = new Thickness(padding, padding / 2, padding, padding / 2), Child = content,
        };
        TextElement.SetForeground(label, Brushes.White);
        return label;
    }
}
