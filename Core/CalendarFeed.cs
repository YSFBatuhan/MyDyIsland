using System.Text.RegularExpressions;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace MyDyIsland.Core;

public sealed record Meeting(DateTime Start, DateTime End, bool IsAllDay, string Title, string? JoinLink)
{
    /// <summary>Hangi takvimden geldiği ("Google", "Outlook").</summary>
    public string Calendar { get; init; } = "";

    /// <summary>Etkinlik o günün en az bir bölümünde sürüyor mu?</summary>
    public bool IsOn(DateTime day) => Start < day.Date.AddDays(1) && (End > day.Date || Start >= day.Date);
}

/// <summary>Google, Outlook ve benzerlerinin verdiği iCal (.ics) takvimini okur. Zamanlar yerel saattir.</summary>
public static partial class CalendarFeed
{
    // Takvim daveti dışarıdan gelir; yalnızca bilinen toplantı adresleri "Katıl" düğmesine dönüşür.
    [GeneratedRegex(@"https://(meet\.google\.com/[a-z]|([a-z0-9-]+\.)?zoom\.us/(j|my|w|s)/|teams\.microsoft\.com/(l/meetup-join|meet)/|teams\.live\.com/meet/|([a-z0-9-]+\.)?webex\.com/)[^\s""'<>\\]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MeetingLink();

    /// <exception cref="FormatException">Metin bir takvim değil.</exception>
    public static IReadOnlyList<Meeting> Read(string ics, DateTime from, DateTime to)
    {
        if (!ics.AsSpan().TrimStart("\uFEFF \r\n\t").StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Bu adres bir takvim dosyası vermiyor.");

        Calendar? calendar;
        try
        {
            calendar = Calendar.Load(ics);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new FormatException("Takvim okunamadı.", e);
        }

        var found = new List<Meeting>();
        if (calendar is null) return found;
        // Bir gün geriden başlanır ki şu an süren etkinlik de görünsün.
        var start = new CalDateTime(DateTime.SpecifyKind(from.AddDays(-1).ToUniversalTime(), DateTimeKind.Utc));
        try
        {
            Collect(calendar.GetOccurrences<CalendarEvent>(start));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Bozuk tek bir etkinlik hepsini durdurmasın: teker teker okunur, okunamayan atlanır.
            found.Clear();
            foreach (var one in calendar.Events)
            {
                try
                {
                    Collect(one.GetOccurrences(start));
                }
                catch (Exception inner) when (inner is not OutOfMemoryException)
                {
                    // Atlandı.
                }
            }
        }

        return found.OrderBy(m => m.Start).ToList();

        void Collect(IEnumerable<Occurrence> occurrences)
        {
            foreach (var occurrence in occurrences)
            {
                if (Local(occurrence.Period.StartTime) is var begins && begins >= to) break;
                if (occurrence.Source is not CalendarEvent source || string.Equals(source.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
                var allDay = !occurrence.Period.StartTime.HasTime;
                var ends = occurrence.Period.EffectiveEndTime is { } end ? Local(end) : begins;
                if (ends <= from && begins < from) continue;
                found.Add(new(begins, ends, allDay, string.IsNullOrWhiteSpace(source.Summary) ? T("Adsız etkinlik", "Untitled event") : source.Summary.Trim(), FindLink(source)));
            }
        }
    }

    /// <summary>Takvimleri tek listede birleştirir. İki takvimde de duran aynı etkinlik bir kez görünür.</summary>
    public static IReadOnlyList<Meeting> Merge(IEnumerable<IReadOnlyList<Meeting>> calendars) =>
        [.. calendars.SelectMany(c => c)
            .GroupBy(m => (m.Start, m.End, m.Title.ToUpperInvariant()))
            .Select(same => same.FirstOrDefault(m => m.JoinLink is not null) ?? same.First())
            .OrderBy(m => m.Start)];

    /// <summary>Takvimin kısa adı: adresin sahibinden anlaşılır, aynı addan ikinci takvime sayı eklenir.</summary>
    public static string NameFor(Uri address, IReadOnlyCollection<string> taken)
    {
        var host = address.Host.ToLowerInvariant();
        var name = host.Contains("google") ? "Google"
            : host.Contains("outlook") || host.Contains("office") || host.EndsWith("live.com") ? "Outlook"
            : host.Contains("icloud") ? "iCloud" : host.StartsWith("www.") ? host[4..] : host;
        var unique = name;
        for (var i = 2; taken.Contains(unique); i++) unique = $"{name} {i}";
        return unique;
    }

    /// <summary>Ay çizelgesinin 42 günü; hafta pazartesi başlar.</summary>
    public static IReadOnlyList<DateTime> MonthDays(DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var monday = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        return [.. Enumerable.Range(0, 42).Select(i => monday.AddDays(i))];
    }

    private static DateTime Local(CalDateTime time) =>
        time.HasTime && !time.IsFloating ? time.AsUtc.ToLocalTime() : DateTime.SpecifyKind(time.Value, DateTimeKind.Local);

    private static string? FindLink(CalendarEvent source)
    {
        var google = source.Properties.FirstOrDefault(p => p.Name.Equals("X-GOOGLE-CONFERENCE", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        foreach (var text in new[] { google, source.Location, source.Url?.ToString(), source.Description })
            if (text is not null && MeetingLink().Match(text) is { Success: true } match) return match.Value.Replace("&amp;", "&");
        return null;
    }
}
