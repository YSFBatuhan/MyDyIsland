using MyDyIsland.Core;
using Xunit;

namespace Tests;

public class PhoneTests
{
    [Fact]
    public void PrefersCableOverWireless()
    {
        var devices = Adb.ReadDevices("* daemon started successfully\r\nList of devices attached\r\n192.168.1.7:41233\tdevice\r\nR58T123ABC\tdevice\r\n\r\n");
        Assert.Equal(2, devices.Count);
        Assert.Equal("R58T123ABC", Adb.Choose(devices)!.Serial);
    }

    [Fact]
    public void WaitsForConsentButUsesReadyPhoneFirst()
    {
        Assert.Equal(AdbState.WaitingForConsent, Adb.Choose(Adb.ReadDevices("List of devices attached\nR58T123ABC\tunauthorized\n"))!.State);
        var both = Adb.ReadDevices("List of devices attached\nR58T123ABC\tunauthorized\nadb-R58T123ABC-x1 (2)._adb-tls-connect._tcp\tdevice\n");
        Assert.True(Adb.Choose(both)!.IsWireless);
        Assert.Null(Adb.Choose(Adb.ReadDevices("List of devices attached\n\n")));
    }

    [Fact]
    public void ReadsPhonesOnTheNetwork()
    {
        var found = Adb.ReadServices("List of discovered mdns services\r\nada-1f2e\t_adb-tls-pairing._tcp\t192.168.1.7:37099\r\nadb-R58T-x1\t_adb-tls-connect._tcp\t192.168.1.7:41233\r\neski\t_adb._tcp\t192.168.1.9:5555\r\n");
        Assert.Equal([("ada-1f2e", true, "192.168.1.7:37099"), ("adb-R58T-x1", false, "192.168.1.7:41233")], found);
    }

    [Fact]
    public void OverrideSizeWins()
    {
        Assert.Equal((1080, 2408), Adb.ReadScreenSize("Physical size: 1080x2408\n"));
        Assert.Equal((720, 1600), Adb.ReadScreenSize("Physical size: 1080x2408\nOverride size: 720x1600\n"));
        Assert.Null(Adb.ReadScreenSize("error: device offline"));
    }

    [Theory]
    [InlineData(1920, 940, 421, 940)]
    [InlineData(300, 940, 300, 668)]
    [InlineData(5000, 5000, 1080, 2408)]
    public void FitsWithoutDistortion(int width, int height, int w, int h) => Assert.Equal((w, h), Adb.Fit((1080, 2408), width, height));

    [Theory]
    [InlineData(30, 215, 96)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 214, 10)]
    public void BrightColoursGetDarkerForLightTheme(byte r, byte g, byte b)
    {
        var (nr, ng, nb) = Tones.ForLight(r, g, b);
        Assert.True(nr <= r && ng < g && nb <= b);
        Assert.True(0.2126 * nr + 0.7152 * ng + 0.0722 * nb < 125);
    }

    [Fact]
    public void LightGlassStaysLightOnBlackWallpaper()
    {
        var pixels = new byte[16 * 9 * 4];
        GlassMath.Frost(pixels, 16, 9, 3, light: true);
        Assert.All(pixels, v => Assert.InRange(v, 200, 255));
    }

    [Fact]
    public void ReadsAppsOfThePhone()
    {
        var found = Adb.ReadApps("[server] INFO: Device: [samsung] samsung SM-A235F (Android 14)\r\n[server] INFO: List of apps:\r\n * Ayarlar                        com.android.settings\r\n - WhatsApp                       com.whatsapp\r\n - Google Play Müzik ve Podcastler Uygulaması\r\n                                  com.google.android.apps.podcasts\r\n - Türk Telekom                   com.tt.online\r\n");
        Assert.Equal(4, found.Count);
        Assert.Contains(new("Ayarlar", "com.android.settings"), found);
        Assert.Contains(new("Türk Telekom", "com.tt.online"), found);
        Assert.Contains(new("Google Play Müzik ve Podcastler Uygulaması", "com.google.android.apps.podcasts"), found);
        Assert.Empty(Adb.ReadApps("ERROR: Could not find any ADB device"));
    }

    [Fact]
    public void ReadsTheNumberOfTheSeparateScreen()
    {
        Assert.Equal(3, Adb.ReadNewDisplay("[server] INFO: New display: 1080x2408/450 (id=3)"));
        Assert.Null(Adb.ReadNewDisplay("INFO: Texture: 720x1600"));
    }
}
