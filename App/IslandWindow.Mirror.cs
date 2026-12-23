using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Telefonun ekranını adanın altında açma: kurulum, kabloyla ya da QR kodla bağlanma ve küçük kumanda.</summary>
public partial class IslandWindow
{
    private const int BackKey = 4, HomeKey = 3, RecentKey = 187;
    private const double MirrorGap = 10, MirrorBottom = 14;

    private static readonly TimeSpan SearchPause = TimeSpan.FromSeconds(1.2), SearchLimit = TimeSpan.FromMinutes(10);

    private readonly PhoneMirror _mirror = new();
    private CancellationTokenSource? _connecting;
    private (int Width, int Height) _phoneScreen;
    private string _phoneName = "";
    private PhoneApp? _separateApp;

    private void PrepareMirror() => _mirror.Closed += error => Dispatcher.BeginInvoke(() => OnMirrorClosed(error));

    private void OnMirrorClick(object sender, RoutedEventArgs e) => Open(_mirror.IsRunning ? View.Mirror : View.Connect);

    private void PrepareConnect()
    {
        ConnectError.Visibility = Visibility.Collapsed;
        ShowConnect();
        if (PhoneMirror.IsInstalled) SearchPhone();
    }

    private void ShowConnect()
    {
        var installed = PhoneMirror.IsInstalled;
        InstallPanel.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
        ConnectSteps.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.Visibility = Visibility.Visible;
        InstallBar.Visibility = Visibility.Collapsed;
    }

    private void ShowConnectError(string text)
    {
        ConnectError.Text = text;
        ConnectError.Visibility = Visibility.Visible;
        if (_view != View.Connect) return;
        Resize();
        Shake();
    }

    private async void OnInstallClick(object sender, RoutedEventArgs e)
    {
        StopConnecting();
        var stop = (_connecting = new()).Token;
        ConnectError.Visibility = InstallButton.Visibility = Visibility.Collapsed;
        InstallBar.Value = 0;
        InstallBar.Visibility = Visibility.Visible;
        Resize();
        try
        {
            await PhoneMirror.InstallAsync(new Progress<double>(done => InstallBar.Value = done), stop);
            if (stop.IsCancellationRequested) return;
            ShowConnect();
            SearchPhone();
            Resize();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Vazgeçildi; panel yeniden açılınca baştan sorulur.
        }
        catch (Exception problem) when (problem is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or OperationCanceledException)
        {
            Settings.LogProblem("scrcpy", problem.ToString());
            ShowConnect();
            ShowConnectError(T("İndirilemedi, yeniden dene. ", "The download failed, try again. ") + (problem is InvalidDataException ? problem.Message : ""));
        }
    }

    // ---- Bağlanma ----

    /// <summary>Panel açık olduğu sürece saniyede bir telefona bakar; panel kapanınca bakmayı da bırakır.</summary>
    private async void SearchPhone()
    {
        StopConnecting();
        var stop = (_connecting = new()).Token;
        // Kodun adı ve şifresi her açılışta yenidir; ekranda bir anlığına görünmesi sonradan işe yaramaz.
        var name = "ada-" + RandomNumberGenerator.GetHexString(8, lowercase: true);
        var password = RandomNumberGenerator.GetHexString(12, lowercase: true);
        ConnectCode.Source = DrawCode(Adb.PairingCode(name, password));
        ConnectStatus.Text = T("Telefon bekleniyor…", "Waiting for the phone…");
        var tried = new Dictionary<string, DateTime>();
        var started = DateTime.UtcNow;
        try
        {
            await _mirror.StartServerAsync(stop);
            while (DateTime.UtcNow - started < SearchLimit)
            {
                var device = Adb.Choose(Adb.ReadDevices(await PhoneMirror.RunAsync(stop, "devices")));
                if (device is { State: AdbState.Ready })
                {
                    ConnectStatus.Text = T("Telefon bulundu, ekranı açılıyor…", "Phone found, opening its screen…");
                    await OpenMirrorAsync(device.Serial, stop);
                    return;
                }

                if (device is not null) ConnectStatus.Text = T("Telefonundaki izin sorusuna \"İzin ver\" de.", "Tap \"Allow\" on your phone.");
                else await ConnectWirelessAsync(name, password, tried, stop);
                await Task.Delay(SearchPause, stop);
            }

            Collapse(returnFocus: false);
        }
        catch (OperationCanceledException)
        {
            // Panel kapandı.
        }
        catch (Exception problem) when (problem is Win32Exception or InvalidOperationException or IOException)
        {
            if (stop.IsCancellationRequested) return;
            Settings.LogProblem("adb", problem.ToString());
            ShowConnectError(T("Telefon programı çalışmadı. Virüs koruması engellemiş olabilir.", "The phone tool did not start. Your antivirus may be blocking it."));
        }
    }

    private async Task ConnectWirelessAsync(string name, string password, Dictionary<string, DateTime> tried, CancellationToken stop)
    {
        var services = Adb.ReadServices(await PhoneMirror.RunAsync(stop, "mdns", "services"));
        foreach (var (found, isPairing, address) in services)
        {
            // Yalnızca bizim kodumuzu okutan telefonla eşleşilir; ağdaki başka telefonlara dokunulmaz.
            if (isPairing && found != name) continue;
            if (tried.TryGetValue(address, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(6)) continue;
            tried[address] = DateTime.UtcNow;
            if (isPairing)
            {
                ConnectStatus.Text = T("Kod okundu, eşleşiyor…", "Code scanned, pairing…");
                await PhoneMirror.RunAsync(stop, "pair", address, password);
            }
            else await PhoneMirror.RunAsync(stop, "connect", address); // Daha önce eşleşmemiş telefon bunu kendisi geri çevirir.
        }
    }

    private void StopConnecting()
    {
        _connecting?.Cancel();
        _connecting = null;
        ConnectCode.Source = null;
    }

    /// <summary>Bağlanma paneli kapandı: ekran açılmadıysa arkadaki adb de kapanır.</summary>
    private void LeaveConnect()
    {
        StopConnecting();
        if (!_mirror.IsRunning) _mirror.Stop();
    }

    // ---- Telefon ekranı ----

    private async Task OpenMirrorAsync(string serial, CancellationToken stop)
    {
        var size = Adb.ReadScreenSize(await PhoneMirror.RunAsync(stop, "-s", serial, "shell", "wm", "size"));
        var model = (await PhoneMirror.RunAsync(stop, "-s", serial, "shell", "getprop", "ro.product.model")).Trim();
        stop.ThrowIfCancellationRequested();
        _phoneScreen = size ?? (1080, 2400);
        _phoneName = model.Length is > 0 and < 40 ? model : T("Telefon", "Phone");
        ShowPhone(serial, null);
        Open(View.Mirror, takeFocus: false);
    }

    /// <summary>Telefon penceresini açar; açıksa seçilen biçimde yeniden açar. scrcpy bunları çalışırken değiştiremiyor.</summary>
    private void ShowPhone(string serial, PhoneApp? app)
    {
        _separateApp = app;
        _mirror.Open(serial, MirrorPlace(null), new(app, _settings.PhoneScreenOff, _settings.PhoneKeyboard));
        ShowMirrorBar();
    }

    private void ShowMirrorBar()
    {
        MirrorName.Text = _separateApp?.Name ?? _phoneName;
        // Ayrı ekranda tek uygulama durur: ana ekranı ve son uygulamaları yoktur, telefonun kendi ekranı da elde kullanılır.
        MirrorHome.Visibility = MirrorRecent.Visibility = MirrorScreen.Visibility = _separateApp is null ? Visibility.Visible : Visibility.Collapsed;
        static string Colour(bool on) => on ? "Shelf" : "Ink";
        MirrorScreenIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Colour(_settings.PhoneScreenOff));
        MirrorAppsIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Colour(_separateApp is not null));
        MirrorKeyboardIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, Colour(_settings.PhoneKeyboard));
    }

    /// <summary>Telefon penceresinin yeri: adanın hemen altı, adayla aynı hizada.</summary>
    /// <param name="current">Pencerenin şimdiki boyu; telefon yan çevrilmişse eni ve boyu değişmiştir.</param>
    private Native.Rect MirrorPlace(Native.Rect? current)
    {
        var (monitor, work) = Native.PrimaryAreas();
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var top = monitor.Top + (int)((FloatingTop + MirrorHeight + MirrorGap) * dpi);
        var (width, height) = current is { } now ? (now.Right - now.Left, now.Bottom - now.Top)
            : Adb.Fit(_phoneScreen, work.Right - work.Left, work.Bottom - top - (int)(MirrorBottom * dpi));
        var left = (monitor.Left + monitor.Right - width) / 2 + _settings.OffsetX;
        return new() { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }

    /// <summary>Ada sürüklenince telefon da yanında gelir.</summary>
    private void MoveMirror()
    {
        var window = _mirror.Window;
        if (window == 0 || !Native.GetWindowRect(window, out var now)) return;
        var place = MirrorPlace(now);
        Native.MoveTopmost(window, place.Left, place.Top);
    }

    private void OnMirrorClosed(string? error)
    {
        if (error is not null && _separateApp is { } app && _mirror.Serial is { } serial)
        {
            // Telefon ayrı ekranı açamadı; bağlantı sağlam olduğundan kendi ekranına dönülür.
            Settings.LogProblem("scrcpy", error);
            _settings.PhoneApps.Remove(app.Package); // Açılmayan uygulama listenin başında durmasın.
            _settings.Save();
            ShowPhone(serial, null);
            _ = SayOnBarAsync(T($"{app.Name} ayrı ekranda açılmadı", $"{app.Name} did not open separately"));
            return;
        }

        _mirror.Stop();
        if (error is not null) Settings.LogProblem("scrcpy", error);
        if (_view == View.Mirror) Collapse(returnFocus: false);
        ShowPeek(new("phone", "IconPhone", error is null ? "Ink" : "Error", T("Telefon bağlantısı kapandı", "Phone disconnected"), 2.6));
    }

    private void OnMirrorBackClick(object sender, RoutedEventArgs e) => _mirror.Press(BackKey);
    private void OnMirrorHomeClick(object sender, RoutedEventArgs e) => _mirror.Press(HomeKey);
    private void OnMirrorRecentClick(object sender, RoutedEventArgs e) => _mirror.Press(RecentKey);

    private void OnMirrorScreenClick(object sender, RoutedEventArgs e)
    {
        if (_mirror.Serial is not { } serial) return;
        _settings.PhoneScreenOff = !_settings.PhoneScreenOff;
        _settings.Save();
        ShowPhone(serial, null);
        _ = SayOnBarAsync(_settings.PhoneScreenOff ? T("Telefonun ekranı kapanıyor", "Phone screen turning off") : T("Telefonun ekranı açılıyor", "Phone screen turning on"));
    }

    private async void OnMirrorKeyboardClick(object sender, RoutedEventArgs e)
    {
        if (_mirror.Serial is not { } serial) return;
        _settings.PhoneKeyboard = !_settings.PhoneKeyboard;
        _settings.Save();
        ShowPhone(serial, _separateApp);
        if (!_settings.PhoneKeyboard)
        {
            _ = SayOnBarAsync(T("Klavye ayrıldı", "Keyboard disconnected"));
            return;
        }

        _ = SayOnBarAsync(T("Telefonda Türkçe Q'yu seç", "Pick your layout on the phone"));
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2)); // Telefon klavyeyi önce görmeli, yoksa ayar sayfası boş açılır.
            if (_mirror.Serial == serial)
                await PhoneMirror.RunAsync(CancellationToken.None, "-s", serial, "shell", "am", "start", "-a", "android.settings.HARD_KEYBOARD_SETTINGS");
        }
        catch (Exception problem) when (problem is Win32Exception or InvalidOperationException)
        {
            Settings.LogProblem("adb", problem.ToString());
        }
    }

    private int _barMessage;

    /// <summary>Çubuktaki adın yerinde kısa bir bilgi gösterir. Yer dar olduğundan o sırada düğmeler gizlenir.</summary>
    private async Task SayOnBarAsync(string text)
    {
        var mine = ++_barMessage;
        MirrorName.Text = text;
        MirrorButtons.Visibility = Visibility.Collapsed;
        await Task.Delay(TimeSpan.FromSeconds(2.4));
        if (mine != _barMessage) return;
        MirrorButtons.Visibility = Visibility.Visible;
        ShowMirrorBar();
    }

    private void OnMirrorNoteClick(object sender, RoutedEventArgs e) => Open(DefaultView);

    private void OnMirrorCloseClick(object sender, RoutedEventArgs e)
    {
        _mirror.Stop();
        Collapse(returnFocus: false);
    }

    private void OnConnectCancelClick(object sender, RoutedEventArgs e) => Collapse(returnFocus: true);
}
