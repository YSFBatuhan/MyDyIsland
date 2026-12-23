using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MyDyIsland;

/// <summary>
/// Değişen karakterleri kayarak yenileyen yazı (saat ve geri sayım için). Rakamlar eşit genişliktedir, yazı titremez.
/// Kendi zamanlayıcısı yoktur; ilerlemeyi pencerenin yayı verir.
/// </summary>
public sealed class RollingText : FrameworkElement
{
    private string _text = "", _old = "";
    private double _progress = 1;
    private double _digitWidth;
    private Brush _brush = Brushes.White;

    public double FontSize { get; set; } = 13;
    public FontFamily FontFamily { get; set; } = new("Segoe UI Variable Text, Segoe UI");

    public string Text => _text;

    public Brush Foreground
    {
        get => _brush;
        set
        {
            if (_brush == value) return;
            _brush = value;
            InvalidateVisual();
        }
    }

    public double Progress
    {
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (value == _progress) return;
            _progress = value;
            InvalidateVisual();
        }
    }

    /// <returns>Yazı değiştiyse true.</returns>
    public bool Show(string text)
    {
        if (text == _text) return false;
        _old = text.Length == _text.Length ? _text : text; // Uzunluk değişince karakterler eşleşmez, doğrudan yenilenir.
        _text = text;
        InvalidateMeasure();
        InvalidateVisual();
        return true;
    }

    protected override Size MeasureOverride(Size available)
    {
        _digitWidth = "0123456789".Max(c => Glyph(c).WidthIncludingTrailingWhitespace);
        return new Size(_text.Sum(Advance), Glyph('0').Height);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double x = 0, travel = FontSize * 0.4;
        for (var i = 0; i < _text.Length; i++)
        {
            var advance = Advance(_text[i]);
            if (_progress < 1 && _old[i] != _text[i])
            {
                Draw(drawing, _old[i], x, advance, -travel * _progress, 1 - _progress);
                Draw(drawing, _text[i], x, advance, travel * (1 - _progress), _progress);
            }
            else Draw(drawing, _text[i], x, advance, 0, 1);

            x += advance;
        }
    }

    private void Draw(DrawingContext drawing, char c, double x, double advance, double y, double opacity)
    {
        var glyph = Glyph(c);
        if (opacity < 1) drawing.PushOpacity(opacity);
        drawing.DrawText(glyph, new Point(x + (advance - glyph.WidthIncludingTrailingWhitespace) / 2, y));
        if (opacity < 1) drawing.Pop();
    }

    private double Advance(char c) => char.IsAsciiDigit(c) ? _digitWidth : Glyph(c).WidthIncludingTrailingWhitespace;

    private FormattedText Glyph(char c) => new(c.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), FontSize, _brush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);
}
