namespace MyDyIsland.Core;

public static class Tones
{
    private const double Darkest = 0.16; // Beyaz camın üstünde 4,5 kat karşıtlığı tutan parlaklık.

    /// <summary>Canlı bir rengi, tonunu bozmadan beyaz zeminde okunacak kadar koyultur.</summary>
    public static (byte R, byte G, byte B) ForLight(byte r, byte g, byte b)
    {
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double Brightness(double k) => 0.2126 * Linear(r / 255.0 * k) + 0.7152 * Linear(g / 255.0 * k) + 0.0722 * Linear(b / 255.0 * k);
        var scale = 1.0;
        while (scale > 0.1 && Brightness(scale) > Darkest) scale -= 0.02;
        return ((byte)(r * scale), (byte)(g * scale), (byte)(b * scale));
    }
}
