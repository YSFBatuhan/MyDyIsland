namespace MyDyIsland.Core;

public enum NoteMode { Note, Todo, Heading, Quote, Timer, Reminder, Search }

/// <param name="Aliases">Dil ne olursa olsun geçerli olan diğer yazımlar.</param>
public sealed record SlashCommand(NoteMode Mode, string Name, string Hint, string[] Aliases);

public static class SlashCommands
{
    public static IReadOnlyList<SlashCommand> All =>
    [
        new(NoteMode.Todo, T("Yapılacak", "To-do"), T("İşaretlenebilir görev ekler", "Adds a task you can check off"), ["todo", "yapilacak", "gorev", "task"]),
        new(NoteMode.Heading, T("Başlık", "Heading"), T("Günlük nota başlık atar", "Adds a heading to the daily note"), ["heading", "baslik"]),
        new(NoteMode.Quote, T("Alıntı", "Quote"), T("Alıntı olarak ekler", "Adds it as a quote"), ["quote", "alinti"]),
        new(NoteMode.Reminder, T("Hatırlat", "Remind"), T("Örnek: yarın 3'te toplantı", "Example: tomorrow at 3 meeting"), ["reminder", "hatirlat", "animsat"]),
        new(NoteMode.Search, T("Ara", "Search"), T("Uygulama açar, notlarında arar", "Opens apps and searches your notes"), ["search", "find", "ara", "bul", "ac"]),
        new(NoteMode.Timer, T("Zamanlayıcı", "Timer"), T("Örnek: 25 çay demle", "Example: 25 make tea"), ["timer", "zamanlayici", "sure"]),
    ];

    /// <summary>Metin "/" ile başlayan tek kelimeyse uyan komutları döndürür, değilse boş liste.</summary>
    public static IReadOnlyList<SlashCommand> Match(string text)
    {
        if (!text.StartsWith('/') || text.Any(char.IsWhiteSpace)) return [];
        var query = Folding.Fold(text[1..]);
        return All.Where(c => Folding.Fold(c.Name).StartsWith(query) || c.Aliases.Any(a => a.StartsWith(query))).ToList();
    }
}
