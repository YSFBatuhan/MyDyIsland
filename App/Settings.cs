using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <param name="Address">Takvimin gizli adresi, Windows hesabına bağlı olarak şifrelenmiş hâlde.</param>
public sealed record CalendarSource(string Name, string Address);

public sealed class Settings
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "MyDyIsland";

    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyDyIsland", "settings.json");

    public string? NotesFolder { get; set; }
    public int Hotkey { get; set; }

    /// <summary>Ada ekranın üst kenarına bitişik mi dursun (çentik gibi), yoksa havada mı.</summary>
    public bool Attached { get; set; }
    /// <summary>Cam: duvar kâğıdının rengini alan yarı saydam gövde. Kapalıysa düz renk.</summary>
    public bool Glass { get; set; } = true;

    /// <summary>Beyaz tema.</summary>
    public bool Light { get; set; }

    /// <summary>Fare üstünde kısa süre bekleyince açılsın; kapalıysa tıklanınca açılır.</summary>
    public bool OpenOnHover { get; set; } = true;

    /// <summary>"tr", "en" ya da Windows'un dili için null.</summary>
    public string? Language { get; set; }
    public bool ShowMusic { get; set; } = true;
    public bool ShowInfo { get; set; } = true;
    public bool KeepClips { get; set; }
    public bool HideFromSharing { get; set; }
    public bool RecordSound { get; set; } = true;
    public bool RecordMicrophone { get; set; }
    public bool SortCaptures { get; set; } = true;

    /// <summary>Günün ilk kullanımında günün özetini bir kez göster.</summary>
    public bool ShowDay { get; set; } = true;
    /// <summary>Özetin en son gösterildiği gün.</summary>
    public DateTime? DaySeen { get; set; }
    /// <summary>İnen dosyaları haber ver.</summary>
    public bool ShowDownloads { get; set; } = true;
    /// <summary>Uygulamalarda geçen süreyi say.</summary>
    public bool CountUsage { get; set; } = true;

    /// <summary>Kendiliğinden bulunan klasör yerine kullanıcının seçtiği ("Oyun/GTA V" → "Oyun/GTA").</summary>
    public Dictionary<string, string> CaptureFolders { get; set; } = [];

    /// <summary>Telefon yansırken kendi ekranı karanlık kalsın.</summary>
    public bool PhoneScreenOff { get; set; }
    /// <summary>Klavye telefona gerçek bir klavye gibi bağlansın (Türkçe harfler için).</summary>
    public bool PhoneKeyboard { get; set; }
    /// <summary>Ayrı ekranda son açılan uygulamaların paket adları, en yenisi başta.</summary>
    public List<string> PhoneApps { get; set; } = [];
    public bool FocusIsQuiet { get; set; } = true;

    /// <summary>Takvimin gizli adresi; Windows hesabına bağlı olarak şifrelenmiş hâlde durur.</summary>
    public string? Calendar { get; set; }

    /// <summary>Bağlı takvimler. Calendar yalnızca eski sürümden kalan tek adresi okumak içindir.</summary>
    public List<CalendarSource> Calendars { get; set; } = [];
    public List<string> Shelf { get; set; } = [];
    public List<Reminder> Reminders { get; set; } = [];

    /// <summary>Adanın ekran ortasından yatay uzaklığı (piksel).</summary>
    public int OffsetX { get; set; }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.Settings) ?? new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Bozuk ayar dosyası programın açılmasını engellemesin.
        }

        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ayar kaydedilemese de ada bu oturumda çalışmaya devam eder.
        }
    }

    /// <summary>Son hatayı ayarların yanındaki hata.txt dosyasına yazar; sorun bildirirken işe yarar.</summary>
    public static void LogProblem(string feature, string details)
    {
        try
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(FilePath)!, "hata.txt"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {feature}\n{Environment.OSVersion}\n\n{details}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Kayıt tutulamaması asıl sorunu büyütmemeli.
        }
    }

    /// <summary>Windows açılışında başlama; Görev Yöneticisi'nin Başlangıç sekmesinde de görünür.</summary>
    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is not null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
            else key.DeleteValue(RunValue, throwOnMissingValue: false);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Settings))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, double>>))]
internal sealed partial class SettingsJson : JsonSerializerContext;
