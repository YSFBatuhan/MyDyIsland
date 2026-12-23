using System.Globalization;
using MyDyIsland.Core;
using Xunit;

public sealed class IdeaTests : IDisposable
{
    // Çarşamba, 14:05
    private static readonly DateTime Now = new(2026, 12, 23, 14, 5, 0);
    private readonly string _vault = Directory.CreateTempSubdirectory("ada").FullName;
    public void Dispose() => Directory.Delete(_vault, true);

    [Theory]
    [InlineData("Yarın 3'te toplantı", "2026-12-24 15:00", "Toplantı", true)]
    [InlineData("yarın 3’te toplantı", "2026-12-24 15:00", "Toplantı", true)]
    [InlineData("Yarın 9'da dişçi", "2026-12-24 09:00", "Dişçi", true)]
    [InlineData("yarın sabah 7 buçukta koşu", "2026-12-24 07:30", "Koşu", true)]
    [InlineData("cuma akşam 8'de sinema", "2026-12-25 20:00", "Sinema", true)]
    [InlineData("Cuma günü 15:30'da veli toplantısı", "2026-12-25 15:30", "Veli toplantısı", true)]
    [InlineData("çarşamba 10.00 rapor", "2026-12-30 10:00", "Rapor", true)]
    [InlineData("haftaya cuma 14:00 sınav", "2027-01-01 14:00", "Sınav", true)]
    [InlineData("haftaya pazartesi 9'da ders", "2026-12-28 09:00", "Ders", true)]
    [InlineData("10 dk sonra ocağı kapat", "2026-12-23 14:15", "Ocağı kapat", true)]
    [InlineData("yarım saat sonra çamaşır", "2026-12-23 14:35", "Çamaşır", true)]
    [InlineData("2 saat sonra", "2026-12-23 16:05", "Hatırlatma", true)]
    [InlineData("3 şubat 11:00 doktor", "2027-02-03 11:00", "Doktor", true)]
    [InlineData("öbür gün saat 5'te maç", "2026-12-25 17:00", "Maç", true)]
    [InlineData("bugün 4'te ara", "2026-12-23 16:00", "Ara", true)]
    [InlineData("akşam 8'de annemi aramayı hatırlat", "2026-12-23 20:00", "Annemi aramayı", true)]
    [InlineData("cuma gece 1'de uçak", "2026-12-26 01:00", "Uçak", true)]
    [InlineData("1'de öğle yemeği", "2026-12-24 13:00", "Yemeği", false)]
    [InlineData("3'te kahve", "2026-12-23 15:00", "Kahve", false)]
    [InlineData("yarın kira", "2026-12-24 09:00", "Kira", false)]
    [InlineData("yarın akşam çöp", "2026-12-24 19:00", "Çöp", false)]
    [InlineData("09:00 ilaç", "2026-12-24 09:00", "İlaç", false)]
    public void Turkish_times_are_understood(string text, string when, string label, bool certain)
    {
        var parsed = ReminderParser.Parse(text, Now);
        Assert.NotNull(parsed);
        Assert.Equal(when, parsed.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Assert.Equal((label, certain), (parsed.Text, parsed.IsCertain));
    }

    [Fact]
    public void Noon_hour_is_afternoon() => Assert.Equal(new DateTime(2026, 12, 24, 13, 0, 0), ReminderParser.Parse("yarın öğlen 1'de yemek", Now)!.When);

    [Theory]
    [InlineData("süt, ekmek, 3 yumurta")]
    [InlineData("toplantı iyi geçti")]
    [InlineData("bugün 10:00 toplantıdaydım")]
    [InlineData("31 şubat 10:00 olmaz")]
    [InlineData("99'da doğdum")]
    [InlineData("")]
    public void Plain_notes_are_not_reminders(string text) => Assert.Null(ReminderParser.Parse(text, Now));

    [Theory]
    [InlineData(0, "Bugün 15:00")]
    [InlineData(1, "Yarın 15:00")]
    [InlineData(2, "Cuma 15:00")]
    [InlineData(42, "3 Şubat 15:00")]
    public void Times_read_naturally(int days, string expected) =>
        Assert.Equal(expected, ReminderParser.Describe(Now.Date.AddDays(days).AddHours(15), Now));

    [Fact]
    public void Shelf_skips_duplicates_and_reports_overflow()
    {
        var shelf = new List<string> { @"C:\a.txt" };
        Assert.Equal((7, 2), Shelf.Add(shelf, [@"c:\A.TXT", .. Enumerable.Range(0, 9).Select(i => $@"C:\{i}.txt")]));
        Assert.Equal(Shelf.Capacity, shelf.Count);
    }

    [Fact]
    public void Clip_history_keeps_newest_without_repeats()
    {
        var clips = new ClipHistory();
        foreach (var text in new[] { "a", "b", "c", " ", "a", "d", "e", "f" }) clips.Add(text);
        Assert.Equal(["f", "e", "d", "a", "c"], clips.Items);
    }

    [Fact]
    public void Best_name_match_comes_first() =>
        Assert.Equal(["Paint", "MS Paint", "Repainter"], QuickSearch.Rank(["Repainter", "MS Paint", "Word", "Paint"], n => n, "PAİNT", 5));

    [Fact]
    public void Notes_are_found_by_title_and_line()
    {
        Directory.CreateDirectory(Path.Combine(_vault, ".obsidian"));
        File.WriteAllText(Path.Combine(_vault, ".obsidian", "gizli.md"), "çilek");
        File.WriteAllText(Path.Combine(_vault, "Alışveriş.md"), "süt\n- [ ] Çilek al");
        File.WriteAllText(Path.Combine(_vault, "Cilek tarifi.md"), "şeker");
        var hits = QuickSearch.FindNotes(_vault, "ÇİLEK", 5, default);
        Assert.Equal([("Cilek tarifi", ""), ("Alışveriş", "[ ] Çilek al")], hits.Select(h => (h.Title, h.Line)));
        Assert.Empty(QuickSearch.FindNotes(_vault, "ç", 5, default));
    }
}
