using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyDyIsland;

/// <summary>
/// Adanın gövdesi: düz renk ya da cam. Boyu her karede yerleşim (layout) hesaplatmadan, ondalıklı değerlerle çizilir;
/// piksel piksel atlamaması ve hafif kalması bu sayededir. İçerik sabit durur, gövde yalnızca onu kırpar.
/// </summary>
public sealed class IslandBody : Decorator
{
    private const double CornerSmoothing = 0.6; // iOS simgelerindeki sürekli köşenin değeri.

    private static readonly double[] GlowWidths = [18, 14, 10, 7, 4];
    /// <summary>Üst üste binen halkalar: içeride koyu, dışarı doğru sönen yumuşak gölge.</summary>
    private static readonly (double Reach, Brush Brush)[] Shadow =
        [(1, Black(3)), (0.84, Black(4)), (0.68, Black(6)), (0.52, Black(8)), (0.36, Black(11)), (0.2, Black(13))];
    private static readonly Brush Shine = Frozen(new LinearGradientBrush(Color.FromArgb(0x1C, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)
    {
        MappingMode = BrushMappingMode.Absolute, StartPoint = new(0, 0), EndPoint = new(0, 70),
    });

    private Brush? _glass;
    private Brush _body = Brushes.Black;
    private bool _light;

    private double _width, _height, _radius, _glow, _attach, _flare;
    private Color _tint = Colors.White;

    /// <param name="attach">0: havada duran ada. 1: ekranın üst kenarına bitişik, üstü düz.</param>
    /// <param name="flare">Bitişikken iki yanın ekran kenarına kavuştuğu eğrinin yarıçapı.</param>
    public void SetShape(double width, double height, double radius, Color tint, double glow, double attach, double flare)
    {
        if ((width, height, radius, tint, glow, attach, flare) == (_width, _height, _radius, _tint, _glow, _attach, _flare)) return;
        (_width, _height, _radius, _tint, _glow, _attach, _flare) = (width, height, radius, tint, glow, attach, flare);
        Child.Clip = Outline(0, RenderSize.Width);
        InvalidateVisual();
    }

    public void SetTheme(Brush body, bool light)
    {
        (_body, _light) = (body, light);
        InvalidateVisual();
    }

    /// <param name="image">Cam zemin; null ise gövde düz renktir.</param>
    /// <param name="place">Resmin, bu öğenin koordinatlarında kapladığı yer (bütün ekran).</param>
    public void SetGlass(ImageSource? image, double opacity, Rect place)
    {
        if (image is null) _glass = null;
        else
        {
            _glass = new ImageBrush(image) { Opacity = opacity, Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = place };
            _glass.Freeze();
        }

        InvalidateVisual();
    }

    /// <summary>Gölge adadan sayılmaz; fare yalnızca gövdenin üstündeyken adanın üstündedir.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        _width > 0 && Child?.Clip?.FillContains(hit.HitPoint) == true ? new PointHitTestResult(this, hit.HitPoint) : null;

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var size = base.ArrangeOverride(arrangeSize);
        if (Child is not null) Child.Clip = Outline(0, size.Width);
        return size;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_width <= 0) return;
        // Koyu pencerelerin üstünde kaybolmasın diye saç teli inceliğinde açık kenar; etkin içeriğin rengini alır.
        // Beyaz temada kenar bunun tersi, soluk bir koyu çizgidir.
        byte rim = _light ? (byte)0 : (byte)255;
        var line = Color.FromArgb((byte)((_light ? 0x22 : 0x30) + 0xB0 * _glow), Mix(rim, _tint.R), Mix(rim, _tint.G), Mix(rim, _tint.B));
        var body = Outline(0, RenderSize.Width);
        if (_glass is null && !_light) drawing.DrawGeometry(_body, null, body);
        else
        {
            // Ada büyüdükçe masaüstünden daha çok yükselir, gölgesi de genişler.
            var spread = Math.Clamp(4 + (_height - 32) / 10, 4, 20);
            // Bitişikken gölge, kenarlardaki eğriler yokmuş gibi dümdüz ekranın üstüne kadar çıkar.
            var outline = _attach > 0.5 ? Outline(0, RenderSize.Width, flared: false) : body;
            drawing.PushTransform(new TranslateTransform(0, spread / 4 * (1 - _attach)));
            foreach (var (reach, brush) in Shadow) drawing.DrawGeometry(null, new Pen(brush, 2 * spread * reach) { LineJoin = PenLineJoin.Round }, outline);
            drawing.Pop();
            drawing.DrawGeometry(_glass ?? _body, null, body);
            if (_glass is not null && _attach < 1)
            {
                drawing.PushOpacity(1 - _attach);
                drawing.DrawGeometry(Shine, null, body);
                drawing.Pop();
            }
        }

        // Kenardan içeri sızan parıltı: üst üste binen soluk çizgiler. Bulanıklık efekti her karede pahalı olurdu.
        if (_glow > 0.01)
        {
            var soft = new SolidColorBrush(Color.FromArgb((byte)(26 * _glow), _tint.R, _tint.G, _tint.B));
            drawing.PushClip(body);
            foreach (var width in GlowWidths) drawing.DrawGeometry(null, new Pen(soft, width), body);
            drawing.Pop();
        }

        drawing.DrawGeometry(null, new Pen(new SolidColorBrush(line), 1), Outline(0.5, RenderSize.Width));
    }

    private static Brush Black(byte alpha) => Frozen(new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private byte Mix(byte from, byte to) => (byte)(from + (to - from) * _glow);

    private StreamGeometry Outline(double inset, double available, bool flared = true)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            // Geçişin ilk yarısında üst köşeler düzleşir, ikinci yarısında kenarlar ekranın üstüne doğru açılır.
            var flat = Math.Clamp(_attach * 2, 0, 1);
            var flare = !flared ? 0 : Math.Max(0, _attach * 2 - 1) * _flare;
            var top = inset * (1 - flat);
            double w = _width - 2 * inset, h = _height - inset - top;
            AddOutline(g, (available - w) / 2, top, w, h, Math.Max(0, (_radius - inset) * (1 - flat)), Math.Max(0, _radius - inset), flare, flat < 1);
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>
    /// Köşeler Apple'ın "continuous corner" köşesidir: düz kenardan yaya, eğrilik sıçramadan geçilir.
    /// Kenar kısaldıkça yumuşatma azalır ve şekil kendiliğinden tam hapa dönüşür.
    /// Ekrana bitişikken üst kenar çizilmez, yalnızca doldurulur.
    /// </summary>
    private static void AddOutline(StreamGeometryContext g, double x, double y, double w, double h, double topRadius, double bottomRadius, double flare, bool strokeTop)
    {
        var half = Math.Min(w, h) / 2;

        double Reach(double r) => Math.Min((1 + CornerSmoothing) * Math.Min(r, half), half);

        // (ux,uy) köşeye giden, (vx,vy) köşeden çıkan yön.
        void Corner(double radius, double cx, double cy, double ux, double uy, double vx, double vy, bool stroked = true)
        {
            var r = Math.Min(radius, half);
            if (r < 0.01)
            {
                g.LineTo(new(cx, cy), stroked, true);
                return;
            }

            var reach = Reach(r);
            var smoothing = reach / r - 1;
            var arc = Math.PI / 2 * (1 - smoothing);
            var chord = Math.Sin(arc / 2) * r * Math.Sqrt(2);
            var beta = Math.PI / 4 * smoothing;
            var c = r * Math.Tan((Math.PI / 2 - arc) / 4) * Math.Cos(beta);
            var d = c * Math.Tan(beta);
            var b = (reach - chord - c - d) / 3;
            var a = 2 * b;

            Point At(double u, double v) => new(cx + ux * (u - reach) + vx * v, cy + uy * (u - reach) + vy * v);
            g.LineTo(At(0, 0), stroked, true);
            g.BezierTo(At(a, 0), At(a + b, 0), At(a + b + c, d), true, true);
            g.ArcTo(At(a + b + c + chord, d + chord), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
            g.BezierTo(At(reach, reach - a - b), At(reach, reach - a), At(reach, reach), true, true);
        }

        var curve = new Size(flare, flare);
        g.BeginFigure(new Point(flare > 0 ? x - flare : x + Reach(topRadius), y), true, strokeTop);
        if (flare > 0)
        {
            g.LineTo(new(x + w + flare, y), false, true);
            g.ArcTo(new(x + w, y + flare), curve, 0, false, SweepDirection.Counterclockwise, true, true);
        }
        else Corner(topRadius, x + w, y, 1, 0, 0, 1, strokeTop);

        Corner(bottomRadius, x + w, y + h, 0, 1, -1, 0);
        Corner(bottomRadius, x, y + h, -1, 0, 0, -1);
        if (flare > 0)
        {
            g.LineTo(new(x, y + flare), true, true);
            g.ArcTo(new(x - flare, y), curve, 0, false, SweepDirection.Counterclockwise, true, true);
        }
        else Corner(topRadius, x, y, 0, -1, 1, 0);
    }
}
