using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

/// <summary>Görüntü ve videoların hangi alt klasöre gideceğini bulur: "Oyun/GTA V", "Tarayıcı/Chrome" gibi.</summary>
public static partial class CaptureFolders
{
    private const int MaxDepth = 4, MaxNameLength = 60;

    /// <summary>Oyun mağazalarının kurulum klasörleri; oyunun adı hemen ardından gelen klasördür.</summary>
    private static readonly string[] Libraries =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Galaxy\Games\", @"\GOG Games\", @"\XboxGames\", @"\Riot Games\",
        @"\Rockstar Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Origin Games\",
    ];

    /// <summary>Aynı klasörlerde duran ama oyun olmayan mağaza programları.</summary>
    private static readonly string[] Launchers = ["Launcher", "Social Club", "Riot Client", "Epic Online Services", "DirectXRedist"];

    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Tarayıcı/Chrome", ["msedge"] = "Tarayıcı/Edge", ["firefox"] = "Tarayıcı/Firefox", ["opera"] = "Tarayıcı/Opera",
        ["brave"] = "Tarayıcı/Brave", ["vivaldi"] = "Tarayıcı/Vivaldi", ["explorer"] = "Masaüstü",
        ["RobloxPlayerBeta"] = "Oyun/Roblox", ["Minecraft.Windows"] = "Oyun/Minecraft",
    };

    [GeneratedRegex(@"(\s+v?\d+\.\d.*|\s*\([^)]*\)\s*)$", RegexOptions.IgnoreCase)]
    private static partial Regex VersionTail();

    /// <param name="program">Öndeki programın tam yolu.</param>
    /// <param name="description">Program dosyasında yazan ad.</param>
    /// <param name="title">Pencerenin başlığı.</param>
    /// <param name="isGame">Windows bu programı oyun olarak tanıyorsa true.</param>
    /// <returns>"/" ile ayrılmış klasör; bir şey çıkarılamazsa boş.</returns>
    public static string Suggest(string program, string? description, string? title, bool isGame)
    {
        program = program.Replace('/', '\\');
        var file = program[(program.LastIndexOf('\\') + 1)..];
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        if (Known.TryGetValue(file, out var known)) return known;
        title = title?.Trim() ?? "";

        // Java ile çalışan her program aynı dosya adını taşır; Minecraft'ı başlığı ele verir.
        if (file.StartsWith("java", StringComparison.OrdinalIgnoreCase) && title.StartsWith("Minecraft", StringComparison.OrdinalIgnoreCase)) return "Oyun/Minecraft";
        if (FindInLibrary(program) is { } game) return Join("Oyun", Tidy(game));

        // Mağaza uygulamaları tek bir taşıyıcı programda çalışır; asıl ad başlığın sonundadır.
        if (file.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            (description, file) = (null, title[(title.LastIndexOf(" - ", StringComparison.Ordinal) is var at and >= 0 ? at + 3 : 0)..]);

        if (isGame) return Join("Oyun", Tidy(FirstFilled(VersionTail().Replace(title, ""), description, file)));
        return Join("Uygulama", Tidy(FirstFilled(description, file)));
    }

    /// <summary>
    /// Bulunan klasörü arayüzün dilinde yazar: "Oyun/GTA V" İngilizcede "Games/GTA V" olur.
    /// Kullanıcının seçimi hep Türkçe önerinin altında saklanır; dil değişince unutulmaz.
    /// </summary>
    public static string Localize(string suggested)
    {
        var slash = suggested.IndexOf('/');
        var group = slash < 0 ? suggested : suggested[..slash];
        return group switch
        {
            "Oyun" => T(group, "Games"),
            "Tarayıcı" => T(group, "Browser"),
            "Uygulama" => T(group, "Apps"),
            "Masaüstü" => T(group, "Desktop"),
            _ => group,
        } + suggested[group.Length..];
    }

    private static string? FindInLibrary(string program)
    {
        foreach (var library in Libraries)
        {
            var at = program.IndexOf(library, StringComparison.OrdinalIgnoreCase);
            if (at < 0) continue;
            var rest = program[(at + library.Length)..];
            var end = rest.IndexOf('\\');
            if (end > 0 && !Launchers.Contains(rest[..end], StringComparer.OrdinalIgnoreCase)) return rest[..end];
        }

        return null;
    }

    private static string FirstFilled(params string?[] names) => names.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "";

    private static string Tidy(string name) => name
        .Replace("™", "").Replace("®", "").Replace("©", "").Replace('_', ' ')
        .Replace("Grand Theft Auto", "GTA", StringComparison.OrdinalIgnoreCase)
        .Replace('/', ' ').Replace('\\', ' ');

    private static string Join(string group, string name) => Clean(name) is { Length: > 0 } clean ? $"{group}/{clean}" : "";

    /// <summary>
    /// Yazılan klasörü güvenli hâle getirir: Windows'un kabul etmediği harfler ve ".." atılır, böylece sonuç her zaman ana klasörün içinde kalır.
    /// </summary>
    public static string Clean(string typed)
    {
        var parts = typed.Split('/', '\\').Select(CleanName).Where(p => p.Length > 0).Take(MaxDepth);
        return string.Join('/', parts);
    }

    private static string CleanName(string name)
    {
        var kept = string.Concat(name.Where(c => c >= ' ' && !"<>:\"|?*".Contains(c)));
        kept = string.Join(' ', kept.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (kept.Length > MaxNameLength) kept = kept[..MaxNameLength];
        kept = kept.Trim(' ', '.'); // Windows sondaki noktayı sessizce siler; ".." da burada düşer.
        return Reserved().IsMatch(kept) ? "_" + kept : kept;
    }

    [GeneratedRegex(@"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Reserved();

    /// <summary>Ana klasörlerin altındaki klasörler, en son kullanılan başta.</summary>
    public static IReadOnlyList<string> Existing(IEnumerable<string> roots)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = MaxDepth - 1, IgnoreInaccessible = true };
        return
        [
            .. roots.Where(Directory.Exists)
                .SelectMany(root => new DirectoryInfo(root).EnumerateDirectories("*", options)
                    .Select(d => (Name: Path.GetRelativePath(root, d.FullName).Replace('\\', '/'), d.LastWriteTimeUtc)))
                .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Max(d => d.LastWriteTimeUtc))
                .Select(g => g.First().Name),
        ];
    }

    public static string PathIn(string root, string folder) => Path.Combine([root, .. folder.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    /// <summary>Dosyayı başka klasöre taşır; orada aynı adda dosya varsa üstüne yazmaz, sonuna sayı ekler.</summary>
    /// <returns>Dosyanın yeni yolu.</returns>
    public static string Move(string file, string targetFolder)
    {
        if (Path.GetFullPath(Path.GetDirectoryName(file)!).Equals(Path.GetFullPath(targetFolder), StringComparison.OrdinalIgnoreCase)) return file;
        Directory.CreateDirectory(targetFolder);
        var (name, extension) = (Path.GetFileNameWithoutExtension(file), Path.GetExtension(file));
        var target = Path.Combine(targetFolder, name + extension);
        for (var i = 2; File.Exists(target); i++) target = Path.Combine(targetFolder, $"{name} {i}{extension}");
        File.Move(file, target);
        return target;
    }
}
