namespace MyDyIsland.Core;

public static class Folding
{
    /// <summary>Büyük-küçük harf ve Türkçe harf farkını siler; "baslik" ile "BAŞLIK" aynı sayılır. Uzunluk değişmez.</summary>
    public static string Fold(string s) => string.Create(s.Length, s, static (output, input) =>
    {
        for (var i = 0; i < input.Length; i++)
        {
            output[i] = input[i] switch
            {
                'ı' or 'I' or 'İ' => 'i',
                'ş' or 'Ş' => 's',
                'ğ' or 'Ğ' => 'g',
                'ü' or 'Ü' or 'û' => 'u',
                'ö' or 'Ö' => 'o',
                'ç' or 'Ç' => 'c',
                'â' or 'Â' => 'a',
                var other => char.ToLowerInvariant(other),
            };
        }
    });
}
