using System.Globalization;
using System.Text.RegularExpressions;

namespace MyDyIsland.Core;

/// <summary>
/// Geri sayım. Saniye saymaz, bitiş anını tutar; bu yüzden ekran donsa ya da bilgisayar uyusa bile kalan süre doğrudur.
/// </summary>
public sealed class Countdown
{
    private DateTime _endsAt;
    private TimeSpan _pausedRemaining;

    public string Label { get; private set; } = "";
    public TimeSpan Duration { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsRunning => IsActive && !IsPaused;

    public void Start(TimeSpan duration, string label, DateTime utcNow)
    {
        (Duration, Label, IsActive, IsPaused) = (duration, label, true, false);
        _endsAt = utcNow + duration;
    }

    public TimeSpan Remaining(DateTime utcNow)
    {
        if (!IsActive) return TimeSpan.Zero;
        var left = IsPaused ? _pausedRemaining : _endsAt - utcNow;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    public void TogglePause(DateTime utcNow)
    {
        if (!IsActive) return;
        if (IsPaused) _endsAt = utcNow + _pausedRemaining;
        else _pausedRemaining = Remaining(utcNow);
        IsPaused = !IsPaused;
    }

    public void Stop() => IsActive = IsPaused = false;

    public static string Format(TimeSpan remaining)
    {
        var s = (long)Math.Ceiling(remaining.TotalSeconds);
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }
}

public static partial class DurationParser
{
    [GeneratedRegex(@"^\s*(?<n>\d{1,5}([.,]\d{1,2})?)\s*(?<unit>saat|sa|saniye|sn|dakika|dk|hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)?(?=\s|\d|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Part();

    /// <summary>"25", "25 çay", "1 saat 30 dk toplantı", "90sn", "1 hour 30 min" gibi yazımları süre ve etikete ayırır. Birim yoksa dakikadır.</summary>
    public static bool TryParse(string input, out TimeSpan duration, out string label)
    {
        double seconds = 0;
        var rest = input;
        for (var first = true; ; first = false)
        {
            var match = Part().Match(rest);
            // Birimsiz sayı yalnızca başta süre sayılır: "25 3 soru çöz" etiketi "3 soru çöz" olur.
            if (!match.Success || (!first && !match.Groups["unit"].Success)) break;
            var n = double.Parse(match.Groups["n"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            seconds += n * match.Groups["unit"].Value.ToLowerInvariant() switch
            {
                "saat" or "sa" or "h" or "hour" or "hours" or "hr" or "hrs" => 3600,
                "saniye" or "sn" or "s" or "second" or "seconds" or "sec" or "secs" => 1,
                _ => 60,
            };
            rest = rest[match.Length..];
            if (!match.Groups["unit"].Success) break;
        }

        label = rest.Trim();
        duration = TimeSpan.FromSeconds(Math.Min(seconds, 86400));
        return seconds is >= 1 and <= 86400;
    }
}
