using System.Globalization;
using System.Text;

namespace MyDyIsland.Core;

/// <summary>Obsidian'ın kullandığı moment.js tarih biçimini uygular (örn. "YYYY/MM-MMMM/DD").</summary>
public static class MomentFormat
{
    // Uzun olan önce: "MMMM", "MM"den önce eşleşmeli.
    private static readonly string[] Tokens =
    [
        "YYYY", "GGGG", "gggg", "MMMM", "DDDD", "dddd", "MMM", "DDD", "ddd",
        "YY", "MM", "DD", "Do", "dd", "WW", "ww", "HH", "hh", "mm", "ss",
        "Q", "M", "D", "d", "E", "W", "w", "H", "h", "m", "s", "A", "a",
    ];

    public static bool TryFormat(string format, DateTime date, CultureInfo culture, out string result)
    {
        var output = new StringBuilder();
        result = "";
        for (var i = 0; i < format.Length;)
        {
            if (format[i] == '[')
            {
                var end = format.IndexOf(']', i);
                if (end > i)
                {
                    output.Append(format, i + 1, end - i - 1);
                    i = end + 1;
                    continue;
                }
            }

            var token = Tokens.FirstOrDefault(t => string.CompareOrdinal(format, i, t, 0, t.Length) == 0);
            if (token is null)
            {
                output.Append(format[i++]);
                continue;
            }

            var value = Value(token, date, culture);
            if (value is null) return false;
            output.Append(value);
            i += token.Length;
        }

        result = output.ToString();
        return true;
    }

    private static string? Value(string token, DateTime d, CultureInfo c)
    {
        var inv = CultureInfo.InvariantCulture;
        string Pad(int n, int width) => n.ToString(inv).PadLeft(width, '0');
        int LocaleWeek() => c.Calendar.GetWeekOfYear(d, c.DateTimeFormat.CalendarWeekRule, c.DateTimeFormat.FirstDayOfWeek);
        return token switch
        {
            "YYYY" => Pad(d.Year, 4),
            "YY" => Pad(d.Year % 100, 2),
            "GGGG" => Pad(ISOWeek.GetYear(d), 4),
            "Q" => Pad((d.Month - 1) / 3 + 1, 1),
            "MMMM" => c.DateTimeFormat.GetMonthName(d.Month),
            "MMM" => c.DateTimeFormat.GetAbbreviatedMonthName(d.Month),
            "MM" => Pad(d.Month, 2),
            "M" => Pad(d.Month, 1),
            "DDDD" => Pad(d.DayOfYear, 3),
            "DDD" => Pad(d.DayOfYear, 1),
            "DD" => Pad(d.Day, 2),
            "D" => Pad(d.Day, 1),
            "dddd" => c.DateTimeFormat.GetDayName(d.DayOfWeek),
            "ddd" => c.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek),
            "dd" => c.DateTimeFormat.GetShortestDayName(d.DayOfWeek),
            "d" => Pad((int)d.DayOfWeek, 1),
            "E" => Pad(d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek, 1),
            "WW" => Pad(ISOWeek.GetWeekOfYear(d), 2),
            "W" => Pad(ISOWeek.GetWeekOfYear(d), 1),
            "ww" => Pad(LocaleWeek(), 2),
            "w" => Pad(LocaleWeek(), 1),
            "HH" => Pad(d.Hour, 2),
            "H" => Pad(d.Hour, 1),
            "hh" => Pad((d.Hour + 11) % 12 + 1, 2),
            "h" => Pad((d.Hour + 11) % 12 + 1, 1),
            "mm" => Pad(d.Minute, 2),
            "m" => Pad(d.Minute, 1),
            "ss" => Pad(d.Second, 2),
            "s" => Pad(d.Second, 1),
            "A" => d.Hour < 12 ? "AM" : "PM",
            "a" => d.Hour < 12 ? "am" : "pm",
            _ => null, // "Do" ve "gggg" dile göre değişiyor; yanlış dosya adı üretmektense desteklemiyoruz.
        };
    }
}
