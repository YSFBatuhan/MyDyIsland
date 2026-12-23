namespace MyDyIsland.Core;

/// <summary>Dosya rafı. Dosyayı kopyalamaz ya da taşımaz, yalnızca yerini hatırlar.</summary>
public static class Shelf
{
    public const int Capacity = 8;

    /// <returns>Eklenen ve yer kalmadığı için eklenemeyen dosya sayısı. Zaten rafta olanlar ikisine de girmez.</returns>
    public static (int Added, int Refused) Add(List<string> shelf, IEnumerable<string> paths)
    {
        int added = 0, refused = 0;
        foreach (var path in paths)
        {
            if (shelf.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            if (shelf.Count >= Capacity) refused++;
            else
            {
                shelf.Add(path);
                added++;
            }
        }

        return (added, refused);
    }
}

/// <summary>Son kopyalanan metinler. Yalnızca bellekte durur, diske hiç yazılmaz.</summary>
public sealed class ClipHistory
{
    public const int Capacity = 5;
    private const int LongestText = 50_000;
    private readonly List<string> _items = [];

    public IReadOnlyList<string> Items => _items;

    public void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > LongestText) return;
        _items.Remove(text);
        _items.Insert(0, text);
        if (_items.Count > Capacity) _items.RemoveAt(Capacity);
    }

    public void Clear() => _items.Clear();
}
