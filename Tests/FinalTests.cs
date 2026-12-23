using System.Globalization;
using MyDyIsland.Core;
using Xunit;

public sealed class FinalTests : IDisposable
{
    // Çarşamba, 14:05
    private static readonly DateTime Now = new(2026, 12, 23, 14, 5, 0);
    private readonly string _vault = Directory.CreateTempSubdirectory("ada").FullName;
    public void Dispose() => Directory.Delete(_vault, true);

    [Theory]
    [InlineData("her gün 9'da ilaç", "2026-12-24 09:00", "İlaç", "Her gün")]
    [InlineData("her pazartesi 9'da rapor", "2026-12-28 09:00", "Rapor", "Her Pazartesi")]
    [InlineData("Her salı ve perşembe akşam 7'de spor", "2026-12-24 19:00", "Spor", "Her Salı, Perşembe")]
    [InlineData("hafta içi her gün 8:30'da servis", "2026-12-24 08:30", "Servis", "Hafta içi")]
    [InlineData("her hafta sonu 11'de kahvaltı", "2026-12-26 11:00", "Kahvaltı", "Hafta sonu")]
    [InlineData("her ayın 1'inde kira", "2027-01-01 09:00", "Kira", "Her ayın 1. günü")]
    [InlineData("her ay 31'inde fatura", "2026-12-31 09:00", "Fatura", "Her ayın 31. günü")]
    [InlineData("her yıl 3 şubat 10:00 annemin doğum günü", "2027-02-03 10:00", "Annemin doğum günü", "Her yıl 3 Şubat")]
    [InlineData("her sabah vitamin", "2026-12-24 09:00", "Vitamin", "Her gün")]
    [InlineData("her akşam 8'de yürüyüş", "2026-12-23 20:00", "Yürüyüş", "Her gün")]
    [InlineData("2 saatte bir su iç", "2026-12-23 16:05", "Su iç", "2 saatte bir")]
    [InlineData("her saat kalk", "2026-12-23 15:05", "Kalk", "Saatte bir")]
    public void Repeats_are_understood(string text, string when, string label, string rule)
    {
        var parsed = ReminderParser.Parse(text, Now)!;
        Assert.Equal((when, label, rule), (parsed.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), parsed.Text, parsed.Repeat!.Describe()));
    }

    [Theory]
    [InlineData("her şey güzel")]
    [InlineData("her yıl giderim")]
    public void Every_alone_is_not_a_repeat(string text) => Assert.Null(ReminderParser.Parse(text, Now));

    [Fact]
    public void Habit_without_a_time_is_not_certain() => Assert.False(ReminderParser.Parse("her gün koşuyorum", Now)!.IsCertain);

    [Fact]
    public void Missed_repeats_do_not_pile_up()
    {
        Assert.Equal(new DateTime(2026, 12, 24, 9, 0, 0), Repeat.Daily.Next(new(2026, 12, 1, 9, 0, 0), Now));
        Assert.Equal(new DateTime(2026, 12, 23, 14, 30, 0), new Repeat(RepeatKind.Minutes, 30).Next(new(2026, 12, 20, 14, 0, 0), Now));
        Assert.Equal(new DateTime(2027, 2, 28, 9, 0, 0), new Repeat(RepeatKind.Monthly, 31).Next(new(2027, 1, 31, 9, 0, 0), new(2027, 1, 31, 9, 0, 0)));
        Assert.Equal(new DateTime(2028, 2, 29, 9, 0, 0), new Repeat(RepeatKind.Yearly, 229).Next(new(2024, 2, 29, 9, 0, 0), Now));
    }

    private void WriteDay(int back, string text) => File.WriteAllText(Path.Combine(_vault, Now.AddDays(-back).ToString("yyyy-MM-dd") + ".md"), text);
    private string ReadDay(int back) => File.ReadAllText(Path.Combine(_vault, Now.AddDays(-back).ToString("yyyy-MM-dd") + ".md"));

    [Fact]
    public void Unfinished_tasks_come_from_past_days_only()
    {
        WriteDay(0, "- [ ] bugünkü\n");
        WriteDay(1, "- [ ] dünkü\n- [x] bitti\n- [>] taşındı\n- 10:00 not\n- [ ] ikinci\n");
        WriteDay(3, "- [ ] eski\n");
        WriteDay(9, "- [ ] çok eski\n");
        var found = new DailyNotes(_vault, CultureInfo.InvariantCulture).ReadUnfinished(Now, 7);
        Assert.Equal(["dünkü", "ikinci", "eski"], found.Select(f => f.Task.Text));
        Assert.Equal(Now.Date.AddDays(-3), found[2].Day);
    }

    [Fact]
    public void Carrying_copies_details_and_keeps_the_old_note()
    {
        WriteDay(1, "- [ ] kitap al\r\n  - mavi kapak\r\n  ikinci el\r\n- [ ] diğer\r\n");
        var notes = new DailyNotes(_vault, CultureInfo.InvariantCulture);
        var entry = notes.ReadUnfinished(Now, 7)[0].Task;
        Assert.True(notes.CarryToToday(entry, Now));
        Assert.Equal("- [ ] kitap al\n  - mavi kapak\n  ikinci el\n", ReadDay(0));
        Assert.Equal("- [>] kitap al\r\n  - mavi kapak\r\n  ikinci el\r\n- [ ] diğer\r\n", ReadDay(1));
        Assert.False(notes.CarryToToday(entry, Now)); // İkinci tıklama kopya oluşturmaz.
        Assert.Equal("- [ ] kitap al\n  - mavi kapak\n  ikinci el\n", ReadDay(0));
    }

    [Fact]
    public void Sounds_are_mixed_on_one_timeline()
    {
        var line = new AudioTimeline(2);
        short[] Fill(int frames, short value) => Enumerable.Repeat(value, frames * 2).ToArray();
        line.Write(0, TimeSpan.Zero, Fill(480, 100));
        line.Write(0, TimeSpan.FromMilliseconds(13), Fill(480, 100)); // 3 ms oynama: boşluk bırakmaz.
        line.Write(1, TimeSpan.FromMilliseconds(100), Fill(480, 32000)); // Sessizlikten sonra başlayan ses.
        line.Write(0, TimeSpan.FromMilliseconds(100), Fill(480, 32000));
        var output = new short[4800 * 2 + 960];
        line.Read(output);
        Assert.All(output[..1920], v => Assert.Equal(100, v));
        Assert.All(output[1920..9600], v => Assert.Equal(0, v));
        Assert.All(output[9600..], v => Assert.Equal(short.MaxValue, v)); // Taşma cızırtı yapmaz, tepede kesilir.
        line.Write(0, TimeSpan.Zero, Fill(480, 5)); // Okunan yere geç gelen ses atılır.
        var rest = new short[960];
        line.Read(rest);
        Assert.All(rest, v => Assert.Equal(0, v));
    }

    [Fact]
    public void Timeline_survives_long_recordings()
    {
        var line = new AudioTimeline(1);
        var block = new short[960 * 2];
        for (var i = 0; i < 1000; i++)
        {
            Array.Fill(block, (short)(i + 1));
            line.Write(0, TimeSpan.FromMilliseconds(20 * i), block);
            line.Read(block);
            Assert.True(block.All(v => v == i + 1));
        }
    }

    [Fact]
    public void Calendar_reads_repeats_changes_and_links()
    {
        const string ics = """
            BEGIN:VCALENDAR
            VERSION:2.0
            PRODID:-//Google Inc//Google Calendar 70.9054//EN
            BEGIN:VEVENT
            UID:haftalik
            DTSTART;TZID=Europe/Istanbul:20261207T100000
            DTEND;TZID=Europe/Istanbul:20261207T110000
            RRULE:FREQ=WEEKLY;BYDAY=MO,TH
            EXDATE;TZID=Europe/Istanbul:20261224T100000
            SUMMARY:Ekip toplantısı
            X-GOOGLE-CONFERENCE:https://meet.google.com/abc-defg-hij
            END:VEVENT
            BEGIN:VEVENT
            UID:haftalik
            RECURRENCE-ID;TZID=Europe/Istanbul:20261228T100000
            DTSTART;TZID=Europe/Istanbul:20261228T130000
            DTEND;TZID=Europe/Istanbul:20261228T140000
            SUMMARY:Ekip toplantısı (ertelendi)
            END:VEVENT
            BEGIN:VEVENT
            UID:tek
            DTSTART:20261223T150000Z
            DTEND:20261223T160000Z
            SUMMARY:Görüşme
            DESCRIPTION:Katıl: https://us02web.zoom.us/j/123?pwd=a&amp;b=1 \n kötü https://ornek.com/x
            END:VEVENT
            BEGIN:VEVENT
            UID:gun
            DTSTART;VALUE=DATE:20261225
            DTEND;VALUE=DATE:20261226
            SUMMARY:Tatil
            LOCATION:https://kotu-meet.google.com.ornek.com/abc
            END:VEVENT
            BEGIN:VEVENT
            UID:iptal
            DTSTART:20261224T080000Z
            DTEND:20261224T090000Z
            STATUS:CANCELLED
            SUMMARY:İptal
            END:VEVENT
            END:VCALENDAR
            """;
        static DateTime Utc(int day, int hour) => new DateTime(2026, 12, day, hour, 0, 0, DateTimeKind.Utc).ToLocalTime();
        var events = CalendarFeed.Read(ics, Utc(23, 11), Utc(30, 11));
        Assert.Equal(["Görüşme", "Tatil", "Ekip toplantısı (ertelendi)"], events.Select(e => e.Title));
        Assert.Equal((Utc(23, 15), Utc(23, 16), false), (events[0].Start, events[0].End, events[0].IsAllDay));
        Assert.Equal("https://us02web.zoom.us/j/123?pwd=a&b=1", events[0].JoinLink);
        Assert.Equal((new DateTime(2026, 12, 25), true, null), (events[1].Start, events[1].IsAllDay, events[1].JoinLink));
        Assert.Equal(Utc(28, 10), events[2].Start);
        Assert.Equal("https://meet.google.com/abc-defg-hij", Assert.Single(CalendarFeed.Read(ics, Utc(30, 11), Utc(31, 23))).JoinLink);
    }

    [Fact]
    public void Web_page_is_not_a_calendar() => Assert.Throws<FormatException>(() => CalendarFeed.Read("<html>Giriş yap</html>", Now, Now.AddDays(1)));
}
