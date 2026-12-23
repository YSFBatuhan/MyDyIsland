using MyDyIsland.Core;
using Xunit;

public class NoticeTests
{
    [Theory]
    [InlineData(true, false, 50, true, 50, PowerNotice.PluggedIn)]
    [InlineData(true, true, 50, false, 50, PowerNotice.Unplugged)]
    [InlineData(true, false, 21, false, 20, PowerNotice.Low)]
    [InlineData(true, false, 20, false, 19, PowerNotice.None)]
    [InlineData(true, false, 11, false, 9, PowerNotice.Low)]
    [InlineData(true, true, 21, true, 20, PowerNotice.None)]
    [InlineData(false, true, 100, false, 100, PowerNotice.None)]
    public void Power(bool battery, bool wasPlugged, int before, bool plugged, int after, PowerNotice expected) =>
        Assert.Equal(expected, new PowerState(battery, plugged, after).ChangeFrom(new(battery, wasPlugged, before)));

    [Theory]
    [InlineData("Headphones", "AirPods Pro", true, "AirPods Pro")]
    [InlineData("Hoparlör", "Realtek(R) Audio", false, "Hoparlör")]
    [InlineData("Kulaklık", "Realtek High Definition Audio", true, "Kulaklık")]
    [InlineData("", "USB Cihazı", false, "USB Cihazı")]
    [InlineData("Kulaklık", "Çok ama çok uzun isimli bir kulaklık", true, "Çok ama çok uzun isimli b…")]
    public void Device_names(string kind, string adapter, bool headphones, string expected) =>
        Assert.Equal(expected, AudioDeviceName.Pick(kind, adapter, headphones));

    [Fact]
    public void Playhead_advances_only_while_playing_and_stops_at_end()
    {
        var t = DateTimeOffset.UnixEpoch;
        var playing = new Playhead(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(100), t, true);
        Assert.Equal(0.6, playing.Fraction(t.AddSeconds(10)), 6);
        Assert.Equal(1, playing.Fraction(t.AddHours(1)));
        Assert.Equal(0.5, (playing with { IsPlaying = false }).Fraction(t.AddSeconds(10)));
        Assert.Equal(0, new Playhead(default, default, t, true).Fraction(t.AddSeconds(5)));
    }
}
