namespace MyDyIsland.Core;

/// <summary>Tarayıcıların indirme alışkanlıkları: dosya geçici bir adla iner, bitince asıl adını alır.</summary>
public static class Downloads
{
    private static readonly string[] Unfinished = [".crdownload", ".part", ".partial", ".opdownload", ".download", ".tmp"];

    public static bool IsUnfinished(string name) => Unfinished.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Ad değişikliği indirmenin bittiğini mi gösteriyor? Kullanıcının kendi yaptığı ad değişiklikleri sayılmaz.</summary>
    public static bool IsFinished(string? oldName, string? newName) =>
        oldName is not null && newName is not null && IsUnfinished(oldName) && !IsUnfinished(newName);

    /// <summary>"820 KB", "12,4 MB", "1,3 GB".</summary>
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.#", Culture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.#", Culture) + " MB",
        _ => Math.Max(1, bytes >> 10).ToString(Culture) + " KB",
    };
}
