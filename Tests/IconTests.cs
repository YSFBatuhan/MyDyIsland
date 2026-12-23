using MyDyIsland.Core;
using Xunit;

public sealed class IconTests
{
    private const int Size = 64;

    private static byte[] Draw(Func<int, int, bool> filled)
    {
        var pixels = new byte[Size * Size * 4];
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            if (filled(x, y)) pixels[(y * Size + x) * 4 + 3] = 255;
        return pixels;
    }

    [Fact]
    public void Transparent_margin_is_trimmed()
    {
        var pixels = Draw((x, y) => x is >= 16 and < 48 && y is >= 20 and < 52);
        Assert.Equal(new PixelRect(16, 20, 32, 32), IconMath.ContentSquare(pixels, Size, Size));
    }

    [Fact]
    public void Wide_icon_stays_square_and_centered()
    {
        var pixels = Draw((x, y) => x is >= 12 and < 52 && y is >= 22 and < 42);
        Assert.Equal(new PixelRect(12, 12, 40, 40), IconMath.ContentSquare(pixels, Size, Size));
    }

    [Fact]
    public void Square_never_leaves_the_image()
    {
        var pixels = Draw((x, y) => y < 4);
        Assert.Equal(new PixelRect(0, 0, 64, 64), IconMath.ContentSquare(pixels, Size, Size));
    }

    [Fact]
    public void Empty_icon_is_rejected() => Assert.Null(IconMath.ContentSquare(Draw((_, _) => false), Size, Size));

    [Fact]
    public void Only_full_squares_get_rounded_corners()
    {
        var whole = new PixelRect(0, 0, Size, Size);
        Assert.True(IconMath.IsFullSquare(Draw((_, _) => true), Size, whole));
        Assert.False(IconMath.IsFullSquare(Draw((x, y) => Math.Pow(x - 31.5, 2) + Math.Pow(y - 31.5, 2) < 32 * 32), Size, whole));
    }
}
