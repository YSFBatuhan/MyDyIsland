using System.Text.Json;

namespace MyDyIsland.Core;

public static class ObsidianVaults
{
    /// <summary>Obsidian'ın kendi kasa listesini okur; en son açılan kasa başta gelir.</summary>
    public static IReadOnlyList<string> Find(string obsidianJsonPath)
    {
        try
        {
            if (!File.Exists(obsidianJsonPath)) return [];
            using var json = JsonDocument.Parse(File.ReadAllText(obsidianJsonPath));
            if (!json.RootElement.TryGetProperty("vaults", out var vaults)) return [];
            return vaults.EnumerateObject()
                .Select(v => (
                    Path: v.Value.TryGetProperty("path", out var p) ? p.GetString() : null,
                    Opened: v.Value.TryGetProperty("ts", out var ts) && ts.TryGetInt64(out var t) ? t : 0))
                .Where(v => v.Path is not null && Directory.Exists(v.Path))
                .OrderByDescending(v => v.Opened)
                .Select(v => v.Path!)
                .ToList();
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
