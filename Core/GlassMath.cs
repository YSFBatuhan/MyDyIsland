namespace MyDyIsland.Core;

/// <summary>Duvar kâğıdının küçük kopyasından cam zemini hazırlar. Bir kez hesaplanır; ada hareket ederken yalnızca resim olarak çizilir.</summary>
public static class GlassMath
{
    private const double Saturation = 1.5, Share = 0.17, DarkFloor = 9, LightFloor = 212;

    /// <param name="pixels">BGRA, satırlar arası boşluksuz. Yerinde değiştirilir.</param>
    public static void Frost(byte[] pixels, int width, int height, int radius, bool light = false)
    {
        // Üç kutu bulanıklığı, gauss bulanıklığına çok yakındır.
        var other = new byte[pixels.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            Blur(pixels, other, width, height, radius, 4, width * 4);
            Blur(other, pixels, height, width, radius, width * 4, 4);
        }

        // Duvar kâğıdından küçük bir pay kalır; koyu camda siyaha, beyaz camda beyaza yakın bir zemine eklenir.
        var floor = light ? LightFloor : DarkFloor;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var grey = 0.114 * pixels[i] + 0.587 * pixels[i + 1] + 0.299 * pixels[i + 2];
            for (var c = 0; c < 3; c++)
                pixels[i + c] = (byte)Math.Clamp(floor + Share * (grey + (pixels[i + c] - grey) * Saturation), 0, 255);
            pixels[i + 3] = 255;
        }
    }

    private static void Blur(byte[] from, byte[] to, int length, int lines, int radius, int step, int lineStep)
    {
        var size = 2 * radius + 1;
        for (var line = 0; line < lines; line++)
        {
            for (var c = 0; c < 4; c++)
            {
                var start = line * lineStep + c;
                int At(int i) => from[start + Math.Clamp(i, 0, length - 1) * step];
                var sum = 0;
                for (var i = -radius; i <= radius; i++) sum += At(i);
                for (var i = 0; i < length; i++)
                {
                    to[start + i * step] = (byte)((sum + radius) / size);
                    sum += At(i + radius + 1) - At(i - radius);
                }
            }
        }
    }
}
