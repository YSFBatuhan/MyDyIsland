using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

internal enum View { Compact, Note, Timer, Music, Shelf, Phone, Capture, Alert, Setup, Settings, Calendar, Connect, Mirror, Apps, Day, Month, Download }

/// <summary>
/// Adanın gövdesi: görünümler arası geçiş, animasyon, konum ve Windows'tan gelen haberler.
/// Not, zamanlayıcı ve ayar davranışları kendi dosyalarındadır (IslandWindow.*.cs).
/// </summary>
public partial class IslandWindow : Window
{
    private const double OpenRadius = 28, CompactHeight = 32;

    private readonly Settings _settings;
    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(4) };
    private nint _handle;
    /// <summary>Ada kapanınca odağın döneceği pencere; ada kapalıyken sıfırdır.</summary>
    private nint _previousWindow;
    /// <summary>Adadan önce en son kullanılan pencere; çekilen görüntünün hangi programa ait olduğunu bulmaya yarar.</summary>
    private nint _lastWindow;
    private View _view = View.Compact;
    private bool _dialogOpen, _closing;
    private string _labelKind = "clock";

    private int _pressX, _pressOffset;
    private bool _pressed, _dragging;

    public IslandWindow(Settings settings)
    {
        _settings = settings;
        InitializeComponent();
        PrepareMotion();
        PrepareLive();
        PrepareShelf();
        PrepareTools();
        PrepareLook();
        PrepareMirror();
        _clock.Tick += (_, _) => RefreshClock();
        _settle.Tick += (_, _) => Settle();
    }

    private bool IsOpen => _view != View.Compact;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_handle)!.AddHook(OnWindowMessage);
        Native.HideFromAltTab(_handle);
        Native.WatchFullScreen(_handle, true);
        RegisterHotkey();
        ApplyHiding();
        Reposition();
        RefreshGlass();
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        ShowShelfCount();
        RefreshClock();
        Resize();
        _settle.Start();
        UpdateWatchers();
        _mic.Start();
        StartCalendar();
        StartDay();
        if (Settings.StartsWithWindows) SetAutoStart(true); // Program başka klasöre taşındıysa kayıtlı yolu tazeler.
        if (_settings.NotesFolder is null) Open(View.Setup);
    }

    protected override void OnClosed(EventArgs e)
    {
        _media.Stop();
        _audio.Stop();
        WatchClipboard(false);
        WatchDownloads(false);
        CountUsage(false);
        _mic.Stop();
        ClosePhoneLink();
        StopConnecting();
        _mirror.Stop();
        Native.WatchFullScreen(_handle, false);
        base.OnClosed(e);
    }

    /// <summary>Program ikinci kez başlatılınca çağrılır.</summary>
    public void OpenFromOutside() => Open(DefaultView);

    private View DefaultView => _settings.NotesFolder is null ? View.Setup : View.Note;

    // ---- Görünümler ----

    private void Open(View view, bool takeFocus = true)
    {
        if (!IsVisible) Show();
        if (takeFocus && !IsActive)
        {
            RememberWindow();
            Activate();
        }

        SetView(view);
        if (!takeFocus) return;
        FrameworkElement? target = view switch
        {
            View.Note => NoteInput,
            View.Timer when !_countdown.IsActive => TimerInput,
            View.Apps => AppsInput,
            _ => null,
        };
        // Panel görünür olduktan sonra odaklanabilir.
        if (view == View.Music) target = VolumeBar; // Ok tuşları hemen sesi değiştirsin.
        Dispatcher.BeginInvoke(() => Keyboard.Focus(target ?? this), DispatcherPriority.Input);
    }

    private void RememberWindow()
    {
        var window = Native.GetForegroundWindow();
        if (window != 0 && window != _handle) _previousWindow = _lastWindow = window;
    }

    private void Collapse(bool returnFocus)
    {
        if (!IsOpen) return;
        SetView(View.Compact);
        if (returnFocus && IsActive && _previousWindow != 0) Native.SetForegroundWindow(_previousWindow);
        _previousWindow = 0;
    }

    private void SetView(View view)
    {
        var previous = _view;
        var wasOpen = IsOpen;
        if (previous == View.Alert && view == View.Compact && _afterAlert is { } waiting) view = waiting;
        if (view != View.Alert) _afterAlert = null;
        if (view == View.Compact && _mirror.IsRunning) view = View.Mirror; // Telefon açıkken ada onun kumandasıdır.
        // Sekmeler arasında başlık yerinde kalır, yalnızca altındaki panel değişir.
        static bool HasTabs(View v) => v is View.Note or View.Timer or View.Music or View.Shelf or View.Settings or View.Day or View.Month;
        var tabSwitch = HasTabs(previous) && HasTabs(view);
        var wasPill = _pill;
        if (wasPill) LeaveGhost(MusicPill);
        else if (wasOpen && previous != view) LeaveGhost(tabSwitch ? PanelHost : OpenView);
        _pill = false;
        _pillStart.Stop();
        _pillEnd.Stop();
        MusicPill.Visibility = Visibility.Collapsed;
        // Sekmeler geniş, tek işlik görünümler dardır. Eski içeriğin fotoğrafı yukarıda eski eniyle çekildi.
        if (view != View.Compact) _openWidth = HasTabs(view) || view == View.Connect ? PanelWidth : CardWidth;
        OpenView.Width = _openWidth - 2 * SideMargin;
        if (!HasTabs(view) && view != View.Download) _openedByHover = false;
        if (!wasOpen && view != View.Compact) RefreshGlass();
        _view = view;
        _closing = wasOpen && !IsOpen;
        _settle.Stop();
        if (IsOpen) EndPeek();

        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        Header.Visibility = On(HasTabs(view));
        NotePanel.Visibility = On(view == View.Note);
        TimerSetupPanel.Visibility = On(view == View.Timer && !_countdown.IsActive);
        TimerRunPanel.Visibility = On(view == View.Timer && _countdown.IsActive);
        MusicPanel.Visibility = On(view == View.Music);
        ShelfPanel.Visibility = On(view == View.Shelf);
        PhonePanel.Visibility = On(view == View.Phone);
        CalendarPanel.Visibility = On(view == View.Calendar);
        ConnectPanel.Visibility = On(view == View.Connect);
        MirrorPanel.Visibility = On(view == View.Mirror);
        AppsPanel.Visibility = On(view == View.Apps);
        DayPanel.Visibility = On(view == View.Day);
        MonthPanel.Visibility = On(view == View.Month);
        DownloadPanel.Visibility = On(view == View.Download);
        CapturePanel.Visibility = On(view == View.Capture);
        AlertPanel.Visibility = On(view == View.Alert);
        SetupPanel.Visibility = On(view == View.Setup);
        SettingsPanel.Visibility = On(view == View.Settings);
        NoteTab.IsChecked = view == View.Note;
        TimerTab.IsChecked = view == View.Timer;
        CalendarTab.IsChecked = view is View.Month or View.Day;
        MusicTab.IsChecked = view == View.Music;
        ShelfTab.IsChecked = view == View.Shelf;
        SettingsTab.IsChecked = view == View.Settings;

        switch (view)
        {
            case View.Note: PrepareNote(); break;
            case View.Timer: ShowAgenda(); break;
            case View.Music: PrepareMusic(); break;
            case View.Shelf: ShowShelf(); break;
            case View.Setup: PrepareSetup(); break;
            case View.Settings: PrepareSettings(); break;
            case View.Connect: PrepareConnect(); break;
            case View.Apps: PrepareApps(); break;
            case View.Day: PrepareDay(); break;
            case View.Month: PrepareMonth(); break;
            case View.Calendar: PrepareCalendars(); break;
            case View.Download: PrepareDownload(); break;
            case View.Compact: _settle.Start(); break;
        }

        OpenView.Visibility = On(IsOpen);
        CompactView.Visibility = On(!IsOpen || (!wasOpen && !wasPill)); // Açılırken kısa süre görünür kalıp söner.
        if (previous == View.Alert && view != View.Alert) (_alertReminder, _alertMeeting) = (null, null); // Esc ile de kapatılmış olabilir.
        if (_phone is not null && view != View.Phone && _afterAlert != View.Phone) ClosePhoneLink();
        if (previous == View.Connect && view != View.Connect) LeaveConnect();
        if (previous == View.Note && view != View.Note) LeaveSearch();
        if (view != View.Music && previous == View.Music) RestWave();
        RefreshClock();
        if (IsOpen) OpenView.UpdateLayout();
        if (!HasTabs(view)) _tabWidth.Snap(0);
        MoveTabPill();
        if (previous != view) Enter(!IsOpen ? CompactView : tabSwitch ? PanelHost : OpenView);
        Resize();
    }

    /// <summary>Adayı içeriğinin boyuna getirir. İçerik değişince de çağrılır.</summary>
    private void Resize()
    {
        if (IsOpen)
        {
            OpenView.UpdateLayout(); // İçerik az önce değiştiyse eski boyu ölçmeyelim.
            OpenView.Measure(new Size(_openWidth, double.PositiveInfinity));
            var height = Math.Min(OpenView.DesiredSize.Height, Height - 20);
            // Uyarı dikkat çeksin diye biraz daha yaylı açılır.
            MoveBody(_openWidth, height, 0.42, _view == View.Alert ? 0.66 : 0.8);
            return;
        }

        if (_pill)
        {
            MoveBody(PillWidth, PillHeight, 0.42, 0.74);
            return;
        }

        CompactView.UpdateLayout();
        CompactRight.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Rakamlar değiştikçe ada titremesin diye genişlik 12'nin katlarına yuvarlanır.
        var width = Math.Ceiling((CompactRight.DesiredSize.Width + 60) / 12) * 12;
        var hover = Island.IsMouseOver;
        // Kapanış sekmeden oturur; kapalıyken üstüne gelme ve yazı değişimi hafifçe yaylanır.
        MoveBody(width + (hover ? 10 : 0), CompactHeight + (hover ? 3 : 0), 0.35, !_closing ? 0.7 : 1);
    }

    // ---- Saat ----

    /// <summary>
    /// Ekrandaki saati ve geri sayımı yeniler, sonra kendini bir sonraki değişim anına kurar.
    /// Boştayken dakikada bir kez, geri sayım görünürken saniyede bir kez çalışır.
    /// </summary>
    private void RefreshClock()
    {
        _clock.Stop();
        var now = DateTime.Now;
        var next = TimeSpan.FromMinutes(1) - TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute);

        if (_countdown.IsActive)
        {
            var left = _countdown.Remaining(DateTime.UtcNow);
            if (left == TimeSpan.Zero)
            {
                FinishTimer();
                return;
            }

            ShowRemaining(left);
            if (_countdown.IsRunning)
            {
                var untilNextSecond = TimeSpan.FromTicks((left.Ticks - 1) % TimeSpan.TicksPerSecond + 1);
                var wanted = IsVisible ? untilNextSecond : left;
                if (wanted < next) next = wanted;
            }
        }

        if (NextAlarm(now) is { } alarm)
        {
            if (alarm.When <= now && CanInterrupt)
            {
                alarm.Fire();
                return;
            }

            // Tam ekranda ada gizliyken dakikada bir uyanmaya gerek yok.
            if (!IsVisible && !_countdown.IsRunning) next = TimeSpan.FromHours(1);
            if (alarm.When > now && alarm.When - now < next) next = alarm.When - now;
        }

        if (Recording && IsVisible && next > TimeSpan.FromSeconds(1))
            next = TimeSpan.FromSeconds(1) - TimeSpan.FromTicks((DateTime.UtcNow - _recordStarted).Ticks % TimeSpan.TicksPerSecond);

        if ((_view == View.Music || _pill) && MusicPlaying)
        {
            ShowProgress();
            next = TimeSpan.FromSeconds(1);
        }

        CheckUsage(now);
        OfferDay(now);
        ShowCompact(now);
        _clock.Interval = next + TimeSpan.FromMilliseconds(5);
        // Gizliyken ve geri sayım yokken saatin işlemesine gerek yok.
        if (IsVisible || _countdown.IsRunning || NextAlarm(now) is not null) _clock.Start();
    }

    /// <summary>Kapalı adada tek bir şey görünür. Sıra: kısa bilgi, video kayıt, geri sayım, müzik, saat.</summary>
    private void ShowCompact(DateTime now)
    {
        var record = Recording && _peek is null;
        var timer = _countdown.IsActive && _peek is null && !record;
        var music = _peek is null && !timer && !record && MusicPlaying;
        var icon = !timer && !music && !record;
        var kind = _peek is { Level: null } ? _peek.Text : _peek?.Kind ?? (record ? "record" : timer ? "timer" : music ? "music" : "clock");
        var popped = kind != _labelKind;
        if (popped && !IsOpen) PopLabel();
        _labelKind = kind;

        static Visibility On(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        CompactDot.Visibility = On(record);
        CompactRing.Visibility = On(timer);
        CompactArt.Visibility = On(music);
        CompactIcon.Visibility = On(icon);
        CompactIcon.Data = (Geometry)FindResource(icon && _peek is not null ? _peek.Icon : "IconPen");
        CompactIcon.Stroke = (Brush)FindResource(icon && _peek is not null ? _peek.Brush : "Note");
        CompactIcon.StrokeDashArray = _peek?.Icon == "IconCheck" ? [10, 20] : null;

        CompactMic.Visibility = On(_mic.IsMuted && _peek is null);
        CompactLevel.Visibility = On(_peek?.Level is not null);
        CompactWave.Visibility = On(music);
        CompactApp.Visibility = On(music && _media.State?.App is not null);
        var text = _peek?.Text ?? (record ? Countdown.Format(TimeSpan.FromSeconds(Math.Floor((DateTime.UtcNow - _recordStarted).TotalSeconds))) : timer ? TimerBig.Text : music ? "" : now.ToString("HH:mm", CultureInfo.InvariantCulture));
        CompactText.Foreground = (Brush)FindResource(timer ? "Time" : record ? "Record" : "Ink");
        // Kapalı adada geri sayım her saniye kaymaz (boşa işlemci harcamasın); saat dakikada bir kayar.
        if (CompactText.Show(text) && kind == "clock" && !popped) RollDigits();

        if (_view == View.Alert) Tint("Time", 1);
        else if (_peek?.Brush is "Done" or "Error") Tint(_peek.Brush, 0.8);
        else if (Recording) Tint("Record", 0.6);
        else if (_countdown.IsActive && _view != View.Music) Tint("Time", 0.45);
        else if (MusicPlaying) Tint(Readable(_media.State!.Glow), _pill || _view == View.Music ? 0.75 : 0.4);
        else Tint("Time", 0);
        ShowBubble();
    }

    /// <summary>Kapandıktan birkaç saniye sonra bir kez çalışır: kullanılmayan belleği bırakır.</summary>
    private void Settle()
    {
        _settle.Stop();
        Native.ReleaseUnusedMemory();
    }

    // ---- Fare ve klavye ----

    private void OnIslandHover(object sender, MouseEventArgs e)
    {
        WatchHover();
        if (IsOpen) return;
        _pillStart.Stop();
        if (!Island.IsMouseOver)
        {
            if (_pill) ClosePillAfter(0.5);
        }
        else if (MusicPlaying && !_countdown.IsActive)
        {
            PlayWave();
            if (_pill) _pillEnd.Stop();
            else if (!_settings.OpenOnHover) _pillStart.Start(); // Yalnızca üstünden geçen fare adayı büyütmez.
        }

        Resize();
    }

    private void OnIslandMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Açık ada da boş yerinden tutulup kaydırılabilir; düğmeler ve yazılar kendi işini yapar.
        if (IsOpen && e.OriginalSource != Island) return;
        _hoverStart.Stop();
        _reachedByGrowing = false;
        Native.GetCursorPos(out var p);
        (_pressX, _pressOffset, _pressed, _dragging) = (p.X, _settings.OffsetX, true, false);
        if (IsOpen && _view == View.Note) NoteInput.Focus();
        if (!IsOpen) Press(true);
        Island.CaptureMouse();
    }

    private void OnIslandMouseMove(object sender, MouseEventArgs e)
    {
        WatchHoverMove();
        if (!_pressed) return;
        Native.GetCursorPos(out var p);
        var moved = p.X - _pressX;
        if (!_dragging && Math.Abs(moved) < 6) return;
        _dragging = true;
        var offset = _pressOffset + moved;
        _settings.OffsetX = Math.Abs(offset) < 24 ? 0 : offset; // Ortaya yaklaşınca yapışır.
        Reposition();
    }

    private void OnIslandMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        OnIslandMouseMove(sender, e); // Hızlı sürüklemede son hareket ayrı bir olay olarak gelmeyebilir.
        _pressed = false;
        Press(false);
        Island.ReleaseMouseCapture();
        if (_dragging) _settings.Save();
        else if (IsOpen) return;
        else if (Recording) ToggleRecording();
        else Open(ViewToOpen);
    }

    /// <summary>Başka bir pencere fareyi kaptıysa bırakma haberi gelmez; ada basılı kalmasın.</summary>
    private void OnIslandLostCapture(object sender, MouseEventArgs e)
    {
        if (!_pressed || e.OriginalSource != Island) return;
        _pressed = false;
        Press(false);
        if (_dragging) _settings.Save();
    }

    private void OnIslandRightClick(object sender, MouseButtonEventArgs e)
    {
        if (!IsOpen) Open(View.Settings);
    }

    private void OnTabClick(object sender, RoutedEventArgs e) =>
        Open(sender == TimerTab ? View.Timer : sender == MusicTab ? View.Music : sender == ShelfTab ? View.Shelf : sender == CalendarTab ? View.Month : sender == SettingsTab ? View.Settings : DefaultView);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _view == View.Music)
        {
            _media.PlayPause();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && IsOpen && _settings.NotesFolder is not null)
        {
            e.Handled = true;
            StartSearch();
            return;
        }

        if (e.Key != Key.Escape || !IsOpen) return;
        e.Handled = true;
        Collapse(returnFocus: true);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (_pressed)
        {
            _openedByHover = true; // Sürüklerken kapanmasın; bırakılıp uzaklaşılınca kapanır.
            return;
        }

        // Süre doldu uyarısı ve çekilen görüntü, kullanıcı bir şey seçene kadar açık kalır.
        if (!_dialogOpen && !_draggingOut && _view is not (View.Alert or View.Capture or View.Phone or View.Calendar or View.Connect or View.Mirror)) Collapse(returnFocus: false);
    }

    // ---- Windows ----

    private void Reposition()
    {
        var monitor = Native.PrimaryMonitor();
        var windowWidth = (int)(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var free = Math.Max(0, (monitor.Right - monitor.Left - windowWidth) / 2);
        _settings.OffsetX = Math.Clamp(_settings.OffsetX, -free, free);
        PlaceGlass();
        MoveMirror();
        Native.MoveTopmost(_handle, monitor.Left + free + _settings.OffsetX, monitor.Top);
    }

    private nint OnWindowMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        switch (message)
        {
            case Native.WmHotkey when wParam == Native.ShotHotkey:
                TakeShot();
                break;
            case Native.WmHotkey when wParam == Native.MicrophoneHotkey:
                ToggleMicrophone();
                break;
            case Native.WmHotkey when wParam == Native.RecordHotkey:
                ToggleRecording();
                break;
            case Native.WmHotkey when _picking:
                break;
            case Native.WmHotkey:
                _openedByHover = false;
                if (IsOpen && IsActive && _view != View.Mirror) Collapse(returnFocus: true);
                else Open(DefaultView);
                break;
            case Native.WmMouseActivate when !IsOpen:
                // Kapalı adaya basmak odağı çalmasın; açılırken önceki pencereyi hatırlayıp odağı kendimiz alıyoruz.
                handled = true;
                return Native.MaNoActivate;
            case Native.WmMouseActivate when !IsActive:
                RememberWindow();
                break;
            case Native.WmAppBar when wParam == Native.AbnFullScreenApp:
                OnFullScreenChanged(lParam != 0);
                break;
            case Native.WmDisplayChange or Native.WmDpiChanged:
                Dispatcher.BeginInvoke(() =>
                {
                    Reposition();
                    RefreshGlass();
                });
                break;
            case Native.WmSettingChange:
                Dispatcher.BeginInvoke(RefreshGlass, DispatcherPriority.Background);
                break;
            case Native.WmPowerBroadcast when wParam == Native.PowerStatusChange:
                Dispatcher.BeginInvoke(OnPowerChanged);
                break;
            case Native.WmPowerBroadcast when wParam == Native.PowerSuspend:
            case Native.WmSessionChange when wParam == Native.SessionLock:
                PauseUsage(true);
                break;
            case Native.WmSessionChange when wParam == Native.SessionUnlock:
                PauseUsage(false);
                break;
            case Native.WmPowerBroadcast when wParam == Native.PowerResume:
                PauseUsage(false);
                Dispatcher.BeginInvoke(RefreshClock);
                break;
            case Native.WmClipboardUpdate:
                Dispatcher.BeginInvoke(ReadClip);
                break;
            case Native.WmTimeChange or Native.WmPowerBroadcast:
                Dispatcher.BeginInvoke(RefreshClock);
                break;
        }

        return 0;
    }

    private void OnFullScreenChanged(bool fullScreen)
    {
        if (fullScreen)
        {
            if (IsActive) return;
            RestWave();
            Hide();
        }
        else if (!IsVisible)
        {
            Show();
            Reposition();
        }

        RefreshClock();
    }

    private void RegisterHotkey()
    {
        var preset = Hotkey.Presets[Math.Clamp(_settings.Hotkey, 0, Hotkey.Presets.Length - 1)];
        _hotkeyReady = Native.SetHotkey(_handle, Native.OpenHotkey, preset);
        _shotKeyReady = Native.SetHotkey(_handle, Native.ShotHotkey, Hotkey.Shot);
        _micKeyReady = Native.SetHotkey(_handle, Native.MicrophoneHotkey, Hotkey.Microphone);
        _recordKeyReady = Native.SetHotkey(_handle, Native.RecordHotkey, Hotkey.Record);
    }
}
