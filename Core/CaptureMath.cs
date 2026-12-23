namespace MyDyIsland.Core;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>İki köşeden, ekranın dışına taşmayan alan.</summary>
    public static PixelRect Between(double x1, double y1, double x2, double y2, int screenWidth, int screenHeight)
    {
        int left = Clamp(Math.Min(x1, x2), screenWidth), right = Clamp(Math.Max(x1, x2), screenWidth);
        int top = Clamp(Math.Min(y1, y2), screenHeight), bottom = Clamp(Math.Max(y1, y2), screenHeight);
        return new(left, top, right - left, bottom - top);
        static int Clamp(double v, int max) => (int)Math.Clamp(Math.Round(v), 0, max);
    }

    /// <summary>Video kodlayıcıları çift sayılı boyut ister; en az 64 piksel olacak şekilde ekranın içinde düzeltir.</summary>
    public PixelRect ForVideo(int screenWidth, int screenHeight)
    {
        int w = Math.Min(Math.Max(Width, 64), screenWidth) & ~1, h = Math.Min(Math.Max(Height, 64), screenHeight) & ~1;
        return new(Math.Min(X, screenWidth - w), Math.Min(Y, screenHeight - h), w, h);
    }
}

public readonly record struct VideoSettings(uint Width, uint Height, uint Bitrate)
{
    /// <summary>H.264 en fazla 4096 piksel kenarı destekler; daha büyük ekran küçültülerek kaydedilir.</summary>
    public static VideoSettings For(int width, int height, int framesPerSecond)
    {
        var scale = Math.Min(1, 4096.0 / Math.Max(width, height));
        uint w = (uint)(width * scale) & ~1u, h = (uint)(height * scale) & ~1u;
        return new(w, h, (uint)Math.Clamp(Math.Round(0.12 * w * h * framesPerSecond), 2_000_000, 40_000_000));
    }
}
