using MyDyIsland.Core;
using Xunit;

namespace Tests;

public class CalendarTests
{
    private static readonly DateTime Day = new(2026, 12, 23);

    private static Meeting At(int hour, string title, string calendar, string? link = null) => new(Day.AddHours(hour), Day.AddHours(hour + 1), false, title, link) { Calendar = calendar };

    [Fact]
    public void MergesCalendarsWithoutRepeatingTheSameEvent()
    {
        var merged = CalendarFeed.Merge([[At(15, "Toplantı", "Google"), At(9, "Spor", "Google")], [At(15, "toplantı", "Outlook", "https://teams.microsoft.com/meet/1"), At(12, "Yemek", "Outlook")]]);
        Assert.Equal(["Spor", "Yemek", "toplantı"], merged.Select(m => m.Title));
        Assert.NotNull(merged[2].JoinLink);
    }

    [Theory]
    [InlineData("https://calendar.google.com/calendar/ical/x/basic.ics", "Google 2")]
    [InlineData("https://outlook.live.com/owa/calendar/x/calendar.ics", "Outlook")]
    [InlineData("https://outlook.office365.com/owa/calendar/x/calendar.ics", "Outlook")]
    [InlineData("https://www.okul.edu.tr/takvim.ics", "okul.edu.tr")]
    public void NamesCalendarsByTheirAddress(string address, string name) => Assert.Equal(name, CalendarFeed.NameFor(new(address), ["Google"]));

    [Fact]
    public void MonthStartsOnMonday()
    {
        var days = CalendarFeed.MonthDays(Day);
        Assert.Equal(new DateTime(2026, 11, 30), days[0]);
        Assert.Equal(42, days.Count);
        Assert.Equal(new DateTime(2027, 2, 1), CalendarFeed.MonthDays(new(2027, 2, 9))[0]);
    }

    [Fact]
    public void LongEventsAreOnEveryDayTheyCover()
    {
        var holiday = new Meeting(Day, Day.AddDays(3), true, "İzin", null);
        Assert.Equal([false, true, true, true, false], Enumerable.Range(-1, 5).Select(i => holiday.IsOn(Day.AddDays(i))));
        Assert.True(new Meeting(Day, Day, false, "Anlık", null).IsOn(Day));
    }

    /// <summary>Outlook saat dilimlerini Windows'taki adlarıyla yazar.</summary>
    [Fact]
    public void ReadsOutlookTimes()
    {
        const string ics = """
            BEGIN:VCALENDAR
            METHOD:PUBLISH
            PRODID:Microsoft Exchange Server 2010
            VERSION:2.0
            X-WR-CALNAME:Takvim
            BEGIN:VTIMEZONE
            TZID:Turkey Standard Time
            BEGIN:STANDARD
            DTSTART:16010101T000000
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0300
            END:STANDARD
            BEGIN:DAYLIGHT
            DTSTART:16010101T000000
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0300
            END:DAYLIGHT
            END:VTIMEZONE
            BEGIN:VEVENT
            RRULE:FREQ=WEEKLY;UNTIL=20270201T070000Z;INTERVAL=1;BYDAY=WE;WKST=MO
            UID:040000008200E00074C5B7101A82E008
            SUMMARY:Haftalık görüşme
            DTSTART;TZID=Turkey Standard Time:20261223T100000
            DTEND;TZID=Turkey Standard Time:20261223T110000
            CLASS:PUBLIC
            PRIORITY:5
            DTSTAMP:20261201T080000Z
            TRANSP:OPAQUE
            STATUS:CONFIRMED
            SEQUENCE:0
            LOCATION:Microsoft Teams Toplantısı
            X-MICROSOFT-CDO-BUSYSTATUS:BUSY
            END:VEVENT
            END:VCALENDAR
            """;
        var found = CalendarFeed.Read(ics, new(2026, 12, 20), new(2027, 1, 2));
        Assert.Equal([new DateTime(2026, 12, 23, 7, 0, 0), new DateTime(2026, 12, 30, 7, 0, 0)], found.Select(m => m.Start.ToUniversalTime()));
        Assert.Equal("Haftalık görüşme", found[0].Title);
    }
}
