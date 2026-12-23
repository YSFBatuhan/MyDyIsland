using MyDyIsland.Core;
using Xunit;

public sealed class FolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ada").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Grand Theft Auto V\GTA5.exe", "Grand Theft Auto V", "Grand Theft Auto V", false, "Oyun/GTA V")]
    [InlineData(@"C:\Program Files\Rockstar Games\Grand Theft Auto V Enhanced\GTA5_Enhanced.exe", null, "", false, "Oyun/GTA V Enhanced")]
    [InlineData(@"C:\Program Files\Rockstar Games\Launcher\Launcher.exe", "Rockstar Games Launcher", "", false, "Uygulama/Rockstar Games Launcher")]
    [InlineData(@"C:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", "x", "VALORANT", false, "Oyun/VALORANT")]
    [InlineData(@"C:\Program Files\Epic Games\Launcher\Portal\EpicGamesLauncher.exe", "EpicGamesLauncher", "", false, "Uygulama/EpicGamesLauncher")]
    [InlineData(@"C:\Java\bin\javaw.exe", "OpenJDK Platform binary", "Minecraft 1.21.4 - Singleplayer", false, "Oyun/Minecraft")]
    [InlineData(@"E:\Oyunlar\W3\witcher3.exe", null, "The Witcher® 3 (64-bit)", true, "Oyun/The Witcher 3")]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "Google Chrome", "GTA - YouTube", true, "Tarayıcı/Chrome")]
    [InlineData(@"C:\Windows\explorer.exe", "Windows Explorer", "Program Manager", false, "Masaüstü")]
    [InlineData(@"C:\Windows\System32\ApplicationFrameHost.exe", "Application Frame Host", "tatil.jpg - Fotoğraflar", false, "Uygulama/Fotoğraflar")]
    [InlineData(@"C:\Araclar\deneme.exe", " ", "Belge", false, "Uygulama/deneme")]
    public void Folder_follows_the_program(string path, string? description, string title, bool isGame, string expected) =>
        Assert.Equal(expected, CaptureFolders.Suggest(path, description, title, isGame));

    [Theory]
    [InlineData(" Oyun / GTA ", "Oyun/GTA")]
    [InlineData(@"..\..\Windows", "Windows")]
    [InlineData(@"C:\Oyun", "C/Oyun")]
    [InlineData("Half-Life: Alyx?", "Half-Life Alyx")]
    [InlineData("con", "_con")]
    [InlineData("a/b/c/d/e", "a/b/c/d")]
    [InlineData(" /.. ", "")]
    public void Typed_folder_stays_inside(string typed, string expected) => Assert.Equal(expected, CaptureFolders.Clean(typed));

    [Fact]
    public void Moving_never_overwrites()
    {
        var gta = CaptureFolders.PathIn(_root, "Oyun/GTA");
        Directory.CreateDirectory(gta);
        File.WriteAllText(Path.Combine(gta, "a.mp4"), "eski");
        File.WriteAllText(Path.Combine(_root, "a.mp4"), "yeni");
        var moved = CaptureFolders.Move(Path.Combine(_root, "a.mp4"), gta);
        Assert.Equal(("a 2.mp4", "yeni", "eski"), (Path.GetFileName(moved), File.ReadAllText(moved), File.ReadAllText(Path.Combine(gta, "a.mp4"))));
        Assert.Equal(moved, CaptureFolders.Move(moved, gta));
        Assert.Equal(["Oyun", "Oyun/GTA"], CaptureFolders.Existing([_root, _root + "yok"]).Order());
    }
}
