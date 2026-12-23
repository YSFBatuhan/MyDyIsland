using System.Globalization;
using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

public sealed record Reminder(DateTime When, string Text, Repeat? Repeat = null);

/// <summary>IsCertain: düz bir notun içinde geçse bile hatırlatma istendiği açıktır (gün ve saat birlikte, "sonra" ya da "hatırlat").</summary>
public sealed record ParsedReminder(DateTime When, string Text, bool IsCertain, Repeat? Repeat = null);

/// <summary>"Yarın 3'te toplantı", "cuma akşam 8 buçukta sinema", "10 dk sonra ocağı kapat" gibi cümlelerden zamanı ayıklar.</summary>
public static partial class ReminderParser
{
    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private const string Suffix = @"('?\s?(de|da|te|ta|ye|ya|e|a))?";
    private const string Months = "ocak|subat|mart|nisan|mayis|haziran|temmuz|agustos|eylul|ekim|kasim|aralik";

    // Kalıplar Folding.Fold uygulanmış metinde aranır; harf sayısı aynı kaldığı için bulunan yer özgün metinde de geçerlidir.
    private const string WeekDays = "pazartesi|sali|carsamba|persembe|cumartesi|cuma|pazar";

    [GeneratedRegex(@"\b((her\s+)?(?<n>\d{1,3})\s*(?<unit>dakikada|dk'?da|saatte)\s+bir|(?<hour>her\s+saat(\s+basi)?))\b", Options)]
    private static partial Regex EveryFew();

    [GeneratedRegex(@"\b(her\s+hafta\s*(?<part>ici|sonu)|hafta\s*(?<part>ici|sonu)\s+her)(\s+gun)?\b", Options)]
    private static partial Regex EveryPart();

    [GeneratedRegex(@"\bher\s+(?<day>" + WeekDays + @")((\s*,\s*|\s+ve\s+|\s+)(?<day>" + WeekDays + @"))*(\s+gunu)?\b", Options)]
    private static partial Regex EveryWeekDay();

    [GeneratedRegex(@"\bher\s+ay(in)?\s+(?<d>\d{1,2})'?(si|i|u)?(n?d[ae])?\b", Options)]
    private static partial Regex EveryMonth();

    [GeneratedRegex(@"\bher\s+(yil|sene)\b", Options)]
    private static partial Regex EveryYear();

    [GeneratedRegex(@"\bher\s+(gun\b|(?=(sabah|ogle|oglen|ikindi|aksam|gece)\b))", Options)]
    private static partial Regex EveryDay();

    [GeneratedRegex(@"\b((?<half>yarim)\s+saat|(?<n>\d{1,4})\s*(?<unit>dakika|dk|saat|sa|gun|hafta))\s+(sonra|icinde)\b(\s+icin\b)?", Options)]
    private static partial Regex Relative();

    [GeneratedRegex(@"\b(?<day>bugun|yarin|obur\s+gun|ertesi\s+gun)\b", Options)]
    private static partial Regex NearDay();

    [GeneratedRegex(@"\b(?<next>haftaya\s+)?(?<day>" + WeekDays + @")(\s+gunu)?\b", Options)]
    private static partial Regex WeekDay();

    [GeneratedRegex(@"\b(?<d>\d{1,2})\s+(?<m>" + Months + @")('?(da|de|ta|te))?\b", Options)]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"\b(?<h>\d{1,2})[:.](?<m>[0-5]\d)" + Suffix + @"\b(?![.:]\d)", Options)]
    private static partial Regex Clock();

    [GeneratedRegex(@"\b(saat\s+(?<h>\d{1,2})(?<half>\s+bucuk)?" + Suffix + @"|(?<h>\d{1,2})(?<half>\s+bucuk)(ta|da)?|(?<h>\d{1,2})'?(de|da|te|ta))\b(?!\s*(dk|dakika|saat|kisi|tane|gun)\b)", Options)]
    private static partial Regex Hour();

    [GeneratedRegex(@"\b(?<part>sabah|oglen|ogle|ogleden\s+sonra|ikindi|aksam|gece)(\s+saat(?=\s+\d))?(leyin|a|e)?\b", Options)]
    private static partial Regex DayPart();

    [GeneratedRegex(@"\b(bana\s+)?(hatirlat(ma|ir\s+misin|sana)?|animsat)\b", Options)]
    private static partial Regex Ask();

    /// <summary>Cümle, arayüzün dilinde okunur.</summary>
    public static ParsedReminder? Parse(string text, DateTime now) => Texts.IsEnglish ? EnglishReminders.Parse(text, now) : ParseTurkish(text, now);

    private static ParsedReminder? ParseTurkish(string text, DateTime now)
    {
        var left = text.ToCharArray();
        var folded = Folding.Fold(text).Replace('’', '\'');

        // Bulunan parça hem aranan metinden hem etiketten silinir.
        Match Take(Regex pattern)
        {
            var match = pattern.Match(folded);
            if (!match.Success) return match;
            folded = folded[..match.Index] + new string(' ', match.Length) + folded[(match.Index + match.Length)..];
            Array.Fill(left, ' ', match.Index, match.Length);
            return match;
        }

        var asked = Take(Ask()).Success;
        if (Take(EveryFew()) is { Success: true } few)
        {
            var count = few.Groups["hour"].Success ? 1 : int.Parse(few.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (count == 0) return null;
            var minutes = few.Groups["hour"].Success || few.Groups["unit"].Value == "saatte" ? count * 60 : count;
            return new(now.AddMinutes(minutes), Label(left), true, new(RepeatKind.Minutes, minutes));
        }

        Repeat? repeat = null;
        var yearly = false;
        if (Take(EveryPart()) is { Success: true } half) repeat = half.Groups["part"].Value == "ici" ? Repeat.OnWorkDays : Repeat.OnWeekEnds;
        else if (Take(EveryWeekDay()) is { Success: true } named) repeat = Repeat.On(named.Groups["day"].Captures.Select(c => DayNamed(c.Value)));
        else if (Take(EveryMonth()) is { Success: true } monthly)
        {
            var number = int.Parse(monthly.Groups["d"].Value, CultureInfo.InvariantCulture);
            if (number is < 1 or > 31) return null;
            repeat = new(RepeatKind.Monthly, number);
        }
        else if (Take(EveryYear()).Success) yearly = true;
        else if (Take(EveryDay()).Success) repeat = Repeat.Daily;

        var relative = Take(Relative());
        if (relative.Success)
        {
            var n = relative.Groups["half"].Success ? 30 : int.Parse(relative.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (n == 0) return null;
            var when = relative.Groups["unit"].Value switch
            {
                "saat" or "sa" => now.AddHours(n),
                "gun" => now.AddDays(n),
                "hafta" => now.AddDays(7 * n),
                _ => now.AddMinutes(n),
            };
            return new(when, Label(left), true);
        }

        DateTime? day = null;
        if (Take(NearDay()) is { Success: true } near)
            day = now.Date.AddDays(near.Groups["day"].Value[0] switch { 'b' => 0, 'o' => 2, _ => 1 });
        else if (Take(MonthDay()) is { Success: true } date)
        {
            var month = Array.IndexOf(Months.Split('|'), date.Groups["m"].Value) + 1;
            day = NextDate(now, month, int.Parse(date.Groups["d"].Value, CultureInfo.InvariantCulture));
            if (day is null) return null;
        }
        else if (Take(WeekDay()) is { Success: true } week)
            day = NextWeekDay(now, DayNamed(week.Groups["day"].Value), week.Groups["next"].Success);

        if (yearly)
        {
            if (day is null) return null; // "Her yıl" tek başına bir gün söylemez.
            repeat = new(RepeatKind.Yearly, day.Value.Month * 100 + day.Value.Day);
        }

        var part = Take(DayPart()) is { Success: true } p ? p.Groups["part"].Value : null;
        var clock = Take(Clock());
        if (!clock.Success) clock = Take(Hour());
        (int, int, bool)? time = null;
        if (clock.Success)
        {
            var hour = int.Parse(clock.Groups["h"].Value, CultureInfo.InvariantCulture);
            var minute = clock.Groups["m"].Success ? int.Parse(clock.Groups["m"].Value, CultureInfo.InvariantCulture) : clock.Groups["half"].Success ? 30 : 0;
            // "03:00" ve "10:00" kesindir; "3'te" ve "3:30" günün hangi yarısı olduğunu söylemez.
            time = (hour, minute, clock.Groups["m"].Success && clock.Groups["h"].Length == 2);
        }

        return Compose(now, left, asked, day, part, time, repeat);
    }

    /// <summary>Ayın bugünden sonraki ilk günü. 29 Şubat gibi her yıl olmayan günler için birkaç yıl ileri bakılır.</summary>
    internal static DateTime? NextDate(DateTime now, int month, int number)
    {
        for (var year = now.Year; year <= now.Year + 8; year++)
        {
            if (number < 1 || number > DateTime.DaysInMonth(year, month)) continue;
            var candidate = new DateTime(year, month, number);
            if (candidate >= now.Date) return candidate;
        }

        return null;
    }

    internal static DateTime NextWeekDay(DateTime now, DayOfWeek day, bool inNextWeek)
    {
        var ahead = ((int)day - (int)now.DayOfWeek + 7) % 7;
        if (ahead == 0 || (inNextWeek && ahead < 7 - ((int)now.DayOfWeek + 6) % 7)) ahead += 7;
        return now.Date.AddDays(ahead);
    }

    /// <summary>İki dilin de bulduğu parçaları bir ana çevirir.</summary>
    /// <param name="part">Günün bölümü: sabah, ogle, oglen, ogleden sonra, ikindi, aksam ya da gece.</param>
    /// <param name="time">IsExact değilse saatin günün hangi yarısında olduğu bölümden ve şimdiki andan çıkarılır.</param>
    internal static ParsedReminder? Compose(DateTime now, char[] left, bool asked, DateTime? day, string? part, (int Hour, int Minute, bool IsExact)? time, Repeat? repeat)
    {
        if (time is null && day is null && part is null && repeat is null) return null;

        TimeSpan at;
        if (time is var (hour, minute, exact))
        {
            if (hour > 24) return null;
            hour %= 24;
            if (!exact && hour is > 0 and <= 12) hour = ChooseHalf(hour, minute, part, isToday: repeat is null && (day is null || day == now.Date), now);
            at = new(hour, minute, 0);
            if (part == "gece" && hour < 6 && day is not null) day = day.Value.AddDays(1); // "Cuma gece 1" cumayı cumartesiye bağlayan gecedir.
        }
        else
        {
            at = part switch
            {
                null or "sabah" => new(9, 0, 0),
                "oglen" or "ogle" => new(12, 0, 0),
                "ikindi" => new(16, 0, 0),
                "aksam" => new(19, 0, 0),
                "gece" => new(22, 0, 0),
                _ => new(14, 0, 0),
            };
        }

        if (repeat is not null)
            return new(repeat.Next(now.Date + at, now), Label(left), asked || time is not null, repeat);

        var result = (day ?? now.Date) + at;
        if (result <= now)
        {
            if (day is not null) return null; // Geçmiş bir an açıkça yazılmış; tahmin yürütmeyelim.
            result = result.AddDays(1);
        }

        return new(result, Label(left), asked || (day is not null && time is not null));
    }

    private static DayOfWeek DayNamed(string folded) => folded switch
    {
        "pazartesi" => DayOfWeek.Monday,
        "sali" => DayOfWeek.Tuesday,
        "carsamba" => DayOfWeek.Wednesday,
        "persembe" => DayOfWeek.Thursday,
        "cuma" => DayOfWeek.Friday,
        "cumartesi" => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday,
    };

    private static int ChooseHalf(int hour, int minute, string? part, bool isToday, DateTime now)
    {
        var morning = hour % 12;
        switch (part)
        {
            case "sabah": return morning;
            case "gece": return hour is 12 or < 6 ? morning : morning + 12;
            case not null: return part.StartsWith("ogle") && hour is 11 ? 11 : morning + 12;
        }

        if (isToday)
        {
            // Bugün için sıradaki uygun an: saat 14'te yazılan "3'te" 15:00'tir.
            foreach (var h in new[] { morning, morning + 12 })
                if (now.Date + new TimeSpan(h, minute, 0) > now && (h >= 7 || now.Hour < 5)) return h;
        }

        return hour is >= 7 and <= 11 ? morning : morning + 12;
    }

    internal static string Label(char[] left)
    {
        var text = Spaces().Replace(new string(left), " ").Trim(' ', ',', '.', '-', ':', ';');
        return text.Length == 0 ? T("Hatırlatma", "Reminder") : char.ToUpper(text[0], Texts.Culture) + text[1..];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Tekrarlayanlarda kural da yazılır: "Her gün 09:00".</summary>
    public static string Describe(DateTime when, Repeat? repeat, DateTime now) => repeat switch
    {
        null => Describe(when, now),
        { Kind: RepeatKind.Minutes } => repeat.Describe(),
        _ => $"{repeat.Describe()} {when.ToString("HH:mm", CultureInfo.InvariantCulture)}",
    };

    /// <summary>"Bugün 15:00", "Yarın 09:30", "Cuma 20:00", "3 Şubat 09:00".</summary>
    public static string Describe(DateTime when, DateTime now)
    {
        var days = (when.Date - now.Date).Days;
        var day = days switch
        {
            0 => T("Bugün", "Today"),
            1 => T("Yarın", "Tomorrow"),
            > 1 and < 7 => Texts.Culture.TextInfo.ToTitleCase(when.ToString("dddd", Texts.Culture)),
            _ => when.ToString("d MMMM", Texts.Culture),
        };
        return $"{day} {when.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }
}
