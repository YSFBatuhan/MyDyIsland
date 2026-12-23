namespace MyDyIsland.Core;

public enum PowerNotice { None, PluggedIn, Unplugged, Low }

public readonly record struct PowerState(bool HasBattery, bool PluggedIn, int Percent)
{
    /// <summary>Windows güç haberini çok sık yollar; yalnızca kullanıcının bilmek isteyeceği değişimi seçer.</summary>
    public PowerNotice ChangeFrom(PowerState before)
    {
        if (!HasBattery || !before.HasBattery) return PowerNotice.None;
        if (PluggedIn != before.PluggedIn) return PluggedIn ? PowerNotice.PluggedIn : PowerNotice.Unplugged;
        var percent = Percent;
        bool Crossed(int limit) => before.Percent > limit && percent <= limit;
        return !PluggedIn && (Crossed(20) || Crossed(10)) ? PowerNotice.Low : PowerNotice.None;
    }
}

public static class AudioDeviceName
{
    /// <summary>
    /// Bluetooth kulaklıkta ürün adı ("AirPods Pro"), diğerlerinde kısa tür adı ("Hoparlör") gösterilir;
    /// "Realtek(R) Audio" gibi ses kartı adları kimseye bir şey anlatmaz.
    /// </summary>
    public static string Pick(string kind, string adapter, bool isHeadphones)
    {
        var soundCard = adapter.Contains("Audio", StringComparison.OrdinalIgnoreCase) || adapter.Contains("Realtek", StringComparison.OrdinalIgnoreCase);
        var name = isHeadphones && adapter.Length > 0 && !soundCard ? adapter : kind.Length > 0 ? kind : adapter;
        return Shorten(name, 26);
    }

    public static string Shorten(string text, int max) =>
        text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
}

/// <summary>Şarkının neresinde olduğumuz. Uygulamalar konumu arada bir bildirir, aradaki süreyi saatten hesaplarız.</summary>
public readonly record struct Playhead(TimeSpan Position, TimeSpan Duration, DateTimeOffset UpdatedAt, bool IsPlaying)
{
    public TimeSpan At(DateTimeOffset now)
    {
        var position = IsPlaying && now > UpdatedAt ? Position + (now - UpdatedAt) : Position;
        return position < TimeSpan.Zero ? TimeSpan.Zero : Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }

    public double Fraction(DateTimeOffset now) => Duration > TimeSpan.Zero ? At(now) / Duration : 0;
}
