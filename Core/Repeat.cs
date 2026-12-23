using System.Globalization;
using System.Numerics;

namespace MyDyIsland.Core;

public enum RepeatKind { Minutes, Weekly, Monthly, Yearly }

/// <summary>
/// Tekrar kuralı. Value, Minutes için dakika, Weekly için gün bitleri (pazar = 1, pazartesi = 2, ...),
/// Monthly için ayın günü, Yearly için ay * 100 + gündür.
/// </summary>
public sealed record Repeat(RepeatKind Kind, int Value)
{
    private const int EveryDay = 0b1111111, WorkDays = 0b0111110, WeekEnd = 0b1000001;

    public static readonly Repeat Daily = new(RepeatKind.Weekly, EveryDay), OnWorkDays = new(RepeatKind.Weekly, WorkDays), OnWeekEnds = new(RepeatKind.Weekly, WeekEnd);
    public static Repeat On(IEnumerable<DayOfWeek> days) => new(RepeatKind.Weekly, days.Aggregate(0, (bits, day) => bits | 1 << (int)day));

    /// <summary>Verilen andan sonraki ilk zaman. Kaçırılanlar birikmez.</summary>
    public DateTime Next(DateTime scheduled, DateTime now)
    {
        if (Kind == RepeatKind.Minutes)
        {
            var step = TimeSpan.FromMinutes(Math.Max(1, Value));
            return scheduled > now ? scheduled : scheduled + step * (Math.Floor((now - scheduled) / step) + 1);
        }

        // 29 Şubat en çok sekiz yılda bir gelir; bozuk bir kuralda arama yine de biter.
        for (var day = now.Date; day < now.Date.AddYears(9); day = day.AddDays(1))
            if (Matches(day) && day + scheduled.TimeOfDay > now) return day + scheduled.TimeOfDay;
        return DateTime.MaxValue;
    }

    private bool Matches(DateTime day) => Kind switch
    {
        RepeatKind.Weekly => (Value >> (int)day.DayOfWeek & 1) == 1,
        // Ayın 31'i, kısa aylarda son güne denk gelir.
        RepeatKind.Monthly => day.Day == Math.Min(Value, DateTime.DaysInMonth(day.Year, day.Month)),
        _ => day.Month * 100 + day.Day == Value,
    };

    public string Describe()
    {
        var culture = Texts.Culture;
        switch (Kind)
        {
            case RepeatKind.Minutes: return Value % 60 == 0 ? Value == 60 ? T("Saatte bir", "Every hour") : T($"{Value / 60} saatte bir", $"Every {Value / 60} hours")
                : T($"{Value} dakikada bir", Value == 1 ? "Every minute" : $"Every {Value} minutes");
            case RepeatKind.Monthly: return T($"Her ayın {Value}. günü", $"Monthly, day {Value}");
            case RepeatKind.Yearly: return T("Her yıl ", "Every ") + new DateTime(2000, Value / 100, Value % 100).ToString("d MMMM", culture);
        }

        if (Value == EveryDay) return T("Her gün", "Every day");
        if (Value == WorkDays) return T("Hafta içi", "Weekdays");
        if (Value == WeekEnd) return T("Hafta sonu", "Weekends");
        var names = Enumerable.Range(1, 7).Select(i => i % 7).Where(i => (Value >> i & 1) == 1)
            .Select(i => culture.TextInfo.ToTitleCase(BitOperations.PopCount((uint)Value) > 2 ? culture.DateTimeFormat.AbbreviatedDayNames[i] : culture.DateTimeFormat.DayNames[i]));
        return T("Her ", "Every ") + string.Join(", ", names);
    }
}
