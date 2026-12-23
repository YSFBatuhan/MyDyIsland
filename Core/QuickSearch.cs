namespace MyDyIsland.Core;

public sealed record NoteHit(string Path, string Title, string Line);

public static class QuickSearch
{
    private const int LargestNote = 1_000_000, MostFiles = 5000;

    /// <summary>Ada göre arar: başı uyanlar önce, kelime başı uyanlar sonra, içinde geçenler en sonda.</summary>
    public static IReadOnlyList<T> Rank<T>(IEnumerable<T> items, Func<T, string> name, string query, int max)
    {
        var wanted = Folding.Fold(query.Trim());
        if (wanted.Length == 0) return [];
        return items.Select(item => (item, name: Folding.Fold(name(item))))
            .Select(x => (x.item, x.name, score: Score(x.name, wanted)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score).ThenBy(x => x.name.Length).ThenBy(x => x.name, StringComparer.Ordinal)
            .Take(max).Select(x => x.item).ToList();
    }

    private static int Score(string name, string wanted)
    {
        var at = name.IndexOf(wanted, StringComparison.Ordinal);
        if (at < 0) return 0;
        if (at == 0) return 3;
        for (; at > 0; at = name.IndexOf(wanted, at + 1, StringComparison.Ordinal))
            if (!char.IsLetterOrDigit(name[at - 1])) return 2;
        return 1;
    }

    /// <summary>Kasadaki notların adında ve satırlarında arar; en son değişen not önce gelir. Gizli klasörlere girmez.</summary>
    public static IReadOnlyList<NoteHit> FindNotes(string vault, string query, int max, CancellationToken cancel)
    {
        var wanted = Folding.Fold(query.Trim());
        if (wanted.Length < 2 || !Directory.Exists(vault)) return [];

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var files = new DirectoryInfo(vault).EnumerateFiles("*.md", options)
            .Where(f => !Path.GetRelativePath(vault, f.FullName).Split('/', '\\').Any(part => part.StartsWith('.')))
            .Take(MostFiles).OrderByDescending(f => f.LastWriteTimeUtc).ToList();

        var titles = new List<NoteHit>();
        var lines = new List<NoteHit>();
        foreach (var file in files)
        {
            cancel.ThrowIfCancellationRequested();
            var title = Path.GetFileNameWithoutExtension(file.Name);
            if (Folding.Fold(title).Contains(wanted, StringComparison.Ordinal)) titles.Add(new(file.FullName, title, ""));
            else if (lines.Count < max && file.Length <= LargestNote && FindLine(file.FullName, wanted) is { } line) lines.Add(new(file.FullName, title, line));
            if (titles.Count >= max) break;
        }

        return titles.Concat(lines).Take(max).ToList();
    }

    private static string? FindLine(string path, string wanted)
    {
        try
        {
            foreach (var line in File.ReadLines(path))
                if (Folding.Fold(line).Contains(wanted, StringComparison.Ordinal)) return line.Trim().TrimStart('-', '*', '#', '>', ' ');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Başka program tarafından kilitli not atlanır.
        }

        return null;
    }
}
