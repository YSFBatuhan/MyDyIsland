using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>
/// Cam görünümün zemini: duvar kâğıdının bulanık, koyultulmuş ya da açılmış, posta pulu kadar bir kopyası.
/// Ekranı sürekli okuyup bulanıklaştırmak bilgisayarı yorardı; duvar kâğıdı ise yalnızca değişince okunur.
/// </summary>
internal static class Wallpaper
{
    private const int GlassWidth = 96;

    /// <summary>Windows ayarlarındaki "Saydamlık efektleri".</summary>
    public static bool TransparencyIsOn =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1) is not 0;

    /// <summary>Duvar kâğıdı değişmedikçe aynı kalan iz.</summary>
    public static string Stamp()
    {
        var path = Find();
        return path is null ? $"#{Native.DesktopColor():X6}" : $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
    }

    public static Task<BitmapSource> LoadGlassAsync(double screenWidth, double screenHeight, bool light) => Task.Run(() => LoadGlass(screenWidth / screenHeight, light));

    private static string? Find()
    {
        var path = Native.WallpaperPath();
        if (File.Exists(path)) return path;
        // Slayt gösterisi ve temalarda asıl dosya silinmiş olabilir; Windows'un kendi kopyasına bakılır.
        var copy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return path != "" && File.Exists(copy) ? copy : null;
    }

    private static BitmapSource LoadGlass(double aspect, bool light)
    {
        var height = Math.Max(1, (int)Math.Round(GlassWidth / aspect));
        var pixels = new byte[GlassWidth * height * 4];
        if (!TryRead(aspect, height, pixels))
        {
            var color = Native.DesktopColor(); // 0xBBGGRR
            for (var i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)(color >> 16), (byte)(color >> 8), (byte)color);
        }

        GlassMath.Frost(pixels, GlassWidth, height, 4, light);
        var glass = BitmapSource.Create(GlassWidth, height, 96, 96, PixelFormats.Bgr32, null, pixels, GlassWidth * 4);
        glass.Freeze();
        return glass;
    }

    private static bool TryRead(double aspect, int height, byte[] pixels)
    {
        try
        {
            if (Find() is not { } path) return false;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = GlassWidth * 3;
            image.StreamSource = file;
            image.EndInit();

            // "Doldur" yerleşimi gibi: ekranın oranına göre ortadan kırpılır.
            double w = image.PixelWidth, h = image.PixelHeight;
            double cropWidth = Math.Min(w, h * aspect), cropHeight = Math.Min(h, w / aspect);
            var area = new Int32Rect((int)((w - cropWidth) / 2), (int)((h - cropHeight) / 2), Math.Max(1, (int)cropWidth), Math.Max(1, (int)cropHeight));
            var small = new TransformedBitmap(new CroppedBitmap(image, area), new ScaleTransform((double)GlassWidth / area.Width, (double)height / area.Height));
            var plain = new FormatConvertedBitmap(small, PixelFormats.Bgr32, null, 0);
            // Yuvarlama yüzünden bir piksel eksik ya da fazla çıkabilir.
            plain.CopyPixels(new Int32Rect(0, 0, Math.Min(GlassWidth, plain.PixelWidth), Math.Min(height, plain.PixelHeight)), pixels, GlassWidth * 4, 0);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
            or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            return false; // Okunamayan duvar kâğıdı yerine masaüstü rengi kullanılır.
        }
    }
}
