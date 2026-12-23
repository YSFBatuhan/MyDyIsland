using System.Globalization;
using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

public enum AdbState { Ready, WaitingForConsent, NotReady }

public sealed record AdbDevice(string Serial, AdbState State)
{
    /// <summary>Kablosuz bağlantının kimliği "192.168.1.5:41235" ya da "adb-R58N..._adb-tls-connect._tcp" gibidir.</summary>
    public bool IsWireless => Serial.Contains(':') || Serial.Contains("._tcp");
}

/// <summary>Telefondaki bir uygulama.</summary>
public sealed record PhoneApp(string Name, string Package);

/// <summary>Android'in "adb" programının çıktılarını okur.</summary>
public static partial class Adb
{
    [GeneratedRegex(@"(?<w>\d{2,5})x(?<h>\d{2,5})")]
    private static partial Regex Size();

    // " - Ad      paket" ya da sistem uygulamalarında " * Ad      paket". Uzun adlarda paket bir alt satıra kayar.
    [GeneratedRegex(@"^ [-*] (?<name>\S.*?)\s+(?<package>[A-Za-z]\w*(?:\.\w+)+)\s*$", RegexOptions.Multiline)]
    private static partial Regex App();

    [GeneratedRegex(@"New display: .*\(id=(?<id>\d+)\)")]
    private static partial Regex NewDisplay();

    /// <summary>"adb devices": her satır kimlik, sekme ve durumdur.</summary>
    public static IReadOnlyList<AdbDevice> ReadDevices(string output) =>
        [.. from line in output.Split('\n')
            let parts = line.Trim().Split('\t')
            where parts.Length >= 2 && !line.StartsWith('*')
            select new AdbDevice(parts[0], parts[1].Trim() switch
            {
                "device" => AdbState.Ready,
                "unauthorized" or "authorizing" => AdbState.WaitingForConsent,
                _ => AdbState.NotReady,
            })];

    /// <summary>Kullanılacak telefon: bağlı olan, varsa kabloyla bağlı olan. Yoksa izin bekleyen.</summary>
    public static AdbDevice? Choose(IReadOnlyList<AdbDevice> devices) =>
        devices.OrderBy(d => d.State).ThenBy(d => d.IsWireless).FirstOrDefault();

    /// <summary>"adb mdns services": ağdaki telefonların ad, tür ve adresleri.</summary>
    public static IReadOnlyList<(string Name, bool IsPairing, string Address)> ReadServices(string output) =>
        [.. from line in output.Split('\n')
            let parts = line.Trim().Split('\t', StringSplitOptions.TrimEntries)
            where parts.Length >= 3 && parts[1].StartsWith("_adb-tls-")
            select (parts[0], parts[1].StartsWith("_adb-tls-pairing"), parts[2])];

    /// <summary>Telefonun "QR kod ile cihaz eşleştir" ekranının okuduğu biçim.</summary>
    public static string PairingCode(string name, string password) => $"WIFI:T:ADB;S:{name};P:{password};;";

    /// <summary>"wm size": sonradan ayarlanmış çözünürlük varsa ("Override size") o geçerlidir.</summary>
    public static (int Width, int Height)? ReadScreenSize(string output)
    {
        var match = Size().Matches(output).LastOrDefault();
        return match is null ? null
            : (int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>"scrcpy --list-apps": telefonun açılabilen uygulamaları, ada göre sıralı.</summary>
    public static IReadOnlyList<PhoneApp> ReadApps(string output) =>
        [.. App().Matches(output).Select(m => new PhoneApp(m.Groups["name"].Value, m.Groups["package"].Value))
            .DistinctBy(a => a.Package).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>scrcpy ayrı ekran açınca numarasını yazar; tuşlar o ekrana bu numarayla gönderilir.</summary>
    public static int? ReadNewDisplay(string line) =>
        NewDisplay().Match(line) is { Success: true } match ? int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>Telefon penceresini oranını bozmadan boş yere sığdırır; telefonun kendi çözünürlüğünden büyütmez.</summary>
    public static (int Width, int Height) Fit((int Width, int Height) phone, int freeWidth, int freeHeight)
    {
        var scale = Math.Min(1, Math.Min((double)freeWidth / phone.Width, (double)freeHeight / phone.Height));
        return ((int)(phone.Width * scale), (int)(phone.Height * scale));
    }
}
