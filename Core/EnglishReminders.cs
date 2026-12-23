using System.Globalization;
using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

/// <summary>"Tomorrow at 3 meeting", "every monday 9am report", "in 10 min tea" gibi İngilizce cümleleri okur.</summary>
internal static partial class EnglishReminders
{
    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private const string FullDays = "monday|tuesday|wednesday|thursday|friday|saturday|sunday";
    private const string Days = FullDays + "|mon|tues|tue|wed|thurs|thur|thu|fri|sat|sun";
    private const string Months = "january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec";

    [GeneratedRegex(@"\b(please\s+)?remind\s+me(\s+to)?\b", Options)]
    private static partial Regex Ask();

    [GeneratedRegex(@"\b(every\s+((?<n>\d{1,3})\s*)?(?<unit>minute|min|hour|hr)s?|(?<unit>hour)ly)\b", Options)]
    private static partial Regex EveryFew();

    [GeneratedRegex(@"\b((every|each)\s+(?<part>weekday|weekend)|(on\s+)?(?<part>weekday|weekend)s)\b", Options)]
    private static partial Regex EveryPart();

    [GeneratedRegex(@"\b(every|each)\s+(?<day>" + Days + @")((\s*,\s*and\s+|\s*,\s*|\s+and\s+|\s+)(?<day>" + Days + @"))*\b", Options)]
    private static partial Regex EveryWeekDay();

    [GeneratedRegex(@"\b((every|each)\s+month\s+on\s+(the\s+)?(?<d>\d{1,2})(st|nd|rd|th)?|(on\s+)?(the\s+)?(?<d>\d{1,2})(st|nd|rd|th)?\s+of\s+(every|each)\s+month)\b", Options)]
    private static partial Regex EveryMonth();

    [GeneratedRegex(@"\b(every|each)\s+year\b", Options)]
    private static partial Regex EveryYear();

    [GeneratedRegex(@"\b((every|each)\s+(day\b|(?=(morning|noon|afternoon|evening|night)\b))|daily\b)", Options)]
    private static partial Regex EveryDay();

    [GeneratedRegex(@"\bin\s+((?<half>half\s+an\s+hour)|((?<n>\d{1,4})\s*|an?\s+)(?<unit>minutes?|mins?|m|hours?|hrs?|h|days?|weeks?))\b", Options)]
    private static partial Regex Relative();

    [GeneratedRegex(@"\b(?<day>(the\s+)?day\s+after\s+tomorrow|tomorrow|today|tonight)\b", Options)]
    private static partial Regex NearDay();

    [GeneratedRegex(@"\b((on\s+)?(the\s+)?(?<d>\d{1,2})(st|nd|rd|th)?\s+(of\s+)?(?<m>" + Months + @")|(on\s+)?(?<m>" + Months + @")\s+(the\s+)?(?<d>\d{1,2})(st|nd|rd|th)?(?!:))\b", Options)]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"\b(((?<next>next)|on|this)\s+(?<day>" + Days + @")|(?<day>" + FullDays + @"))\b", Options)]
    private static partial Regex WeekDay();

    [GeneratedRegex(@"\b((at\s+)?(?<h>\d{1,2}):(?<m>[0-5]\d)(\s*(?<half>[ap])\.?m\b\.?)?(?![\d:])|(at\s+)?(?<h>\d{1,2})\s*(?<half>[ap])\.?m\b\.?|(at\s+)?half\s+past\s+(?<past>\d{1,2})\b|(at\s+)?(?<word>noon|midday|midnight)\b|at\s+(?<h>\d{1,2})\b(?![:%]|\s*(minutes?|mins?|hours?|people|percent)\b))", Options)]
    private static partial Regex Clock();

    [GeneratedRegex(@"\b(in\s+the\s+|(?<today>this)\s+|at\s+)?(?<part>morning|afternoon|evening|night)\b", Options)]
    private static partial Regex DayPart();

    public static ParsedReminder? Parse(string text, DateTime now)
    {
        var left = text.ToCharArray();
        var searched = text.ToLowerInvariant();

        Match Take(Regex pattern)
        {
            var match = pattern.Match(searched);
            if (!match.Success) return match;
            searched = searched[..match.Index] + new string(' ', match.Length) + searched[(match.Index + match.Length)..];
            Array.Fill(left, ' ', match.Index, match.Length);
            return match;
        }

        static int Number(Group group) => int.Parse(group.Value, CultureInfo.InvariantCulture);

        var asked = Take(Ask()).Success;
        if (Take(EveryFew()) is { Success: true } few)
        {
            var count = few.Groups["n"].Success ? Number(few.Groups["n"]) : 1;
            if (count == 0) return null;
            var minutes = few.Groups["unit"].Value[0] == 'h' ? count * 60 : count;
            return new(now.AddMinutes(minutes), ReminderParser.Label(left), true, new(RepeatKind.Minutes, minutes));
        }

        Repeat? repeat = null;
        var yearly = false;
        if (Take(EveryPart()) is { Success: true } half) repeat = half.Groups["part"].Value == "weekday" ? Repeat.OnWorkDays : Repeat.OnWeekEnds;
        else if (Take(EveryWeekDay()) is { Success: true } named) repeat = Repeat.On(named.Groups["day"].Captures.Select(c => DayNamed(c.Value)));
        else if (Take(EveryMonth()) is { Success: true } monthly)
        {
            if (Number(monthly.Groups["d"]) is < 1 or > 31) return null;
            repeat = new(RepeatKind.Monthly, Number(monthly.Groups["d"]));
        }
        else if (Take(EveryYear()).Success) yearly = true;
        else if (Take(EveryDay()).Success) repeat = Repeat.Daily;

        if (Take(Relative()) is { Success: true } relative)
        {
            if (relative.Groups["half"].Success) return new(now.AddMinutes(30), ReminderParser.Label(left), true);
            var n = relative.Groups["n"].Success ? Number(relative.Groups["n"]) : 1;
            if (n == 0) return null;
            var when = relative.Groups["unit"].Value[0] switch
            {
                'h' => now.AddHours(n),
                'd' => now.AddDays(n),
                'w' => now.AddDays(7 * n),
                _ => now.AddMinutes(n),
            };
            return new(when, ReminderParser.Label(left), true);
        }

        DateTime? day = null;
        string? part = null;
        if (Take(NearDay()) is { Success: true } near)
        {
            day = now.Date.AddDays(near.Groups["day"].Value switch { "today" or "tonight" => 0, "tomorrow" => 1, _ => 2 });
            if (near.Value == "tonight") part = "aksam";
        }
        else if (Take(MonthDay()) is { Success: true } date)
        {
            day = ReminderParser.NextDate(now, Array.FindIndex(ShortMonths, m => date.Groups["m"].Value.StartsWith(m, StringComparison.Ordinal)) + 1, Number(date.Groups["d"]));
            if (day is null) return null;
        }
        else if (Take(WeekDay()) is { Success: true } week)
            day = ReminderParser.NextWeekDay(now, DayNamed(week.Groups["day"].Value), week.Groups["next"].Success);

        if (yearly)
        {
            if (day is null) return null;
            repeat = new(RepeatKind.Yearly, day.Value.Month * 100 + day.Value.Day);
        }

        // Saat, "at night" gibi gün bölümünden önce aranır; "at 9 in the evening" ikisini de içerir.
        var clock = Take(Clock());
        if (Take(DayPart()) is { Success: true } p)
        {
            if (p.Groups["today"].Success) day ??= now.Date;
            part = p.Groups["part"].Value switch { "morning" => "sabah", "afternoon" => "ogleden sonra", "evening" => "aksam", _ => "gece" };
        }

        (int Hour, int Minute, bool IsExact)? time = null;
        if (clock.Groups["word"].Success) time = clock.Groups["word"].Value == "midnight" ? (0, 0, true) : (12, 0, true);
        else if (clock.Groups["past"].Success) time = (Number(clock.Groups["past"]), 30, false);
        else if (clock.Success)
        {
            var hour = Number(clock.Groups["h"]);
            var minute = clock.Groups["m"].Success ? Number(clock.Groups["m"]) : 0;
            var exact = clock.Groups["m"].Success && clock.Groups["h"].Length == 2;
            if (clock.Groups["half"].Success)
            {
                if (hour is < 1 or > 12) return null;
                hour = hour % 12 + (clock.Groups["half"].Value == "p" ? 12 : 0);
                exact = true;
            }

            time = (hour, minute, exact);
        }

        return ReminderParser.Compose(now, left, asked, day, part, time, repeat);
    }

    private static readonly string[] ShortMonths = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    private static DayOfWeek DayNamed(string name) => name[..2] switch
    {
        "mo" => DayOfWeek.Monday,
        "tu" => DayOfWeek.Tuesday,
        "we" => DayOfWeek.Wednesday,
        "th" => DayOfWeek.Thursday,
        "fr" => DayOfWeek.Friday,
        "sa" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };
}
