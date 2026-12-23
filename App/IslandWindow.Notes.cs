using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MyDyIsland.Core;

namespace MyDyIsland;

public partial class IslandWindow
{
    private const int RecentCount = 4;
    private NoteMode _mode = NoteMode.Note;
    private IReadOnlyList<Row> _rows = [];
    private int _selectedRow;

    /// <summary>Kutunun altında ok tuşlarıyla gezilen satır: komut ya da arama sonucu.</summary>
    private sealed record Row(string Title, string Hint, Action Choose, Func<ImageSource?>? Icon = null);

    private DailyNotes Notes => new(_settings.NotesFolder!, CultureInfo.CurrentCulture);

    private void PrepareNote()
    {
        ShowUnfinished();
        SetMode(_mode);
        ShowRecent();
    }

    private void SetMode(NoteMode mode)
    {
        _mode = mode;
        ModeChip.Visibility = mode == NoteMode.Note ? Visibility.Collapsed : Visibility.Visible;
        ModeText.Text = SlashCommands.All.FirstOrDefault(c => c.Mode == mode)?.Name ?? "";
        ModeText.Foreground = (Brush)FindResource(mode == NoteMode.Timer ? "Time" : "Note");
        NotePlaceholder.Text = mode switch
        {
            NoteMode.Note => T("Yaz, Enter'a bas", "Type and press Enter"),
            NoteMode.Timer => T("25 çay demle", "25 make tea"),
            NoteMode.Reminder => T("yarın 3'te toplantı", "tomorrow at 3 meeting"),
            NoteMode.Search => T("Uygulama ya da not adı", "App or note name"),
            _ => "",
        };
        SearchButton.Visibility = mode == NoteMode.Note ? Visibility.Visible : Visibility.Collapsed;
        SetStatus(mode == NoteMode.Search ? T("Enter açar, yukarı ve aşağı oklarla seçilir", "Enter opens, up and down arrows select") : T("Enter kaydeder, Shift+Enter alt satıra geçer, / komutları açar", "Enter saves, Shift+Enter adds a line, / opens commands"), isError: false);
        ShowRows([]);
    }

    private void SetStatus(string text, bool isError)
    {
        NoteStatus.Text = text;
        NoteStatus.Foreground = (Brush)FindResource(isError ? "Error" : "Muted");
    }

    private void OnNoteTextChanged(object sender, TextChangedEventArgs e)
    {
        NotePlaceholder.Visibility = NoteInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_mode == NoteMode.Search) SearchSoon();
        else ShowRows(_mode == NoteMode.Note
            ? SlashCommands.Match(NoteInput.Text).Select(c => new Row(c.Name, c.Hint, () => ChooseCommand(c))).ToList() : []);
        ShowReminderChip();
        if (_view == View.Note) Resize();
    }

    private void OnNoteKeyDown(object sender, KeyEventArgs e)
    {
        if (_rows.Count > 0)
        {
            switch (e.Key)
            {
                case Key.Down or Key.Up:
                    _selectedRow = (_selectedRow + (e.Key == Key.Down ? 1 : _rows.Count - 1)) % _rows.Count;
                    DrawRows();
                    e.Handled = true;
                    return;
                case Key.Enter or Key.Tab:
                    _rows[_selectedRow].Choose();
                    e.Handled = true;
                    return;
            }
        }

        if (e.Key == Key.Back && NoteInput.Text.Length == 0 && _mode != NoteMode.Note)
        {
            _carrying = null;
            SetMode(NoteMode.Note);
            Resize();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (Keyboard.Modifiers == ModifierKeys.Shift && _mode is not (NoteMode.Timer or NoteMode.Heading or NoteMode.Reminder or NoteMode.Search))
            {
                NoteInput.SelectedText = "\n";
                NoteInput.CaretIndex = NoteInput.SelectionStart + 1;
                NoteInput.SelectionLength = 0;
            }
            else SubmitNote();
        }
    }

    private void ChooseCommand(SlashCommand command)
    {
        SetMode(command.Mode);
        NoteInput.Clear();
        NoteInput.Focus();
    }

    private void SubmitNote()
    {
        var text = NoteInput.Text.Trim();
        if (text.Length == 0) return;

        if (_mode == NoteMode.Search)
        {
            Shake(); // Sonuç varken Enter zaten satırı açar.
            return;
        }

        var reminder = WantedReminder();
        if (_mode == NoteMode.Reminder && reminder is null)
        {
            SetStatus(T("Zamanı anlayamadım. \"yarın 3'te toplantı\" ya da \"10 dk sonra çay\" gibi yaz.", "I could not find a time. Try \"tomorrow at 3 meeting\" or \"in 10 min tea\"."), isError: true);
            Resize();
            Shake();
            return;
        }

        if (_mode == NoteMode.Timer)
        {
            if (!DurationParser.TryParse(text, out var duration, out var label))
            {
                SetStatus(TimerError.Text, isError: true);
                Resize();
                Shake();
                return;
            }

            NoteInput.Clear();
            SetMode(NoteMode.Note);
            StartTimer(duration, label, PomodoroPhase.None);
            Collapse(returnFocus: true);
            return;
        }

        try
        {
            var kind = _mode switch
            {
                NoteMode.Todo or NoteMode.Reminder => NoteKind.Todo,
                NoteMode.Heading => NoteKind.Heading,
                NoteMode.Quote => NoteKind.Quote,
                _ => NoteKind.Note,
            };
            Notes.Append(kind, text, DateTime.Now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Yazılan metin kutuda kalır, kaybolmaz.
            SetStatus(T($"Kaydedilemedi, yazdığın burada duruyor. {e.Message}", $"Could not save, your text is still here. {e.Message}"), isError: true);
            Resize();
            Shake();
            return;
        }

        // Yazı, ada küçülürken gözden kaybolur; kutu ancak ondan sonra boşaltılır.
        Collapse(returnFocus: true);
        if (reminder is not null) AddReminder(reminder.When, reminder.Text, reminder.Repeat);
        FinishCarrying();
        var saved = reminder is null ? T("Kaydedildi", "Saved") : T("Hatırlatacağım: ", "Reminder: ") + ReminderParser.Describe(reminder.When, reminder.Repeat, DateTime.Now);
        ShowPeek(new("saved", "IconCheck", "Done", saved, reminder is null ? 2.5 : 3.5));
        NoteInput.Clear();
        SetMode(NoteMode.Note);
    }

    private void ShowRows(IReadOnlyList<Row> rows)
    {
        _rows = rows;
        _selectedRow = 0;
        DrawRows();
    }

    private void DrawRows()
    {
        CommandList.Children.Clear();
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var line = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            line.Inlines.Add(new System.Windows.Documents.Run(row.Title) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run("   " + row.Hint) { Foreground = (Brush)FindResource("Muted") });
            var content = new DockPanel();
            if (row.Icon is not null)
                content.Children.Add(new Image { Source = row.Icon(), Width = 20, Height = 20, Margin = new Thickness(0, 0, 10, 0) });
            content.Children.Add(line);
            var button = new Button
            {
                Content = content,
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = i == _selectedRow ? (Brush)FindResource("SurfaceHover") : Brushes.Transparent,
            };
            button.Click += (_, _) => row.Choose();
            CommandList.Children.Add(button);
        }

        CommandList.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UnfinishedList.Visibility = _rows.Count > 0 || _mode != NoteMode.Note || UnfinishedList.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentList.Visibility = _rows.Count > 0 || _mode == NoteMode.Search || RecentList.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowRecent()
    {
        RecentList.Children.Clear();
        IReadOnlyList<NoteEntry> entries = [];
        try
        {
            entries = Notes.ReadRecent(DateTime.Now, RecentCount);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(T("Bugünün notu okunamadı. ", "Today's note could not be read. ") + e.Message, isError: true);
        }

        foreach (var entry in entries)
        {
            var text = new TextBlock
            {
                Text = entry.Text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextDecorations = entry.IsDone ? TextDecorations.Strikethrough : null,
                Foreground = (Brush)FindResource(entry.IsTask && !entry.IsDone ? "Ink" : "Muted"),
            };
            if (!entry.IsTask)
            {
                text.Margin = new Thickness(26, 4, 0, 4);
                RecentList.Children.Add(text);
                continue;
            }

            var box = new CheckBox { Content = text, IsChecked = entry.IsDone, Margin = new Thickness(0, 4, 0, 4) };
            box.Click += (_, _) => ToggleTask(entry);
            RecentList.Children.Add(box);
        }

        RecentList.Visibility = entries.Count > 0 && _mode != NoteMode.Search ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleTask(NoteEntry entry)
    {
        try
        {
            DailyNotes.ToggleTask(entry);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(T("Görev güncellenemedi. ", "The task could not be updated. ") + e.Message, isError: true);
        }

        // Dosya bu arada başka yerde değiştiyse de listede gerçek hâli görünür.
        ShowRecent();
        ShowUnfinished();
        DrawRows();
        Resize();
        NoteInput.Focus();
    }
}
