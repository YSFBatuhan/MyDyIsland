using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <param name="App">Ayrı ekranda açılacak uygulama; boşsa telefonun kendi ekranı yansır.</param>
/// <param name="ScreenOff">Yansıtırken telefonun kendi ekranı karanlık kalsın.</param>
/// <param name="FullKeyboard">Tuşlar yazı olarak değil, telefona takılı bir klavye gibi gönderilsin; ş, ğ ve ı ancak böyle yazılır.</param>
internal sealed record MirrorMode(PhoneApp? App, bool ScreenOff, bool FullKeyboard);

/// <summary>
/// Android telefonun ekranını açan scrcpy ve adb programlarını kurar, çalıştırır ve kapatır.
/// İkisi de yalnızca telefon bağlanırken ve ekranı açıkken çalışır; sonra ikisi de kapanır.
/// </summary>
internal sealed class PhoneMirror
{
    private const string Version = "5.2";
    private const string Address = $"https://github.com/Genymobile/scrcpy/releases/download/v{Version}/scrcpy-win64-v{Version}.zip";
#if DEMO
    /// <summary>Kurulumu internetsiz denemek için (yalnızca -p:Demo=true derlemesinde).</summary>
    private static string Source => Environment.GetEnvironmentVariable("ADA_SCRCPY") ?? Address;
#else
    private const string Source = Address;
#endif

    /// <summary>scrcpy'nin kendi belgelerinde yayımladığı imza (doc/windows.md). Uymayan dosya açılmaz.</summary>
    private const string Sha256 = "f5f70ed1f7fa09577f1b6d79743623bfd52f325c5e4d3c37eec6771d8234e0fa";
    /// <summary>Kendi kapısı olduğundan bilgisayardaki başka bir adb'ye (örneğin Android Studio'nunkine) karışmaz.</summary>
    private const string Port = "5038";
    public const string WindowTitle = "MyDyIsland Telefon";

    private static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyDyIsland", $"scrcpy-{Version}");

    private Process? _scrcpy;
    private string _lastError = "";
    private bool _serverRuns;
    private volatile int _display;

    /// <summary>Telefonun ekranı kapandığında gelir; beklenmedik kapanışta hata metni doludur.</summary>
    public event Action<string?>? Closed;

    public static bool IsInstalled => File.Exists(Path.Combine(Folder, "scrcpy.exe")) && File.Exists(Path.Combine(Folder, "adb.exe"));

    public bool IsRunning => _scrcpy is not null;
    public string? Serial { get; private set; }

    /// <summary>Telefon penceresi; henüz açılmadıysa sıfır.</summary>
    public nint Window => _scrcpy is null ? 0 : Native.FindWindowByTitle(WindowTitle);

    // ---- Kurulum ----

    public static async Task InstallAsync(IProgress<double> progress, CancellationToken stop)
    {
        var parent = Path.GetDirectoryName(Folder)!;
        Directory.CreateDirectory(parent);
        var archive = Path.Combine(parent, "indirilen.zip");
        var draft = Path.Combine(parent, "scrcpy-kuruluyor");
        try
        {
            using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            using (var answer = await client.GetAsync(Source, HttpCompletionOption.ResponseHeadersRead, stop))
            {
                answer.EnsureSuccessStatusCode();
                var total = answer.Content.Headers.ContentLength ?? 12_000_000;
                await using var from = await answer.Content.ReadAsStreamAsync(stop);
                await using var to = File.Create(archive);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await from.ReadAsync(buffer, stop)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, read), stop);
                    progress.Report((double)(done += read) / total);
                }
            }

            await Task.Run(() =>
            {
                using (var file = File.OpenRead(archive))
                    if (!Convert.ToHexString(SHA256.HashData(file)).Equals(Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(T("İndirilen dosyanın imzası tutmuyor.", "The downloaded file does not match its signature."));
                if (Directory.Exists(draft)) Directory.Delete(draft, true);
                ZipFile.ExtractToDirectory(archive, draft);
                if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
                // Zip'in içinde tek bir klasör var. Yarım kalan kurulum tamam sanılmasın diye en son taşınır.
                Directory.Move(Directory.GetDirectories(draft).Single(), Folder);
            }, stop);
        }
        finally
        {
            try
            {
                File.Delete(archive);
                if (Directory.Exists(draft)) Directory.Delete(draft, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Virüs tarayıcısı dosyayı tutuyor olabilir; bir sonraki kurulum üzerine yazar.
            }
        }
    }

    // ---- adb ----

    private static ProcessStartInfo Prepare(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Folder, program), arguments) { WorkingDirectory = Folder, UseShellExecute = false, CreateNoWindow = true };
        start.Environment["ANDROID_ADB_SERVER_PORT"] = Port;
        start.Environment["ADB"] = Path.Combine(Folder, "adb.exe");
        return start;
    }

    /// <summary>adb'nin arkada bekleyen parçasını başlatır. Çıktısı okunmaz: o parça açık kaldıkça okuma da bitmezdi.</summary>
    public async Task StartServerAsync(CancellationToken stop)
    {
        if (_serverRuns) return;
        _serverRuns = true;
        using var process = Process.Start(Prepare("adb.exe", ["start-server"]));
        if (process is not null) await process.WaitForExitAsync(stop);
    }

    public static Task<string> RunAsync(CancellationToken stop, params string[] arguments) =>
        RunAsync("adb.exe", TimeSpan.FromSeconds(12), stop, arguments);

    /// <summary>Telefondaki uygulamaların listesi. Adları telefondan tek tek okuduğu için birkaç saniye sürebilir.</summary>
    public static async Task<IReadOnlyList<PhoneApp>> ReadAppsAsync(string serial, CancellationToken stop) =>
        Adb.ReadApps(await RunAsync("scrcpy.exe", TimeSpan.FromSeconds(40), stop, $"--serial={serial}", "--list-apps"));

    private static async Task<string> RunAsync(string program, TimeSpan patience, CancellationToken stop, params string[] arguments)
    {
        var start = Prepare(program, arguments);
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardOutputEncoding = start.StandardErrorEncoding = System.Text.Encoding.UTF8;
        using var process = Process.Start(start)!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            return await output + await error;
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill();
            stop.ThrowIfCancellationRequested();
            return ""; // Yanıt vermeyen telefon; çağıran yeniden dener.
        }
    }

    /// <summary>Telefonun geri, ana ekran ve son uygulamalar tuşları.</summary>
    public async void Press(int key)
    {
        if (Serial is not { } serial) return;
        try
        {
            string[] screen = _display == 0 ? [] : ["-d", _display.ToString()];
            await RunAsync(CancellationToken.None, ["-s", serial, "shell", "input", .. screen, "keyevent", key.ToString()]);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine(e); // Telefon o anda çıkarıldıysa pencere zaten kapanacak.
        }
    }

    // ---- Ekran ----

    /// <param name="place">Pencerenin ekrandaki yeri, piksel.</param>
    public void Open(string serial, Native.Rect place, MirrorMode mode)
    {
        CloseWindow();
        _display = 0;
        List<string> options =
        [
            $"--serial={serial}", $"--window-title={WindowTitle}", "--window-borderless", "--always-on-top",
            $"--window-x={place.Left}", $"--window-y={place.Top}", $"--window-width={place.Right - place.Left}", $"--window-height={place.Bottom - place.Top}",
            "--max-size=1600", "--max-fps=60", // A serisi telefonlar daha yükseğinde ısınıp takılabiliyor.
        ];
        if (mode.App is not null) options.AddRange(["--new-display", $"--start-app={mode.App.Package}", "--display-ime-policy=local"]);
        else if (mode.ScreenOff) options.Add("--turn-screen-off");
        // Telefona dokunulmadığı için uyuyup görüntüyü kesmesin.
        if (mode.App is not null || mode.ScreenOff) options.Add("--keep-active");
        if (mode.FullKeyboard) options.Add("--keyboard=uhid");
        var start = Prepare("scrcpy.exe", options);
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _lastError = "";
        void Read(object sender, DataReceivedEventArgs e)
        {
            if (e.Data?.Contains("ERROR", StringComparison.Ordinal) == true) _lastError += e.Data + "\n";
            if (e.Data is not null && Adb.ReadNewDisplay(e.Data) is { } display) _display = display;
        }

        process.OutputDataReceived += Read;
        process.ErrorDataReceived += Read;
        process.Exited += (_, _) => OnExited(process);
        process.Start();
        Native.CloseWithUs(process.Handle); // Pencerenin kapatma düğmesi yok; ada çökerse ekranda kalmasın.
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        (_scrcpy, Serial) = (process, serial);
    }

    private void OnExited(Process process)
    {
        if (Interlocked.CompareExchange(ref _scrcpy, null, process) != process) return; // Biz kapattık.
        process.WaitForExit(); // Son hata satırları da okunsun.
        var failed = process.ExitCode != 0;
        process.Dispose();
        Closed?.Invoke(failed ? _lastError.Trim() : null);
    }

    /// <summary>Yalnızca telefon penceresini kapatır; bağlantı durur, başka biçimde yeniden açılabilir.</summary>
    private void CloseWindow()
    {
        if (Interlocked.Exchange(ref _scrcpy, null) is { } process)
        {
            try
            {
                process.Kill();
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Tam o anda kendiliğinden kapanmış.
            }

            process.Dispose();
        }
    }

    /// <summary>Telefon ekranını ve arkadaki adb'yi kapatır.</summary>
    public void Stop()
    {
        Serial = null;
        CloseWindow();
        if (!_serverRuns) return;
        _serverRuns = false;
        try
        {
            Process.Start(Prepare("adb.exe", ["kill-server"]))?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Dosya silinmişse çalışan bir sunucu da yoktur.
        }
    }
}
