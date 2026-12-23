using MyDyIsland.Core;
using Xunit;

// Dil bütün program için tek bir anahtardır; İngilizce sınamalar diğerleriyle aynı anda koşarsa onları bozar.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Tests;

public sealed class EnglishTests : IDisposable
{
    // 7 Ekim 2026, Çarşamba 14:20
    private static readonly DateTime Now = new(2026, 10, 7, 14, 20, 0);

    public EnglishTests() => Texts.IsEnglish = true;
    public void Dispose() => Texts.IsEnglish = false;

    [Theory]
    [InlineData("tomorrow at 3 meeting", "2026-10-08 15:00", "Meeting")]
    [InlineData("tomorrow at 3pm call the bank", "2026-10-08 15:00", "Call the bank")]
    [InlineData("tomorrow 9am gym", "2026-10-08 09:00", "Gym")]
    [InlineData("tomorrow morning buy bread", "2026-10-08 09:00", "Buy bread")]
    [InlineData("tonight at 9 movie", "2026-10-07 21:00", "Movie")]
    [InlineData("tonight take out the trash", "2026-10-07 19:00", "Take out the trash")]
    [InlineData("this evening water plants", "2026-10-07 19:00", "Water plants")]
    [InlineData("remind me to stretch in 10 min", "2026-10-07 14:30", "Stretch")]
    [InlineData("in 2 hours laundry", "2026-10-07 16:20", "Laundry")]
    [InlineData("in an hour tea", "2026-10-07 15:20", "Tea")]
    [InlineData("in half an hour tea", "2026-10-07 14:50", "Tea")]
    [InlineData("on friday at 10:30 dentist", "2026-10-09 10:30", "Dentist")]
    [InlineData("next monday report", "2026-10-12 09:00", "Report")]
    [InlineData("october 12 at 5pm birthday party", "2026-10-12 17:00", "Birthday party")]
    [InlineData("12th of October birthday party", "2026-10-12 09:00", "Birthday party")]
    [InlineData("day after tomorrow at noon lunch", "2026-10-09 12:00", "Lunch")]
    [InlineData("at half past 4 pick up kids", "2026-10-07 16:30", "Pick up kids")]
    [InlineData("18:45 dinner", "2026-10-07 18:45", "Dinner")]
    [InlineData("friday at 9 in the evening concert", "2026-10-09 21:00", "Concert")]
    public void ReadsSentences(string text, string when, string label)
    {
        var found = ReminderParser.Parse(text, Now);
        Assert.NotNull(found);
        Assert.Equal(when, found.When.ToString("yyyy-MM-dd HH:mm"));
        Assert.Equal(label, found.Text);
        Assert.Null(found.Repeat);
    }

    [Theory]
    [InlineData("every monday at 9 report", "2026-10-12 09:00", "Every Monday 09:00")]
    [InlineData("every day at 8pm medicine", "2026-10-07 20:00", "Every day 20:00")]
    [InlineData("every morning vitamins", "2026-10-08 09:00", "Every day 09:00")]
    [InlineData("daily at 18:00 walk", "2026-10-07 18:00", "Every day 18:00")]
    [InlineData("every weekday 9am standup", "2026-10-08 09:00", "Weekdays 09:00")]
    [InlineData("every month on the 15th rent", "2026-10-15 09:00", "Monthly, day 15 09:00")]
    [InlineData("every 2 hours drink water", "2026-10-07 16:20", "Every 2 hours")]
    [InlineData("hourly stand up", "2026-10-07 15:20", "Every hour")]
    [InlineData("every year on march 5 anniversary", "2027-03-05 09:00", "Every 5 March 09:00")]
    public void ReadsRepeats(string text, string when, string described)
    {
        var found = ReminderParser.Parse(text, Now);
        Assert.NotNull(found);
        Assert.Equal(when, found.When.ToString("yyyy-MM-dd HH:mm"));
        Assert.StartsWith(described, ReminderParser.Describe(found.When, found.Repeat, Now));
    }

    [Theory]
    [InlineData("buy 3 apples")]
    [InlineData("the second chapter may be long")]
    [InlineData("I sat in the sun")]
    [InlineData("look at 3 people")]
    [InlineData("today at 9am breakfast")] // Geçmiş saat
    public void LeavesPlainNotesAlone(string text)
    {
        var found = ReminderParser.Parse(text, Now);
        Assert.True(found is null || !found.IsCertain, found?.ToString());
    }

    [Theory]
    [InlineData("25 make tea", 25 * 60, "make tea")]
    [InlineData("1 hour 30 min bake", 90 * 60, "bake")]
    [InlineData("90 sec plank", 90, "plank")]
    [InlineData("5 mins", 5 * 60, "")]
    [InlineData("10 minutes nap", 600, "nap")]
    public void ReadsDurations(string text, int seconds, string label)
    {
        Assert.True(DurationParser.TryParse(text, out var duration, out var found));
        Assert.Equal(seconds, duration.TotalSeconds);
        Assert.Equal(label, found, ignoreCase: true);
    }

    [Fact]
    public void CommandsKeepWorkingInBothLanguages()
    {
        Assert.Equal("Remind", SlashCommands.Match("/rem").Single().Name);
        Assert.Equal(NoteMode.Reminder, SlashCommands.Match("/hat").Single().Mode);
        Texts.IsEnglish = false;
        Assert.Equal("Hatırlat", SlashCommands.Match("/rem").Single().Name);
    }

    [Fact]
    public void CaptureFoldersAreLocalized()
    {
        Assert.Equal("Games/GTA V", CaptureFolders.Localize("Oyun/GTA V"));
        Assert.Equal("Desktop", CaptureFolders.Localize("Masaüstü"));
        Texts.IsEnglish = false;
        Assert.Equal("Oyun/GTA V", CaptureFolders.Localize("Oyun/GTA V"));
    }

    [Fact]
    public void GlassIsDarkEvenOnWhiteWallpaper()
    {
        var pixels = Enumerable.Repeat((byte)255, 16 * 9 * 4).ToArray();
        GlassMath.Frost(pixels, 16, 9, 3);
        Assert.All(pixels.Where((_, i) => i % 4 != 3), v => Assert.InRange(v, 40, 70));
    }
}
