using System.Globalization;
using MyDyIsland.Core;
using Xunit;

public sealed class CaptureTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 23, 14, 5, 0);
    private readonly string _vault = Directory.CreateTempSubdirectory("ada").FullName;
    public void Dispose() => Directory.Delete(_vault, true);

    [Theory]
    [InlineData(null, "")]
    [InlineData("/", "")]
    [InlineData("Ekler/Resim", "Ekler/Resim")]
    [InlineData("./", "Günlük")]
    [InlineData("./ekler", "Günlük/ekler")]
    [InlineData("../disari", "disari")]
    [InlineData("a/../../disari", "")]
    public void Attachments_follow_obsidian_setting(string? setting, string expected)
    {
        Directory.CreateDirectory(Path.Combine(_vault, ".obsidian"));
        File.WriteAllText(Path.Combine(_vault, ".obsidian", "daily-notes.json"), """{"folder":"Günlük"}""");
        if (setting is not null) File.WriteAllText(Path.Combine(_vault, ".obsidian", "app.json"), $$"""{"attachmentFolderPath":"{{setting}}"}""");
        var notes = new DailyNotes(_vault, new CultureInfo("tr-TR"));
        var path = notes.AttachmentPath("a.png", Now);
        Assert.Equal(Path.GetFullPath(Path.Combine(_vault, expected, "a.png")), path);
        File.WriteAllText(path, "");
        Assert.Equal("a 2.png", Path.GetFileName(notes.AttachmentPath("a.png", Now)));
    }

    [Fact]
    public void Selection_is_clamped_and_made_even_for_video()
    {
        Assert.Equal(new PixelRect(0, 10, 101, 90), PixelRect.Between(101, 100, -20, 10, 1920, 1080));
        Assert.Equal(new PixelRect(0, 10, 100, 90), new PixelRect(0, 10, 101, 90).ForVideo(1920, 1080));
        Assert.Equal(new PixelRect(1856, 1016, 64, 64), new PixelRect(1915, 1075, 5, 5).ForVideo(1920, 1080));
        Assert.Equal(new PixelRect(0, 0, 1366, 766), new PixelRect(0, 0, 1366, 767).ForVideo(1366, 767));
    }

    [Fact]
    public void Video_settings_stay_in_encoder_limits()
    {
        Assert.Equal(new VideoSettings(1920, 1080, 7_464_960), VideoSettings.For(1920, 1080, 30));
        var wide = VideoSettings.For(5120, 1440, 30);
        Assert.Equal((4096u, 1152u), (wide.Width, wide.Height));
    }
}
