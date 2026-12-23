using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MyDyIsland.Core;

namespace MyDyIsland;

internal sealed record Hotkey(string Label, uint Modifiers, uint Key)
{
    private const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

    public static Hotkey[] Presets =>
    [
        new("Ctrl + Alt + D", Ctrl | Alt, 'D'),
        new(T("Ctrl + Shift + Boşluk", "Ctrl + Shift + Space"), Ctrl | Shift, 0x20),
        new("Win + Alt + N", Win | Alt, 'N'),
        new("Ctrl + Alt + F9", Ctrl | Alt, 0x78),
    ];

    public static readonly Hotkey Microphone = new("Ctrl + Alt + F6", Ctrl | Alt, 0x75);
    public static readonly Hotkey Shot = new("Ctrl + Alt + F7", Ctrl | Alt, 0x76);
    public static readonly Hotkey Record = new("Ctrl + Alt + F8", Ctrl | Alt, 0x77);
}

internal static partial class Native
{
    public const int WmDisplayChange = 0x007E, WmSettingChange = 0x001A, WmDpiChanged = 0x02E0, WmMouseActivate = 0x0021, WmHotkey = 0x0312,
        WmTimeChange = 0x001E, WmPowerBroadcast = 0x0218, WmAppBar = 0x8000 + 1, WmClipboardUpdate = 0x031D, WmSessionChange = 0x02B1;
    public const int MaNoActivate = 3, AbnFullScreenApp = 2, PowerStatusChange = 10, PowerSuspend = 4, PowerResume = 18, SessionLock = 7, SessionUnlock = 8;
    private const int GwlExStyle = -20, WsExToolWindow = 0x80;
    private const uint ModNoRepeat = 0x4000, SwpNoSize = 1, SwpNoActivate = 0x10;
    private const nint HwndTopmost = -1;

    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData { public int Size; public nint Window; public int Callback; public uint Edge; public Rect Rect; public nint Param; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus { public byte Line, Flags, Percent, Saver; public int Life, FullLife; }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AddClipboardFormatListener(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveClipboardFormatListener(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point point);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SystemParametersInfo(uint action, uint size, char* value, uint flags);

    [LibraryImport("user32.dll")]
    private static partial uint GetSysColor(int index);

    /// <summary>Duvar kâğıdı dosyası; düz renk kullanılıyorsa boş metin.</summary>
    public static unsafe string WallpaperPath()
    {
        const uint getDesktopWallpaper = 0x73;
        var path = stackalloc char[1024];
        path[0] = '\0';
        return SystemParametersInfo(getDesktopWallpaper, 1024, path, 0) ? new string(path) : "";
    }

    /// <summary>Masaüstünün düz rengi, 0xBBGGRR.</summary>
    public static uint DesktopColor() => GetSysColor(1);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static unsafe partial int GetWindowText(nint window, char* text, int size);

    [LibraryImport("kernel32.dll")]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(nint process, uint flags, char* path, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    /// <summary>Pencerenin sahibi programın yolu. Yönetici olarak çalışan ve hile korumalı oyunlarda da sorulabilen en dar izinle okur.</summary>
    public static unsafe string? ProgramOf(nint window)
    {
        const uint queryLimitedInformation = 0x1000;
        GetWindowThreadProcessId(window, out var id);
        var process = OpenProcess(queryLimitedInformation, false, id);
        if (process == 0) return null;
        var path = stackalloc char[1024];
        var size = 1024u;
        var found = QueryFullProcessImageName(process, 0, path, ref size);
        CloseHandle(process);
        return found ? new string(path, 0, (int)size) : null;
    }

    public static unsafe string TitleOf(nint window)
    {
        var text = stackalloc char[256];
        return new string(text, 0, GetWindowText(window, text, 256));
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(Point point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);

    [LibraryImport("shell32.dll")]
    private static partial nuint SHAppBarMessage(uint message, ref AppBarData data);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessWorkingSetSize(nint process, nint min, nint max);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint dc, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint dc, nint item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint target, int x, int y, int w, int h, nint source, int sx, int sy, uint operation);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint item);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmFlush();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowDisplayAffinity(nint window, uint affinity);

    public static (nint Handle, Rect Bounds) MonitorAtCursor()
    {
        GetCursorPos(out var cursor);
        var handle = MonitorFromPoint(cursor, 1);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(handle, ref info);
        return (handle, info.Monitor);
    }

    public static BitmapSource CaptureScreen(Rect area)
    {
        const uint copyWithLayered = 0x00CC0020 | 0x40000000;
        int width = area.Right - area.Left, height = area.Bottom - area.Top;
        var screen = GetDC(0);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var before = SelectObject(memory, bitmap);
        try
        {
            if (!BitBlt(memory, 0, 0, width, height, screen, area.Left, area.Top, copyWithLayered))
                throw new ExternalException("Ekran kopyalanamadı.");
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            // GDI saydamlık kanalını boş bırakır; opak biçime çevirmezsek PNG görünmez çıkar.
            var opaque = new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
            opaque.Freeze();
            return opaque;
        }
        finally
        {
            SelectObject(memory, before);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }

    /// <summary>Gizlenen pencerenin ekrandan gerçekten silinmesini bekler.</summary>
    public static void WaitForScreen()
    {
        DwmFlush();
        DwmFlush();
    }

    /// <summary>Pencereyi kayıtlarda görünmez yapar (Windows 10 2004 ve sonrası; eskisinde etkisizdir).</summary>
    /// <returns>Windows bunu desteklemiyorsa false.</returns>
    public static bool ExcludeFromCapture(nint window, bool exclude) => SetWindowDisplayAffinity(window, exclude ? 0x11u : 0);

    public static void Cover(nint window, Rect area) =>
        SetWindowPos(window, HwndTopmost, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, SwpNoActivate);

    public static PowerState ReadPower()
    {
        if (!GetSystemPowerStatus(out var s)) return default;
        const byte noBattery = 128, unknown = 255;
        var hasBattery = s.Flags != unknown && (s.Flags & noBattery) == 0 && s.Percent != unknown && s.Line != unknown;
        return new(hasBattery, s.Line == 1, s.Percent);
    }

    public static Rect PrimaryMonitor()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromPoint(default, 1), ref info);
        return info.Monitor;
    }

    /// <summary>Ana ekranın bütünü ve görev çubuğu dışında kalan kısmı.</summary>
    public static (Rect Monitor, Rect Work) PrimaryAreas()
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        GetMonitorInfo(MonitorFromPoint(default, 1), ref info);
        return (info.Monitor, info.Work);
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindow(string? className, string title);

    public static nint FindWindowByTitle(string title) => FindWindow(null, title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint window, out Rect rect);

    public static void MoveTopmost(nint window, int x, int y) =>
        SetWindowPos(window, HwndTopmost, x, y, 0, 0, SwpNoSize | SwpNoActivate);

    /// <summary>Adayı Alt+Tab listesinden çıkarır.</summary>
    public static void HideFromAltTab(nint window) =>
        SetWindowLongPtr(window, GwlExStyle, GetWindowLongPtr(window, GwlExStyle) | WsExToolWindow);

    public const int OpenHotkey = 1, ShotHotkey = 2, RecordHotkey = 3, MicrophoneHotkey = 4;

    public static bool SetHotkey(nint window, int id, Hotkey hotkey)
    {
        UnregisterHotKey(window, id);
        return RegisterHotKey(window, id, hotkey.Modifiers | ModNoRepeat, hotkey.Key);
    }

    /// <summary>Tam ekran oyun/video açılıp kapandığında Windows'un haber vermesini ister. Ekranda yer ayırmaz.</summary>
    public static void WatchFullScreen(nint window, bool enable)
    {
        var data = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = window, Callback = WmAppBar };
        SHAppBarMessage(enable ? 0u : 1u, ref data);
    }

    public static void ReleaseUnusedMemory()
    {
        GC.Collect();
        SetProcessWorkingSetSize(-1, -1, -1);
    }

    // ---- Öndeki uygulama ----

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    public delegate void ForegroundChanged(nint hook, uint kind, nint window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, ForegroundChanged callback, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(nint hook);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSRegisterSessionNotification(nint window, uint flags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSUnRegisterSessionNotification(nint window);

    /// <summary>Öne başka pencere geçince haber verir (kendi pencerelerimiz hariç). callback saklanmalıdır, yoksa çöp toplayıcı siler.</summary>
    public static nint WatchForeground(ForegroundChanged callback)
    {
        const uint foreground = 3, skipOwnProcess = 2;
        return SetWinEventHook(foreground, foreground, 0, callback, 0, 0, skipOwnProcess);
    }

    public static void StopWatchingForeground(nint hook) => UnhookWinEvent(hook);

    /// <summary>Bilgisayar kilitlenince ve açılınca WmSessionChange gelsin.</summary>
    public static void WatchLock(nint window, bool on)
    {
        if (on) WTSRegisterSessionNotification(window, 0);
        else WTSUnRegisterSessionNotification(window);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size, Time;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    /// <summary>Klavye ve fareye en son dokunulduğundan beri geçen süre.</summary>
    public static TimeSpan IdleTime()
    {
        var last = new LastInput { Size = 8 };
        return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid folder, uint flags, nint token, out nint path);

    /// <summary>İndirilenler klasörü; kullanıcı başka diske taşımış olabilir.</summary>
    public static string? DownloadsFolder()
    {
        var failed = SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var path) != 0;
        var text = failed ? null : Marshal.PtrToStringUni(path);
        Marshal.FreeCoTaskMem(path);
        return text;
    }

    // ---- Alt programlar ----

    private const int JobExtendedLimits = 9;
    private const uint JobKillOnClose = 0x2000;
    private static nint _job;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong ReadCount, WriteCount, OtherCount, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW")]
    private static partial nint CreateJobObject(nint security, nint name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int kind, ref JobLimits limits, int size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);

    /// <summary>Ada nasıl kapanırsa kapansın (çökse bile) Windows bu programı da kapatır.</summary>
    public static void CloseWithUs(nint process)
    {
        if (_job == 0)
        {
            _job = CreateJobObject(0, 0); // Bilerek bırakılmaz: bizimle birlikte kapanması işin kendisi.
            var limits = new JobLimits { Flags = JobKillOnClose };
            SetInformationJobObject(_job, JobExtendedLimits, ref limits, Marshal.SizeOf<JobLimits>());
        }

        AssignProcessToJobObject(_job, process);
    }
}
