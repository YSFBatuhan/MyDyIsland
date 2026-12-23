using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Akıllı hatırlatıcı. Sürekli kontrol etmez; adanın saati sıradaki hatırlatmaya kurulur.</summary>
public partial class IslandWindow
{
    private const int SnoozeMinutes = 10, ListedAgenda = 5;

    private Reminder? _alertReminder;
    private bool _reminderDeclined;

    /// <summary>Sıradaki hatırlatma ya da toplantı uyarısı.</summary>
    private (DateTime When, Action Fire)? NextAlarm(DateTime now)
    {
        var reminder = _settings.Reminders.MinBy(r => r.When);
        var meeting = NextMeeting(now);
        if (meeting is not null && (reminder is null || meeting.Start - MeetingNotice < reminder.When))
            return (meeting.Start - MeetingNotice, () => FireMeeting(meeting));
        return reminder is null ? null : (reminder.When, () => FireReminder(reminder));
    }

    /// <summary>Açık bir uyarının, seçim ekranının ya da klasör penceresinin üstüne çıkılmaz; hatırlatma onların bitmesini bekler.</summary>
    private bool CanInterrupt => _view is not (View.Alert or View.Setup or View.Calendar or View.Connect) && !_picking && !_dialogOpen && !_draggingOut;

    private void AddReminder(DateTime when, string text, Repeat? repeat = null)
    {
        _settings.Reminders.Add(new(when, text, repeat));
        _settings.Save();
        RefreshClock();
    }

    private void RemoveReminder(Reminder reminder)
    {
        _settings.Reminders.Remove(reminder);
        _settings.Save();
    }

    private void FireReminder(Reminder reminder)
    {
        _settings.Reminders.Remove(reminder);
        if (reminder.Repeat is { } repeat) _settings.Reminders.Add(reminder with { When = repeat.Next(reminder.When, DateTime.Now) });
        _settings.Save();
        // Ertelenirse yalnızca bu seferki ertelenir; tekrar kendi zamanında sürer.
        _alertReminder = reminder with { Repeat = null };
        AlertAction.Visibility = Visibility.Visible;
        // Bilgisayar kapalıyken geçen hatırlatmalarda asıl zamanı da görünsün.
        var late = DateTime.Now - reminder.When > TimeSpan.FromMinutes(2);
        AlertTitle.Text = late ? T("Kaçan hatırlatma · ", "Missed reminder · ") + ReminderParser.Describe(reminder.When, DateTime.Now) : T("Hatırlatma", "Reminder");
        AlertText.Text = reminder.Text;
        AlertAction.Content = T($"{SnoozeMinutes} dk sonra", $"In {SnoozeMinutes} min");
        ShowAlert();
    }

    /// <summary>Hatırlatma ekrandayken zamanlayıcı biterse hatırlatma kaybolmaz, ondan sonra yeniden çıkar.</summary>
    private void PostponeAlert()
    {
        if (_alertMeeting is { } meeting) _announced.Remove((meeting.Start, meeting.Title));
        _alertMeeting = null;
        if (_alertReminder is not { } waiting) return;
        _alertReminder = null;
        _settings.Reminders.Add(waiting);
        _settings.Save();
    }

    // ---- Yazarken ----

    /// <summary>Düz notta yalnızca açıkça zaman bildiren cümleler, /hatırlat ile her zaman ifadesi hatırlatma sayılır.</summary>
    private ParsedReminder? FindReminder()
    {
        if (_mode is not (NoteMode.Note or NoteMode.Todo or NoteMode.Reminder)) return null;
        var parsed = ReminderParser.Parse(NoteInput.Text, DateTime.Now);
        return parsed is { IsCertain: false } && _mode != NoteMode.Reminder ? null : parsed;
    }

    private ParsedReminder? WantedReminder() => _reminderDeclined && _mode != NoteMode.Reminder ? null : FindReminder();

    private void ShowReminderChip()
    {
        if (NoteInput.Text.Length == 0) (_reminderDeclined, _carrying) = (false, null);
        var found = FindReminder();
        ReminderChip.Visibility = found is null ? Visibility.Collapsed : Visibility.Visible;
        if (found is null) return;
        var on = !_reminderDeclined || _mode == NoteMode.Reminder;
        ReminderChipText.Text = on ? T("", "Reminder: ") + ReminderParser.Describe(found.When, found.Repeat, DateTime.Now) + T(" hatırlatılacak", "") : T("Hatırlatma kapalı", "Reminder off");
        ReminderChip.ToolTip = _mode == NoteMode.Reminder ? null : on ? T("Yalnızca not olsun istiyorsan tıkla", "Click to keep it as a note only") : T("Yeniden açmak için tıkla", "Click to turn it back on");
        ReminderChipText.Foreground = ReminderChipIcon.Stroke = (Brush)FindResource(on ? "Time" : "Muted");
    }

    private void OnReminderChipClick(object sender, RoutedEventArgs e)
    {
        if (_mode == NoteMode.Reminder) return;
        _reminderDeclined = !_reminderDeclined;
        ShowReminderChip();
    }

    // ---- Süre sekmesindeki liste ----

    /// <summary>Hatırlatmalar ve takvim etkinlikleri tek listede, zaman sırasıyla.</summary>
    private void ShowAgenda()
    {
        ReminderList.Children.Clear();
        var now = DateTime.Now;
        var rows = _settings.Reminders.Select(r => (r.When, Row: (Func<UIElement>)(() => ReminderRow(r, now))))
            .Concat(UpcomingMeetings(now).Select(m => (When: m.Start, Row: (Func<UIElement>)(() => MeetingRow(m, now)))))
            .OrderBy(r => r.When).ToList();
        foreach (var (_, row) in rows.Take(ListedAgenda)) ReminderList.Children.Add(row());
        if (rows.Count > ListedAgenda)
            ReminderList.Children.Add(new TextBlock { Text = T($"ve {rows.Count - ListedAgenda} tane daha", $"and {rows.Count - ListedAgenda} more"), FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 4, 0, 0) });
        ReminderList.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private DockPanel ReminderRow(Reminder reminder, DateTime now)
    {
        var remove = CloseButton(reminder.Repeat is null ? T("Hatırlatmayı sil", "Delete reminder") : T("Tekrarı tamamen sil", "Delete all repeats"));
        remove.Click += (_, _) =>
        {
            RemoveReminder(reminder);
            ShowAgenda();
            Resize();
        };
        return AgendaRow(ReminderParser.Describe(reminder.When, reminder.Repeat, now), "Time", reminder.Text, remove);
    }

    private DockPanel AgendaRow(string when, string brush, string text, UIElement? action, double whenWidth = 96)
    {
        var row = new DockPanel { MinHeight = 30 };
        if (action is not null)
        {
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }

        row.Children.Add(new TextBlock
        {
            Text = when, Foreground = (Brush)FindResource(brush), MinWidth = whenWidth, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private Button CloseButton(string name)
    {
        var button = new Button
        {
            Content = new Path { Style = (Style)FindResource("Icon"), Data = (Geometry)FindResource("IconClose"), Stroke = (Brush)FindResource("Muted"), Width = 12, Height = 12, Stretch = Stretch.Uniform },
            Background = Brushes.Transparent, Padding = new Thickness(7), Focusable = false, ToolTip = name,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        return button;
    }
}
