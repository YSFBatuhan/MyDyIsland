using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MyDyIsland;

/// <summary>Müzik çalarken görünen küçük ses dalgası. İlerlemesini pencerenin kare döngüsü verir.</summary>
public sealed class WaveBars : FrameworkElement
{
    private static readonly (double Speed, double Offset, double Still)[] Bars =
        [(5.1, 0.0, 0.45), (7.3, 1.7, 0.8), (6.2, 3.9, 0.6), (8.4, 5.2, 0.95), (5.7, 2.6, 0.5)];

    private double _time, _speed;
    private Brush _brush = Brushes.White;

    public WaveBars() => (Width, Height) = (21, 16);

    public Color Color
    {
        set
        {
            _brush = new SolidColorBrush(value);
            _brush.Freeze();
            InvalidateVisual();
        }
    }

    /// <summary>speed 1 tam hareket, 0 durağan; arada yumuşakça yavaşlar.</summary>
    public void Advance(double seconds, double speed)
    {
        if (speed == 0 && _speed == 0) return;
        _time += seconds;
        _speed = speed;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        const double width = 2.6, gap = 2;
        for (var i = 0; i < Bars.Length; i++)
        {
            var (speed, offset, still) = Bars[i];
            var dance = 0.55 + 0.3 * Math.Sin(_time * speed + offset) + 0.15 * Math.Sin(_time * speed * 1.7 + offset * 2);
            var height = Math.Max(width, 14 * (still * 0.7 * (1 - _speed) + dance * _speed));
            drawing.DrawRoundedRectangle(_brush, null, new Rect(i * (width + gap), (16 - height) / 2, width, height), width / 2, width / 2);
        }
    }
}

/// <summary>Yuvarlak uçlu seviye çubuğu. Interactive ise sürüklenir, ok tuşları ve tekerlekle değişir.</summary>
public sealed class LevelBar : FrameworkElement
{
    private double _value;
    private Brush? _fill; // Boşsa yazı rengi.

    public bool Interactive { get; set; }
    public double Thickness { get; set; } = 5;
    public bool IsDragging => IsMouseCaptured;
    public event Action<double>? Changed;

    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (value == _value) return;
            _value = value;
            InvalidateVisual();
        }
    }

    public Brush Fill
    {
        set
        {
            _fill = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var bounds = new Rect(RenderSize);
        drawing.DrawRectangle(Brushes.Transparent, null, bounds); // Tıklanacak alan çubuktan geniş olsun.
        var thickness = Thickness + (Interactive && (IsMouseOver || IsKeyboardFocused) ? 3 : 0);
        var y = (bounds.Height - thickness) / 2;
        var line = new RectangleGeometry(new Rect(0, y, bounds.Width, thickness), thickness / 2, thickness / 2);
        drawing.DrawGeometry((Brush)FindResource("Track"), null, line);
        drawing.PushClip(line);
        drawing.DrawRectangle(_fill ?? (Brush)FindResource("Ink"), null, new Rect(0, y, bounds.Width * _value, thickness));
        drawing.Pop();
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!Interactive) return;
        CaptureMouse();
        Pick(e.GetPosition(this).X / ActualWidth);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) Pick(e.GetPosition(this).X / ActualWidth);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!Interactive) return;
        Pick(_value + Math.Sign(e.Delta) * 0.04);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Interactive || e.Key is not (Key.Left or Key.Right)) return;
        Pick(_value + (e.Key == Key.Right ? 0.04 : -0.04));
        e.Handled = true;
    }

    private void Pick(double value)
    {
        Value = value;
        Changed?.Invoke(_value);
    }
}
