using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Mikrofon düğmesi, ekran paylaşırken gizlenme ve yarım kalan işler.</summary>
public partial class IslandWindow
{
    private const int UnfinishedDays = 7, ListedUnfinished = 3;

    private readonly MicSwitch _mic = new();
    private NoteEntry? _carrying;

    private void PrepareTools()
    {
        _mic.Changed += OnMicChanged;
        _phoneTimeout.Tick += (_, _) => EndPhone();
        _calendarRefresh.Tick += async (_, _) => await RefreshCalendarAsync();
    }

    // ---- Mikrofon ----

    private void OnMicClick(object sender, RoutedEventArgs e) => ToggleMicrophone();

    private void ToggleMicrophone()
    {
        if (_mic.Toggle())
        {
            // Tam ekran oyunda ada görünmez; durum sesle anlaşılsın.
            if (!IsVisible) (_mic.IsMuted ? SystemSounds.Hand : SystemSounds.Asterisk).Play();
            return;
        }

        if (IsOpen) Shake();
        else ShowPeek(new("mic", "IconMicOff", "Error", T("Mikrofon bulunamadı", "No microphone found"), 2.5));
    }

    private void OnMicChanged()
    {
        MicIcon.Data = (Geometry)FindResource(_mic.IsMuted ? "IconMicOff" : "IconMic");
        MicIcon.Stroke = (Brush)FindResource(_mic.IsMuted ? "Record" : "Ink");
        ShowPeek(_mic.IsMuted ? new("mic", "IconMicOff", "Error", T("Mikrofon kapalı", "Microphone off"), 2) : new("mic", "IconMic", "Done", T("Mikrofon açık", "Microphone on"), 2));
        RefreshClock();
        Resize();
    }

    // ---- Gizlenme ----

    /// <summary>Adayı ekran paylaşımından ve kayıtlardan çıkarır: kendi kaydımızda her zaman, diğerlerinde ayar açıksa.</summary>
    private void ApplyHiding()
    {
        var supported = Native.ExcludeFromCapture(_handle, _settings.HideFromSharing || _picking || Recording);
        HideStatus.Visibility = _settings.HideFromSharing && !supported ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHideClick(object sender, RoutedEventArgs e)
    {
        _settings.HideFromSharing = HideBox.IsChecked == true;
        _settings.Save();
        ApplyHiding();
        Resize();
    }

    // ---- Yarım kalan işler ----

    private void ShowUnfinished()
    {
        UnfinishedList.Children.Clear();
        IReadOnlyList<(DateTime Day, NoteEntry Task)> tasks = [];
        try
        {
            tasks = Notes.ReadUnfinished(DateTime.Now, UnfinishedDays);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Eski notlar okunamasa da bugünün notu kullanılabilir.
        }

        if (tasks.Count == 0) return;
        var title = tasks.Count > ListedUnfinished ? T($"Yarım kalanlar ({tasks.Count})", $"Unfinished ({tasks.Count})") : T("Yarım kalanlar", "Unfinished");
        UnfinishedList.Children.Add(new TextBlock { Text = title, FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 0, 0, 4) });
        foreach (var (day, task) in tasks.Take(ListedUnfinished)) UnfinishedList.Children.Add(UnfinishedRow(day, task));
    }

    private DockPanel UnfinishedRow(DateTime day, NoteEntry task)
    {
        Button Action(object content, string hint, Action run)
        {
            var button = new Button { Content = content, ToolTip = hint, Focusable = false, Background = Brushes.Transparent, Padding = new Thickness(8, 4, 8, 4) };
            System.Windows.Automation.AutomationProperties.SetName(button, hint);
            button.Click += (_, _) => run();
            DockPanel.SetDock(button, Dock.Right);
            return button;
        }

        var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        text.Inlines.Add(new System.Windows.Documents.Run(task.Text));
        var days = (DateTime.Now.Date - day).Days;
        text.Inlines.Add(new System.Windows.Documents.Run(days == 1 ? T("   dün", "   yesterday") : T($"   {days} gün önce", $"   {days} days ago")) { Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
        var box = new CheckBox { Content = text, VerticalAlignment = VerticalAlignment.Center };
        box.Click += (_, _) => ToggleTask(task);
        var bell = new System.Windows.Shapes.Path { Style = (Style)FindResource("Icon"), Data = (Geometry)FindResource("IconTimer"), Stroke = (Brush)FindResource("Time") };
        return new DockPanel
        {
            Children =
            {
                Action(bell, T("Hatırlatıcıya çevir", "Turn into a reminder"), () => RemindTask(task)),
                Action(new TextBlock { Text = T("Bugüne al", "Move to today"), FontSize = 12, Foreground = (Brush)FindResource("Note") }, T("Bugünün notuna taşır", "Moves it to today's note"), () => CarryTask(task)),
                box,
            },
        };
    }

    private void CarryTask(NoteEntry task)
    {
        try
        {
            Notes.CarryToToday(task, DateTime.Now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus(T("Görev taşınamadı. ", "The task could not be moved. ") + e.Message, isError: true);
        }

        ShowRecent();
        ShowUnfinished();
        DrawRows();
        Resize();
        NoteInput.Focus();
    }

    /// <summary>Görevi hatırlatma kutusuna getirir; kaydedilince eski nottaki satır "taşındı" olur.</summary>
    private void RemindTask(NoteEntry task)
    {
        if (NoteInput.Text.Length > 0)
        {
            SetStatus(T("Önce yazdığını kaydet ya da sil.", "Save or clear what you typed first."), isError: true);
            Resize();
            Shake();
            return;
        }

        SetMode(NoteMode.Reminder);
        NoteInput.Text = task.Text + " ";
        _carrying = task;
        NoteInput.Focus();
        NoteInput.CaretIndex = NoteInput.Text.Length;
        SetStatus(T("Sonuna zamanını yaz, örneğin: yarın 9'da", "Add a time at the end, for example: tomorrow at 9"), isError: false);
        Resize();
    }

    private void FinishCarrying()
    {
        if (_carrying is not { } task) return;
        _carrying = null;
        try
        {
            DailyNotes.MarkCarried(task);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Yeni not ve hatırlatma kaydedildi; eski satır yalnızca açık görünmeye devam eder.
        }
    }
}
