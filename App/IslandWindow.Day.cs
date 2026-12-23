using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>"Bugün" ekranı: günün toplantıları, işleri ve uygulamalarda geçen süre.</summary>
public partial class IslandWindow
{
    private const int DayRows = 5, DayTasks = 4, UsageRows = 5, DayStartsAt = 5, GameHours = 2;
    private static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(5), SaveUsageEvery = TimeSpan.FromMinutes(5);

    /// <summary>Kilit ekranı ve Başlat menüsü gibi, içinde vakit geçirilmeyen parçalar.</summary>
    private static readonly string[] NotApps = ["LockApp", "SearchHost", "SearchApp", "StartMenuExperienceHost", "ShellExperienceHost", "LogonUI"];

    private static readonly string UsageFile =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyDyIsland", "sureler.json");

    private readonly DispatcherTimer _dayEnd = new() { Interval = TimeSpan.FromSeconds(40) };
    private readonly Dictionary<string, string> _appNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _gameNotices = [];
    private Native.ForegroundChanged? _onForeground;
    private nint _foregroundHook;
    private UsageLog? _usage;
    private DateTime _usageSaved, _dayReadyAt = DateTime.MaxValue;
    private bool _away;

    private void OnDayClick(object sender, RoutedEventArgs e) => Open(View.Day);

    // ---- Kendiliğinden açılma ----

    private void StartDay()
    {
        // Takvim ve müzik gelsin, bilgisayar açılış telaşını atlatsın.
        _dayReadyAt = DateTime.Now.AddSeconds(8);
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
        first.Tick += (_, _) =>
        {
            first.Stop();
            RefreshClock();
        };
        first.Start();
        _dayEnd.Tick += (_, _) =>
        {
            if (Island.IsMouseOver) return; // Okunuyor; bir sonraki turda yeniden bakılır.
            _dayEnd.Stop();
            if (_view == View.Day && !IsActive) Collapse(returnFocus: false);
        };
    }

    /// <summary>Günün özetini, bilgisayarın o gün ilk kullanıldığı anda bir kez açar. Odağı almaz.</summary>
    private void OfferDay(DateTime now)
    {
        if (!_settings.ShowDay || _settings.DaySeen == now.Date || now.Hour < DayStartsAt || now < _dayReadyAt || _settings.NotesFolder is null) return;
        if (!IsVisible || IsOpen || Recording || Quiet || !CanInterrupt || Native.IdleTime() > TimeSpan.FromMinutes(1)) return;
        _settings.DaySeen = now.Date;
        _settings.Save();
        Dispatcher.BeginInvoke(() =>
        {
            if (IsOpen || !FillDay(now)) return; // Gösterecek bir şey yoksa boş ekran açılmaz.
            Open(View.Day, takeFocus: false);
            _openedByHover = true;
            _dayEnd.Start();
        });
    }

    // ---- Ekran ----

    private void PrepareDay()
    {
        _dayEnd.Stop();
        FillDay(DateTime.Now);
    }

    /// <returns>Bugüne ait en az bir iş, toplantı ya da hatırlatma varsa true.</returns>
    private bool FillDay(DateTime now)
    {
        DayTitle.Text = now.Hour switch
        {
            >= DayStartsAt and < 12 => T("Günaydın", "Good morning"),
            >= 12 and < 18 => T("İyi günler", "Good afternoon"),
            _ => T("İyi akşamlar", "Good evening"),
        };
        DayDate.Text = now.ToString("d MMMM dddd", Culture);

        DayList.Children.Clear();
        var tomorrow = now.Date.AddDays(1);
        var rows = _settings.Reminders.Where(r => r.When < tomorrow)
            .Select(r => (r.When, Row: (Func<UIElement>)(() => AgendaRow(r.When.ToString("HH:mm"), "Time", r.Text, null, 64))))
            .Concat(UpcomingMeetings(now).Where(m => m.Start < tomorrow).Select(m => (When: m.Start, Row: (Func<UIElement>)(() =>
                AgendaRow(m.IsAllDay ? T("Tüm gün", "All day") : m.Start <= now ? T("Şimdi", "Now") : m.Start.ToString("HH:mm"), ColourOf(m.Calendar), m.Title, JoinButton(m), 64)))))
            .OrderBy(r => r.When).ToList();
        foreach (var (_, row) in rows.Take(DayRows)) DayList.Children.Add(row());
        if (rows.Count > DayRows) DayList.Children.Add(Small(T($"ve {rows.Count - DayRows} tane daha", $"and {rows.Count - DayRows} more")));

        var tasks = ReadDayTasks(now);
        if (tasks.Count > 0)
        {
            var title = Small(T($"Yapılacaklar ({tasks.Count})", $"To do ({tasks.Count})"));
            title.Margin = new Thickness(0, rows.Count > 0 ? 10 : 0, 0, 4);
            DayList.Children.Add(title);
            foreach (var task in tasks.Take(DayTasks)) DayList.Children.Add(DayTask(task));
        }

        var any = DayList.Children.Count > 0;
        if (!any) DayList.Children.Add(new TextBlock { Text = T("Bugün için kayıtlı bir işin yok.", "Nothing planned for today."), Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap });
        FillUsage(now);
        return any;
    }

    private TextBlock Small(string text) => new() { Text = text, FontSize = 12, Foreground = (Brush)FindResource("Muted") };

    private List<NoteEntry> ReadDayTasks(DateTime now)
    {
        if (_settings.NotesFolder is null) return [];
        try
        {
            return [.. Notes.ReadRecent(now, 50).Where(n => n.IsTask && !n.IsDone), .. Notes.ReadUnfinished(now, UnfinishedDays).Select(t => t.Task)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return []; // Notlar okunamasa da toplantılar ve hatırlatmalar görünür.
        }
    }

    private CheckBox DayTask(NoteEntry task)
    {
        var box = new CheckBox { Content = new TextBlock { Text = task.Text, TextTrimming = TextTrimming.CharacterEllipsis }, Margin = new Thickness(0, 4, 0, 4) };
        box.Click += (_, _) =>
        {
            try
            {
                DailyNotes.ToggleTask(task);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Shake();
            }

            FillDay(DateTime.Now); // İşaretlenemediyse kutu yeniden boş görünür.
            Resize();
        };
        return box;
    }

    // ---- Uygulamalarda geçen süre ----

    private void FillUsage(DateTime now)
    {
        DayUsage.Children.Clear();
        _usage?.Update(now);
        var today = _usage?.Read(now) ?? [];
        // Sabah henüz bir şey birikmemişken dünün dökümü daha çok şey anlatır.
        var apps = today.Count > 0 ? today : _usage?.Read(now.AddDays(-1)) ?? [];
        DayUsage.Visibility = apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (apps.Count == 0) return;
        var total = UsageLog.Describe(TimeSpan.FromSeconds(apps.Sum(a => a.Time.TotalSeconds)));
        DayUsage.Children.Add(Small((today.Count > 0 ? T("Bugün ekranda ", "On screen today ") : T("Dün ekranda ", "On screen yesterday ")) + total));
        var longest = apps[0].Time.TotalSeconds;
        foreach (var (app, time) in apps.Take(UsageRows))
        {
            var share = time.TotalSeconds / longest;
            var length = new TextBlock { Text = UsageLog.Describe(time), FontSize = 12, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(length, Dock.Right);
            DayUsage.Children.Add(new DockPanel
            {
                Margin = new Thickness(0, 7, 0, 3),
                Children = { length, new TextBlock { Text = AppTitle(app), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) } },
            });
            var track = new Grid { Height = 4 };
            track.Children.Add(new Border { Background = (Brush)FindResource("Track"), CornerRadius = new CornerRadius(2) });
            track.Children.Add(new Border
            {
                Background = (Brush)FindResource(IsGame(app) ? "Time" : "Shelf"), CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, DayUsage.Width * share),
            });
            DayUsage.Children.Add(track);
        }
    }

    private static string AppTitle(string app) => app[(app.IndexOf('/') + 1)..];
    private static bool IsGame(string app) => app.StartsWith("Oyun/", StringComparison.Ordinal);

    private void CountUsage(bool on)
    {
        if (on == _usage is not null) return;
        if (!on)
        {
            Native.StopWatchingForeground(_foregroundHook);
            Native.WatchLock(_handle, false);
            _usage!.Switch(null, DateTime.Now);
            SaveUsage();
            _usage = null;
            return;
        }

        _usage = new(LoadUsage());
        _usageSaved = DateTime.Now;
        _onForeground ??= (_, _, window, _, _, _, _) => OnForeground(window);
        _foregroundHook = Native.WatchForeground(_onForeground);
        Native.WatchLock(_handle, true);
        OnForeground(Native.GetForegroundWindow());
    }

    private void OnForeground(nint window)
    {
        if (_usage is null) return;
        _away = false;
        _usage.Switch(NameOf(window), DateTime.Now);
        NoticeLongPlay();
        if (DateTime.Now - _usageSaved > SaveUsageEvery) SaveUsage();
    }

    private string? NameOf(nint window)
    {
        if (window == 0 || window == _handle || Native.ProgramOf(window) is not { } program) return null;
        if (_appNames.TryGetValue(program, out var known)) return known.Length > 0 ? known : null;
        var file = Path.GetFileNameWithoutExtension(program);
        var name = "";
        try
        {
            if (!NotApps.Contains(file, StringComparer.OrdinalIgnoreCase)) name = PlaceOf(program, window);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Program okunamadı; süresi sayılmaz.
        }

        // Bu ikisinin içinde her seferinde başka bir uygulama olabilir.
        if (!file.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) && !file.StartsWith("java", StringComparison.OrdinalIgnoreCase)) _appNames[program] = name;
        return name.Length > 0 ? name : null;
    }

    private void PauseUsage(bool pause)
    {
        if (_usage is null) return;
        if (!pause)
        {
            OnForeground(Native.GetForegroundWindow());
            return;
        }

        _usage.Switch(null, DateTime.Now);
        SaveUsage();
    }

    /// <summary>
    /// Saat zaten dakikada bir yenilenirken çalışır. Klavye ve fareye uzun süre dokunulmadıysa kişi kalkmıştır;
    /// oyun kolu ve film dokunma saymadığı için oyunlar ve bir şey çalarken geçen süre bundan ayrı tutulur.
    /// </summary>
    private void CheckUsage(DateTime now)
    {
        if (_usage is null) return;
        var idle = Native.IdleTime();
        if (_away)
        {
            if (idle < TimeSpan.FromMinutes(1)) OnForeground(Native.GetForegroundWindow());
        }
        else if (idle > AwayAfter && _usage.Current is { } app && !IsGame(app) && !MusicPlaying)
        {
            _away = true;
            _usage.Switch(null, now);
        }
        else _usage.Update(now);
        if (now - _usageSaved > SaveUsageEvery && !_away) SaveUsage();

        NoticeLongPlay();
    }

    /// <summary>Oyunda her iki saatte bir haber verir. Tam ekran oyunda ada gizli olduğu için haber, oyundan çıkınca görünür.</summary>
    private void NoticeLongPlay()
    {
        if (!IsVisible || IsOpen || _peek is not null || _usage is null) return;
        foreach (var (app, time) in _usage.Read(DateTime.Now))
        {
            if (!IsGame(app)) continue;
            var reached = (int)(time.TotalHours / GameHours);
            if (!_gameNotices.TryGetValue(app, out var told)) told = _gameNotices[app] = _usage.Current == app ? 0 : reached;
            if (reached < told) told = _gameNotices[app] = 0; // Yeni gün.
            if (reached == told) continue;
            _gameNotices[app] = reached;
            ShowPeek(new("usage", "IconTimer", "Time", $"{AppTitle(app)}: " + T("bugün ", "today ") + UsageLog.Describe(time), 5));
            return;
        }
    }

    private static Dictionary<string, Dictionary<string, double>> LoadUsage()
    {
        try
        {
            if (File.Exists(UsageFile)) return JsonSerializer.Deserialize(File.ReadAllText(UsageFile), SettingsJson.Default.DictionaryStringDictionaryStringDouble) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Bozuk dosya yerine boş sayım başlar.
        }

        return [];
    }

    private void SaveUsage()
    {
        if (_usage is null) return;
        _usageSaved = DateTime.Now;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(UsageFile)!);
            File.WriteAllText(UsageFile, JsonSerializer.Serialize(_usage.Days, SettingsJson.Default.DictionaryStringDictionaryStringDouble));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Bir sonraki kayıtta yeniden denenir.
        }
    }
}
