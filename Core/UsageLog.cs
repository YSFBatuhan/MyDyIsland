using System.Globalization;

namespace MyDyIsland.Core;

/// <summary>
/// Hangi uygulamanın önde ne kadar durduğunu günlere bölerek toplar. Saymak için uyanmaz: yalnızca öndeki uygulama
/// değişince haberi olur, aradaki süreyi o zaman ekler.
/// </summary>
public sealed class UsageLog(Dictionary<string, Dictionary<string, double>> days)
{
    private const int KeptDays = 7;

    private string? _app;
    private DateTime _since;

    /// <summary>Gün ("2026-12-23") → uygulama → saniye. Dosyaya bu yazılır.</summary>
    public Dictionary<string, Dictionary<string, double>> Days { get; } = days;

    public string? Current => _app;

    /// <summary>Öne başka uygulama geçti. Kimse bilgisayar başında değilse app boştur.</summary>
    public void Switch(string? app, DateTime now)
    {
        Add(now);
        (_app, _since) = (app, now);
    }

    /// <summary>Şu ana kadarki süreyi işler; uygulama aynı kalır.</summary>
    public void Update(DateTime now)
    {
        Add(now);
        _since = now;
    }

    private void Add(DateTime now)
    {
        // Saat geri alındıysa o aralık sayılmaz.
        for (var from = _since; _app is not null && from < now;)
        {
            var midnight = from.Date.AddDays(1);
            var to = midnight < now ? midnight : now;
            var key = Key(from);
            if (!Days.TryGetValue(key, out var day)) Days[key] = day = [];
            day[_app] = day.GetValueOrDefault(_app) + (to - from).TotalSeconds;
            from = to;
        }

        var oldest = Key(now.AddDays(1 - KeptDays));
        foreach (var key in Days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) Days.Remove(key);
    }

    /// <summary>O günün uygulamaları, en uzun süre başta. Bir dakikadan kısa olanlar yazılmaz.</summary>
    public IReadOnlyList<(string App, TimeSpan Time)> Read(DateTime day) =>
        Days.TryGetValue(Key(day), out var apps)
            ? [.. apps.Where(a => a.Value >= 60).OrderByDescending(a => a.Value).Select(a => (a.Key, TimeSpan.FromSeconds(a.Value)))]
            : [];

    private static string Key(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>"45 dk", "2 sa", "1 sa 20 dk".</summary>
    public static string Describe(TimeSpan time)
    {
        var (hours, minutes) = ((int)time.TotalHours, time.Minutes);
        var small = $"{minutes} " + T("dk", "min");
        return hours == 0 ? small : $"{hours} " + T("sa", "h") + (minutes == 0 ? "" : " " + small);
    }
}
