using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace MyDyIsland;

/// <summary>Görüntüdeki yazıyı Windows'un kendi tanıyıcısıyla okur. İnternete çıkmaz.</summary>
internal static class TextFinder
{
    private const int SmallText = 900;

    /// <summary>IsTurkish false ise Türkçe paket kurulu değildir; ğ, ş, ı gibi harfler yanlış çıkabilir.</summary>
    public static async Task<(string Text, bool IsTurkish)> ReadAsync(BitmapSource image)
    {
#if DEMO
        await Task.Delay(300);
        return ("Toplantı notları\nBütçe cuma günü onaylanacak.\nSunum: Ayşe, Işıl", true);
#else
        return await Task.Run(async () =>
        {
            var turkish = new Language("tr");
            var isTurkish = OcrEngine.IsLanguageSupported(turkish);
            var engine = (isTurkish ? OcrEngine.TryCreateFromLanguage(turkish) : OcrEngine.TryCreateFromUserProfileLanguages())
                ?? throw new NotSupportedException("Windows'ta yazı tanıma paketi kurulu değil.");

            // Küçük yazılar büyütülünce çok daha doğru okunur; çok büyük görüntü ise sınırın altına iner.
            var longest = Math.Max(image.PixelWidth, image.PixelHeight);
            var scale = Math.Min(longest < SmallText ? 2.0 : 1.0, (double)OcrEngine.MaxImageDimension / longest);
            BitmapSource ready = scale == 1 ? image : new TransformedBitmap(image, new ScaleTransform(scale, scale));
            ready = new FormatConvertedBitmap(ready, PixelFormats.Pbgra32, null, 0);
            int width = ready.PixelWidth, height = ready.PixelHeight;
            var pixels = new byte[width * height * 4];
            ready.CopyPixels(pixels, width * 4, 0);

            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(bitmap);
            return (string.Join('\n', result.Lines.Select(l => l.Text)), isTurkish);
        });
#endif
    }
}
