namespace MyDyIsland.Core;

/// <summary>Uygulama simgelerini aynı boyda ve düzgün köşeli göstermek için gereken ölçüler. Pikseller BGRA sıralıdır.</summary>
public static class IconMath
{
    private const byte Visible = 24;

    /// <summary>Simgenin çevresindeki saydam boşluk atılınca kalan kare alan. Tamamen boşsa null.</summary>
    public static PixelRect? ContentSquare(byte[] pixels, int width, int height)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (pixels[(y * width + x) * 4 + 3] < Visible) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }

        if (right < 0) return null;
        var size = Math.Min(Math.Max(right - left, bottom - top) + 1, Math.Min(width, height));
        var x0 = Math.Clamp((left + right + 1 - size) / 2, 0, width - size);
        var y0 = Math.Clamp((top + bottom + 1 - size) / 2, 0, height - size);
        return new(x0, y0, size, size);
    }

    /// <summary>Köşeleri dolu, yani tam kare mi? Öyleyse gösterirken köşeleri yuvarlanır.</summary>
    public static bool IsFullSquare(byte[] pixels, int width, PixelRect area)
    {
        bool Solid(int x, int y) => pixels[(y * width + x) * 4 + 3] > 200;
        int inset = area.Width / 32, right = area.X + area.Width - 1 - inset, bottom = area.Y + area.Height - 1 - inset;
        return Solid(area.X + inset, area.Y + inset) && Solid(right, area.Y + inset)
            && Solid(area.X + inset, bottom) && Solid(right, bottom);
    }
}
