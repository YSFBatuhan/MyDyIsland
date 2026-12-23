using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

public enum NoteKind { Note, Todo, Heading, Quote }

/// <summary>Günlük nottaki bir satır. LineIndex ve Raw, görevi işaretlerken doğru satırı bulmak için tutulur.</summary>
public sealed record NoteEntry(string Path, int LineIndex, string Raw, string Text, bool IsTask, bool IsDone);

/// <summary>Obsidian kasasındaki günlük nota yazar ve oradan okur. Kasa yoksa hata verir, kendisi kasa oluşturmaz.</summary>
public sealed partial class DailyNotes(string vault, CultureInfo culture)
{
    private const string DefaultFormat = "YYYY-MM-DD";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    [GeneratedRegex(@"^\s*[-*+] \[(?<mark>.)\] (?<text>.*)$")]
    private static partial Regex TaskLine();

    [GeneratedRegex(@"^\s*[-*+] (?<text>.+)$")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"\{\{\s*(?<name>date|time|title)\s*(:(?<format>[^}]*))?\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex TemplateField();

    private sealed record Config(string Folder, string Format, string Template);

    public string PathFor(DateTime now)
    {
        var config = ReadConfig();
        if (!MomentFormat.TryFormat(config.Format, now, culture, out var name) || !IsInsideVault(config.Folder, name))
            name = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return FullPath(config.Folder, name);
    }

    public string Append(NoteKind kind, string text, DateTime now)
    {
        if (!Directory.Exists(vault))
            throw new DirectoryNotFoundException(T("Not klasörü bulunamadı.", "The notes folder was not found."));

        var path = PathFor(now);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
            File.WriteAllText(path, NewNoteContent(path, now), Utf8);

        var existing = File.ReadAllText(path);
        var newline = existing.Contains("\r\n") ? "\r\n" : "\n";
        var separator = existing.Length == 0 || existing.EndsWith('\n') ? "" : newline;
        File.AppendAllText(path, separator + ToMarkdown(kind, text, now, newline) + newline, Utf8);
        return path;
    }

    /// <summary>
    /// Obsidian'ın ek klasörü ayarına göre dosyanın kopyalanacağı yeri verir; aynı adda dosya varsa sonuna sayı ekler.
    /// Ayar "/" ya da boşsa kasa kökü, "./" ile başlıyorsa günlük notun yanı, değilse kasadaki klasördür.
    /// </summary>
    public string AttachmentPath(string fileName, DateTime now)
    {
        if (!Directory.Exists(vault))
            throw new DirectoryNotFoundException(T("Not klasörü bulunamadı.", "The notes folder was not found."));

        var setting = ReadObsidianSetting("app.json", "attachmentFolderPath").Trim();
        var besideNote = setting.StartsWith("./") || setting == ".";
        var root = besideNote ? Path.GetDirectoryName(PathFor(now))! : vault;
        var folder = Path.GetFullPath(Path.Combine(root, setting.TrimStart('.').Trim('/', ' ')));
        if (!IsInside(folder)) folder = Path.GetFullPath(vault);
        Directory.CreateDirectory(folder);

        var (name, extension) = (Path.GetFileNameWithoutExtension(fileName), Path.GetExtension(fileName));
        var path = Path.Combine(folder, fileName);
        for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} {i}{extension}");
        return path;
    }

    public IReadOnlyList<NoteEntry> ReadRecent(DateTime now, int max)
    {
        var path = PathFor(now);
        if (!File.Exists(path)) return [];

        var entries = new List<NoteEntry>();
        var lines = SplitLines(File.ReadAllText(path));
        for (var i = lines.Length - 1; i >= 0 && entries.Count < max; i--)
        {
            var raw = lines[i].TrimEnd('\r');
            var task = TaskLine().Match(raw);
            if (task.Success)
            {
                entries.Add(new(path, i, raw, task.Groups["text"].Value, true, task.Groups["mark"].Value != " "));
                continue;
            }

            var item = ListLine().Match(raw);
            if (item.Success)
                entries.Add(new(path, i, raw, item.Groups["text"].Value, false, false));
        }

        return entries;
    }

    /// <summary>Bugünden önceki günlerde açık kalmış görevler; en yeni gün önce, gün içinde yazıldığı sırayla.</summary>
    public IReadOnlyList<(DateTime Day, NoteEntry Task)> ReadUnfinished(DateTime now, int days)
    {
        var found = new List<(DateTime, NoteEntry)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { PathFor(now) }; // Haftalık not biçiminde günler aynı dosyaya düşer.
        for (var back = 1; back <= days; back++)
        {
            var day = now.Date.AddDays(-back);
            var path = PathFor(day);
            if (!seen.Add(path) || !File.Exists(path)) continue;
            var lines = SplitLines(File.ReadAllText(path));
            for (var i = 0; i < lines.Length; i++)
            {
                var raw = lines[i].TrimEnd('\r');
                var task = TaskLine().Match(raw);
                if (task.Success && task.Groups["mark"].Value == " " && !string.IsNullOrWhiteSpace(task.Groups["text"].Value))
                    found.Add((day, new(path, i, raw, task.Groups["text"].Value, true, false)));
            }
        }

        return found;
    }

    /// <summary>
    /// Görevi altındaki girintili satırlarla birlikte bugünün notuna ekler, eskisini "[>]" (taşındı) diye işaretler.
    /// Eski nottan hiçbir şey silinmez.
    /// </summary>
    public bool CarryToToday(NoteEntry entry, DateTime now)
    {
        if (!File.Exists(entry.Path)) return false;
        var lines = SplitLines(File.ReadAllText(entry.Path));
        if (entry.LineIndex >= lines.Length || lines[entry.LineIndex].TrimEnd('\r') != entry.Raw) return false;

        var indent = entry.Raw.Length - entry.Raw.TrimStart().Length;
        var text = new StringBuilder(entry.Text);
        foreach (var below in lines.Skip(entry.LineIndex + 1).Select(l => l.TrimEnd('\r')))
        {
            if (string.IsNullOrWhiteSpace(below) || below.Length - below.TrimStart().Length <= indent) break;
            text.Append('\n').Append(below.AsSpan(indent + (below.AsSpan(indent).StartsWith("  ") ? 2 : 1)));
        }

        Append(NoteKind.Todo, text.ToString(), now);
        return MarkCarried(entry);
    }

    public static bool MarkCarried(NoteEntry entry) => SetMark(entry, '>');

    /// <summary>Görevi işaretler ya da işareti kaldırır. Satır bu arada değiştiyse dosyaya dokunmaz.</summary>
    public static bool ToggleTask(NoteEntry entry) => SetMark(entry, entry.IsDone ? ' ' : 'x');

    private static bool SetMark(NoteEntry entry, char symbol)
    {
        if (!entry.IsTask || !File.Exists(entry.Path)) return false;

        using var reader = new StreamReader(entry.Path, Utf8, detectEncodingFromByteOrderMarks: true);
        var content = reader.ReadToEnd();
        var encoding = reader.CurrentEncoding;
        var hasBom = encoding is UTF8Encoding && StartsWithUtf8Bom(entry.Path);
        reader.Close();

        var lines = SplitLines(content);
        if (entry.LineIndex >= lines.Length || lines[entry.LineIndex].TrimEnd('\r') != entry.Raw) return false;

        var line = lines[entry.LineIndex];
        var mark = line.IndexOf('[') + 1;
        lines[entry.LineIndex] = line[..mark] + symbol + line[(mark + 1)..];
        File.WriteAllText(entry.Path, string.Join('\n', lines),
            encoding is UTF8Encoding ? new UTF8Encoding(hasBom) : encoding);
        return true;
    }

    private static string[] SplitLines(string content) => content.Split('\n');

    private static bool StartsWithUtf8Bom(string path)
    {
        Span<byte> head = stackalloc byte[3];
        using var file = File.OpenRead(path);
        return file.ReadAtLeast(head, 3, throwOnEndOfStream: false) == 3 && head.SequenceEqual(Encoding.UTF8.Preamble);
    }

    private static string ToMarkdown(NoteKind kind, string text, DateTime now, string newline)
    {
        var lines = text.Trim().ReplaceLineEndings("\n").Split('\n');
        var time = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        return kind switch
        {
            NoteKind.Heading => "## " + string.Join(' ', lines),
            NoteKind.Quote => string.Join(newline, lines.Select(l => "> " + l)),
            NoteKind.Todo => "- [ ] " + string.Join(newline + "  ", lines),
            _ => $"- {time} " + string.Join(newline + "  ", lines),
        };
    }

    private string NewNoteContent(string notePath, DateTime now)
    {
        var template = ReadConfig().Template.Trim('/', ' ');
        if (template.Length == 0) return "";

        var path = Path.Combine(vault, template);
        if (!File.Exists(path)) path += ".md";
        if (!File.Exists(path)) return "";

        return TemplateField().Replace(File.ReadAllText(path), match =>
        {
            var name = match.Groups["name"].Value.ToLowerInvariant();
            if (name == "title") return Path.GetFileNameWithoutExtension(notePath);
            var format = match.Groups["format"].Success ? match.Groups["format"].Value : name == "time" ? "HH:mm" : DefaultFormat;
            return MomentFormat.TryFormat(format, now, culture, out var value) ? value : match.Value;
        });
    }

    private Config ReadConfig()
    {
        var format = ReadObsidianSetting("daily-notes.json", "format");
        return new(ReadObsidianSetting("daily-notes.json", "folder").Trim('/', ' '),
            string.IsNullOrWhiteSpace(format) ? DefaultFormat : format,
            ReadObsidianSetting("daily-notes.json", "template"));
    }

    private string ReadObsidianSetting(string file, string key)
    {
        try
        {
            var path = Path.Combine(vault, ".obsidian", file);
            if (!File.Exists(path)) return "";
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            return json.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException)
        {
            return ""; // Ayar dosyası okunamıyorsa Obsidian'ın varsayılanlarıyla devam ederiz.
        }
    }

    private string FullPath(string folder, string name) => Path.GetFullPath(Path.Combine(vault, folder, name + ".md"));

    private bool IsInsideVault(string folder, string name) =>
        name.Length > 0 && !Path.IsPathRooted(name) && IsInside(FullPath(folder, name));

    private bool IsInside(string path)
    {
        var root = Path.GetFullPath(vault).TrimEnd(Path.DirectorySeparatorChar);
        return path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
