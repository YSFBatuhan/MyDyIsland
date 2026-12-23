using System.Globalization;

namespace MyDyIsland.Core;

/// <summary>Arayüzün dili. İki dil yan yana yazılır: T("Kaydedildi", "Saved").</summary>
public static class Texts
{
    public static bool IsEnglish { get; set; }

    /// <summary>Gün ve ay adları için.</summary>
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(IsEnglish ? "en-GB" : "tr-TR");

    public static string T(string turkish, string english) => IsEnglish ? english : turkish;

    /// <summary>"3 dosya" ya da "1 file", "3 files".</summary>
    public static string Files(int count) => T($"{count} dosya", count == 1 ? "1 file" : $"{count} files");
}
