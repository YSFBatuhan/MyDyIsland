using MyDyIsland.Core;
using Xunit;

namespace Tests;

public class DayTests
{
    private static readonly DateTime Noon = new(2026, 12, 23, 12, 0, 0);

    [Fact]
    public void AddsTimeOfTheAppInFront()
    {
        var log = new UsageLog([]);
        log.Switch("Oyun/GTA V", Noon);
        log.Switch("Tarayıcı/Chrome", Noon.AddMinutes(90));
        log.Switch("Oyun/GTA V", Noon.AddMinutes(100));
        log.Switch(null, Noon.AddMinutes(130));
        log.Switch("Tarayıcı/Chrome", Noon.AddMinutes(300)); // Aradaki boşluk kimseye yazılmaz.
        log.Update(Noon.AddMinutes(300.5));
        Assert.Equal([("Oyun/GTA V", TimeSpan.FromHours(2)), ("Tarayıcı/Chrome", TimeSpan.FromMinutes(10.5))], log.Read(Noon));
    }

    [Fact]
    public void SplitsAtMidnightAndForgetsOldDays()
    {
        var log = new UsageLog(new() { ["2026-12-10"] = new() { ["a"] = 500 }, ["2026-12-20"] = new() { ["a"] = 500 } });
        log.Switch("a", Noon.Date.AddHours(23));
        log.Switch(null, Noon.Date.AddHours(25));
        Assert.Equal(TimeSpan.FromHours(1), log.Read(Noon).Single().Time);
        Assert.Equal(TimeSpan.FromHours(1), log.Read(Noon.AddDays(1)).Single().Time);
        Assert.Equal(["2026-12-20", "2026-12-23", "2026-12-24"], log.Days.Keys.Order());
    }

    [Fact]
    public void ClockSetBackAddsNothing()
    {
        var log = new UsageLog([]);
        log.Switch("a", Noon);
        log.Switch("b", Noon.AddHours(-3));
        Assert.Empty(log.Read(Noon));
    }

    [Theory]
    [InlineData(45, "45 dk")]
    [InlineData(120, "2 sa")]
    [InlineData(80, "1 sa 20 dk")]
    public void DescribesTime(int minutes, string text) => Assert.Equal(text, UsageLog.Describe(TimeSpan.FromMinutes(minutes)));

    [Theory]
    [InlineData("Onaylanmamış 4821.crdownload", "fatura.pdf", true)]
    [InlineData("film.mp4.part", "film.mp4", true)]
    [InlineData("a1b2.tmp", "Onaylanmamış 4821.crdownload", false)]
    [InlineData("eski.pdf", "yeni.pdf", false)]
    public void KnowsWhenADownloadIsDone(string before, string after, bool done) => Assert.Equal(done, Downloads.IsFinished(before, after));

    [Fact]
    public void WritesSizes()
    {
        Assert.Equal("1 KB", Downloads.Size(12));
        Assert.Equal("12,4 MB", Downloads.Size(13_002_342));
        Assert.Equal("1,5 GB", Downloads.Size(1_610_612_736));
    }
}
