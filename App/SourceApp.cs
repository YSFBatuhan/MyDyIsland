using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Müziği çalan uygulama. Tint, simgenin rengi belirgin değilse (çok renkli ya da gri) boştur.</summary>
internal sealed record SourceApp(string Name, BitmapSource Icon, bool IsFullSquare, Color? Tint)
{
    private const int IconSize = 96;

    /// <summary>Windows'un verdiği uygulama kimliğinden ad ve simge bulur. Bulunamazsa null.</summary>
    public static Task<SourceApp?> FindAsync(string id) => ShellIcons.RunAsync(() => Find(id));

    private static SourceApp? Find(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        // Mağaza uygulamaları ve tarayıcılar Başlat menüsünde bu kimlikle kayıtlıdır.
        if (ShellIcons.ReadStartMenu(id, IconSize) is var (name, icon) && Create(name, icon) is { } app) return app;
        // Diğerleri kimlik olarak dosya adını bildirir ("Spotify.exe"); çalışan programın kendisinden okuruz.
        if (FindRunning(id) is not { } path || ShellIcons.ReadProgram(path, IconSize) is not { } exeIcon) return null;
        var title = FileVersionInfo.GetVersionInfo(path).FileDescription;
        return Create(string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(path) : title, exeIcon);
    }

    private static string? FindRunning(string id)
    {
        if (Path.IsPathFullyQualified(id) && File.Exists(id)) return id;
        var name = Path.GetFileName(id);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        string? path = null;
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    path ??= process.MainModule?.FileName;
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Yönetici olarak çalışan ya da o an kapanan program okunamaz; sıradakine bak.
                }
            }
        }

        return path;
    }

    internal static SourceApp? Create(string name, BitmapSource icon)
    {
        var plain = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        int width = plain.PixelWidth, height = plain.PixelHeight;
        var pixels = new byte[width * height * 4];
        plain.CopyPixels(pixels, width * 4, 0);
        if (IconMath.ContentSquare(pixels, width, height) is not { } area) return null;

        // Kırpılan kopya bağımsız olsun ki büyük aslı bellekte kalmasın.
        var trimmed = new WriteableBitmap(new CroppedBitmap(icon, new Int32Rect(area.X, area.Y, area.Width, area.Height)));
        trimmed.Freeze();
        var tint = Palette.Accent(trimmed);
        var spread = Math.Max(tint.R, Math.Max(tint.G, tint.B)) - Math.Min(tint.R, Math.Min(tint.G, tint.B));
        return new(name, trimmed, IconMath.IsFullSquare(pixels, width, area), spread >= 110 ? tint : null);
    }
}
