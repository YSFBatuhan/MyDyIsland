using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MyDyIsland;

/// <summary>Uygulama ve dosya simgelerini Windows kabuğundan okur.</summary>
internal static class ShellIcons
{
    public const string AppsFolder = @"shell:AppsFolder\";
    private const int SmallestIcon = 16;

    /// <summary>
    /// Windows kabuğu STA iş parçacığı ister; arayüzü bekletmemek için kısa ömürlü bir tane açılır.
    /// Simge ve listeler yardımcı bilgidir: okunamazsa sonuç boş gelir, hata yukarı taşınmaz.
    /// </summary>
    public static Task<T?> RunAsync<T>(Func<T?> read)
    {
        var result = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(read());
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
                result.SetResult(default);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    /// <summary>Programın kendi dosyasındaki simge.</summary>
    public static BitmapSource? ReadProgram(string path, int size)
    {
        if (PrivateExtractIcons(path, 0, size, size, out var icon, out _, 1, 0) != 1 || icon == 0) return null;
        return TakeIcon(icon);
    }

    private static BitmapSource TakeIcon(nint icon)
    {
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            DestroyIcon(icon);
        }
    }

    /// <summary>Başlat menüsündeki uygulamanın adı ve simgesi.</summary>
    public static (string Name, BitmapSource Icon)? ReadStartMenu(string id, int size) => ReadItem(AppsFolder + id, size, iconOnly: true);

    /// <summary>Dosyanın küçük resmi, yoksa simgesi.</summary>
    public static BitmapSource? ReadFile(string path, int size)
    {
        if (ReadItem(path, size, iconOnly: false) is var (_, image)) return image;
        const uint wantIcon = 0x100;
        return SHGetFileInfo(path, 0, out var info, Marshal.SizeOf<FileInfo>(), wantIcon) != 0 && info.Icon != 0 ? TakeIcon(info.Icon) : null;
    }

    /// <summary>Başlat menüsündeki bütün uygulamalar: ad ve kimlik.</summary>
    public static List<(string Name, string Id)> ListStartMenu()
    {
        var apps = new List<(string, string)>();
        if (SHCreateItemFromParsingName(AppsFolder.TrimEnd('\\'), 0, typeof(IShellItem).GUID, out var folder) < 0) return apps;
        var enumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
        if (folder.BindToHandler(0, enumItems, typeof(IEnumShellItems).GUID, out var pointer) < 0 || pointer == 0) return apps;
        var list = (IEnumShellItems)Marshal.GetObjectForIUnknown(pointer);
        Marshal.Release(pointer);
        const uint nameKind = 0, idKind = 0x80018001;
        while (list.Next(1, out var item, out var count) == 0 && count == 1)
        {
            if (item.GetDisplayName(nameKind, out var name) >= 0 && item.GetDisplayName(idKind, out var id) >= 0) apps.Add((name, id));
            Marshal.ReleaseComObject(item);
        }

        return apps;
    }

    private static (string Name, BitmapSource Icon)? ReadItem(string path, int size, bool iconOnly)
    {
        if (SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item) < 0) return null;
        try
        {
            if (((IShellItemImageFactory)item).GetImage(new() { Width = size, Height = size }, iconOnly ? 4 : 0, out var bitmap) < 0) return null;
            try
            {
                var image = ReadBitmap(bitmap);
                if (Math.Max(image.PixelWidth, image.PixelHeight) < SmallestIcon) return null;
                return (item.GetDisplayName(0, out var name) < 0 ? "" : name, image);
            }
            finally
            {
                DeleteObject(bitmap);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(item);
        }
    }

    /// <summary>WPF'in hazır dönüştürücüsü saydamlığı atar; pikselleri bu yüzden kendimiz okuruz.</summary>
    private static BitmapSource ReadBitmap(nint bitmap)
    {
        if (GetObject(bitmap, Marshal.SizeOf<BitmapHeader>(), out var size) == 0) throw new ExternalException("Simge okunamadı.");
        int width = size.Width, height = Math.Abs(size.Height);
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var pixels = new byte[width * height * 4];
        var screen = GetDC(0);
        var lines = GetDIBits(screen, bitmap, 0, (uint)height, pixels, ref info, 0);
        ReleaseDC(0, screen);
        if (lines == 0) throw new ExternalException("Simge okunamadı.");

        var hasAlpha = false;
        for (var i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        var image = BitmapSource.Create(width, height, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, width * 4);
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconExtent { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader { public int Type, Width, Height, Stride; public short Planes, BitsPixel; public nint Bits; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important, Palette;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid type, out nint result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint wanted, out IShellItem item, out uint count);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, out FileInfo info, int size, uint flags);

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(IconExtent size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid type, out IShellItem item);

    [DllImport("user32.dll", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string path, int index, int width, int height, out nint icon, out uint id, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(nint item, int size, out BitmapHeader header);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] pixels, ref BitmapInfo info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint item);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
}
