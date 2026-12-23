using System.Globalization;
using System.Text;
using MyDyIsland.Core;
using Xunit;

public sealed class CoreTests : IDisposable
{
    private static readonly CultureInfo Tr = new("tr-TR");
    private static readonly DateTime Now = new(2026, 12, 23, 14, 5, 0);
    private readonly string _vault = Directory.CreateTempSubdirectory("ada").FullName;

    public void Dispose() => Directory.Delete(_vault, true);

    private DailyNotes Notes => new(_vault, Tr);

    private void Configure(string json)
    {
        Directory.CreateDirectory(Path.Combine(_vault, ".obsidian"));
        File.WriteAllText(Path.Combine(_vault, ".obsidian", "daily-notes.json"), json);
    }

    [Theory]
    [InlineData("YYYY-MM-DD", "2026-12-23")]
    [InlineData("YYYY/MM-MMMM/DD dddd", "2026/12-Aralık/23 Çarşamba")]
    [InlineData("[Gün] D.M.YY", "Gün 23.12.26")]
    [InlineData("GGGG-[W]WW", "2026-W52")]
    public void Moment_formats(string format, string expected)
    {
        Assert.True(MomentFormat.TryFormat(format, Now, Tr, out var result));
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Appends_to_default_daily_note()
    {
        var path = Notes.Append(NoteKind.Note, "Süt al\nekmek", Now);
        Notes.Append(NoteKind.Todo, "Ödev", Now);
        Assert.Equal(Path.Combine(_vault, "2026-12-23.md"), path);
        Assert.Equal("- 14:05 Süt al\n  ekmek\n- [ ] Ödev\n", File.ReadAllText(path));
    }

    [Fact]
    public void Uses_obsidian_folder_format_and_template()
    {
        Configure("""{"folder":"Günlük","format":"YYYY/DD-MM","template":"Şablon/gun"}""");
        Directory.CreateDirectory(Path.Combine(_vault, "Şablon"));
        File.WriteAllText(Path.Combine(_vault, "Şablon", "gun.md"), "# {{title}}\n{{date:DD MMMM}} {{time}}");
        var path = Notes.Append(NoteKind.Heading, "Toplantı", Now);
        Assert.Equal(Path.Combine(_vault, "Günlük", "2026", "23-12.md"), path);
        Assert.Equal("# 23-12\n23 Aralık 14:05\n## Toplantı\n", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("Do MMMM")]
    [InlineData("[../../disari]")]
    public void Unsafe_or_unsupported_format_falls_back(string format)
    {
        Configure($$"""{"format":"{{format}}"}""");
        Assert.Equal(Path.Combine(_vault, "2026-12-23.md"), Notes.PathFor(Now));
    }

    [Fact]
    public void Broken_config_uses_defaults()
    {
        Configure("{bozuk");
        Assert.Equal(Path.Combine(_vault, "2026-12-23.md"), Notes.PathFor(Now));
    }

    [Fact]
    public void Keeps_existing_content_and_crlf()
    {
        var path = Notes.PathFor(Now);
        File.WriteAllText(path, "eski\r\nsatır");
        Notes.Append(NoteKind.Quote, "söz", Now);
        Assert.Equal("eski\r\nsatır\r\n> söz\r\n", File.ReadAllText(path));
    }

    [Fact]
    public void Missing_vault_throws_and_creates_nothing()
    {
        var missing = Path.Combine(_vault, "yok");
        Assert.Throws<DirectoryNotFoundException>(() => new DailyNotes(missing, Tr).Append(NoteKind.Note, "x", Now));
        Assert.False(Directory.Exists(missing));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Toggles_only_the_right_task_and_preserves_bytes(bool bom)
    {
        var path = Notes.PathFor(Now);
        var enc = new UTF8Encoding(bom);
        File.WriteAllText(path, "# Gün\r\n- [ ] bir\r\n- [x] iki\r\nson", enc);
        var entries = Notes.ReadRecent(Now, 5);
        Assert.Equal(["iki", "bir"], entries.Select(e => e.Text));
        Assert.True(DailyNotes.ToggleTask(entries[1]));
        Assert.Equal([.. enc.GetPreamble(), .. enc.GetBytes("# Gün\r\n- [x] bir\r\n- [x] iki\r\nson")], File.ReadAllBytes(path));
        // Aynı eski kayıtla ikinci deneme: satır değişti, dokunulmamalı.
        Assert.False(DailyNotes.ToggleTask(entries[1]));
    }

    [Theory]
    [InlineData("25", 1500, "")]
    [InlineData("25 çay demle", 1500, "çay demle")]
    [InlineData("1 saat 30 dk toplantı", 5400, "toplantı")]
    [InlineData("90sn", 90, "")]
    [InlineData("1sa30dk", 5400, "")]
    [InlineData("25 3 soru çöz", 1500, "3 soru çöz")]
    [InlineData("1,5 saat", 5400, "")]
    [InlineData("5 sınav", 300, "sınav")]
    public void Parses_durations(string input, int seconds, string label)
    {
        Assert.True(DurationParser.TryParse(input, out var duration, out var parsed));
        Assert.Equal(seconds, duration.TotalSeconds);
        Assert.Equal(label, parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("çay")]
    [InlineData("0")]
    [InlineData("99 saat")]
    public void Rejects_bad_durations(string input) => Assert.False(DurationParser.TryParse(input, out _, out _));

    [Fact]
    public void Countdown_pauses_and_survives_sleep()
    {
        var timer = new Countdown();
        timer.Start(TimeSpan.FromMinutes(25), "", Now);
        timer.TogglePause(Now.AddMinutes(5));
        Assert.Equal(20, timer.Remaining(Now.AddHours(1)).TotalMinutes);
        timer.TogglePause(Now.AddHours(1));
        Assert.Equal("19:00", Countdown.Format(timer.Remaining(Now.AddMinutes(61))));
        Assert.Equal(TimeSpan.Zero, timer.Remaining(Now.AddHours(9)));
        Assert.Equal("1:05:00", Countdown.Format(TimeSpan.FromMinutes(65)));
    }

    [Fact]
    public void Slash_matches_with_and_without_turkish_letters()
    {
        Assert.Equal(SlashCommands.All.Count, SlashCommands.Match("/").Count);
        Assert.Equal("Başlık", Assert.Single(SlashCommands.Match("/baslik")).Name);
        Assert.Equal("Başlık", Assert.Single(SlashCommands.Match("/BAŞLIK")).Name);
        Assert.Equal(NoteMode.Todo, Assert.Single(SlashCommands.Match("/görev")).Mode);
        Assert.Empty(SlashCommands.Match("a/b"));
        Assert.Empty(SlashCommands.Match("/home dizini"));
    }

    [Fact]
    public void Finds_vaults_most_recent_first()
    {
        var a = Directory.CreateDirectory(Path.Combine(_vault, "a")).FullName;
        var b = Directory.CreateDirectory(Path.Combine(_vault, "b")).FullName;
        var json = Path.Combine(_vault, "obsidian.json");
        File.WriteAllText(json, System.Text.Json.JsonSerializer.Serialize(new
        {
            vaults = new Dictionary<string, object>
            {
                ["1"] = new { path = a, ts = 1 }, ["2"] = new { path = b, ts = 2 }, ["3"] = new { path = "/yok", ts = 3 },
            },
        }));
        Assert.Equal([b, a], ObsidianVaults.Find(json));
        Assert.Empty(ObsidianVaults.Find("/yok.json"));
    }
}
