using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MyDyIsland.Core;

namespace MyDyIsland;

internal enum PomodoroPhase { None, Focus, Break }

public partial class IslandWindow
{
    private readonly Countdown _countdown = new();
    private PomodoroPhase _phase;
    private bool _quiet;

    private void StartTimer(TimeSpan duration, string label, PomodoroPhase phase)
    {
        _phase = phase;
        _quiet = phase == PomodoroPhase.Focus && _settings.FocusIsQuiet;
        QuietBox.IsChecked = _quiet;
        _countdown.Start(duration, label, DateTime.UtcNow);
        TimerLabel.Text = label.Length > 0 ? label : T("Zamanlayıcı", "Timer");
        PauseButton.Content = PauseText;
        TimerInput.Clear();
        TimerError.Visibility = Visibility.Collapsed;
        RefreshClock();
    }

    private void StartFocus() => StartTimer(TimeSpan.FromMinutes(25), T("Odak", "Focus"), PomodoroPhase.Focus);

    private void ShowRemaining(TimeSpan left)
    {
        var text = Countdown.Format(left);
        if (TimerBig.Show(text) && _view == View.Timer) RollDigits();
        TimerTabText.Text = text;
        RingArc.Data = Arc(left / _countdown.Duration);
    }

    /// <summary>18x18'lik halkada, tepeden başlayan yay.</summary>
    private static Geometry Arc(double fraction)
    {
        const double center = 9, radius = 7.75;
        var angle = Math.Clamp(fraction, 0, 0.9999) * 2 * Math.PI;
        var end = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = new Point(center, center - radius) };
        figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, angle > Math.PI, SweepDirection.Clockwise, true));
        var geometry = new PathGeometry([figure]);
        geometry.Freeze();
        return geometry;
    }

    private void FinishTimer()
    {
        PostponeAlert();
        AlertTitle.Text = T("Süre doldu", "Time is up");
        AlertAction.Visibility = Visibility.Visible;
        AlertText.Text = _phase switch
        {
            PomodoroPhase.Focus => T("Odak bitti", "Focus finished"),
            PomodoroPhase.Break => T("Mola bitti", "Break finished"),
            _ => TimerLabel.Text,
        };
        AlertAction.Content = _phase switch
        {
            PomodoroPhase.Focus => T("5 dk mola", "5 min break"),
            PomodoroPhase.Break => T("Yeni odak", "New focus"),
            _ => T("5 dk daha", "5 more min"),
        };
        StopTimer();
        ShowAlert();
    }

    /// <summary>Uyarı bir görüntünün ya da telefona gönderme ekranının üstüne çıktıysa, kapanınca ona geri dönülür.</summary>
    private View? _afterAlert;

    private void ShowAlert()
    {
        if (_view is View.Capture or View.Phone) _afterAlert = _view;
        PlayAlarm();
        // Tam ekran oyun ya da filmin üstüne çıkmayız; ses çalar, uyarı tam ekrandan çıkınca görünür.
        if (IsVisible) Open(View.Alert, takeFocus: false);
        else SetView(View.Alert);
    }

    private void StopTimer()
    {
        _countdown.Stop();
        TimerTabText.Text = T("Süre", "Timer");
    }

    private static void PlayAlarm()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
        try
        {
            if (File.Exists(path)) new SoundPlayer(path).Play();
            else SystemSounds.Exclamation.Play();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            SystemSounds.Exclamation.Play();
        }
    }

    private void OnTimerTextChanged(object sender, TextChangedEventArgs e) =>
        TimerPlaceholder.Visibility = TimerInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnTimerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (DurationParser.TryParse(TimerInput.Text, out var duration, out var label))
        {
            StartTimer(duration, label, PomodoroPhase.None);
            Collapse(returnFocus: true);
        }
        else
        {
            TimerError.Visibility = Visibility.Visible;
            Resize();
            Shake();
        }
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        StartTimer(TimeSpan.FromMinutes(int.Parse((string)((Button)sender).Tag)), TimerInput.Text.Trim(), PomodoroPhase.None);
        Collapse(returnFocus: true);
    }

    private void OnPomodoroClick(object sender, RoutedEventArgs e)
    {
        StartFocus();
        Collapse(returnFocus: true);
    }

    private void OnQuietClick(object sender, RoutedEventArgs e)
    {
        _quiet = QuietBox.IsChecked == true;
        if (_phase == PomodoroPhase.Focus)
        {
            _settings.FocusIsQuiet = _quiet; // Sonraki pomodoro da böyle başlasın.
            _settings.Save();
        }

        RefreshClock();
    }

    private string PauseText => _countdown.IsPaused ? T("Devam et", "Resume") : T("Duraklat", "Pause");

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        _countdown.TogglePause(DateTime.UtcNow);
        PauseButton.Content = PauseText;
        RefreshClock();
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        StopTimer();
        Open(View.Timer);
    }

    private void OnAlertActionClick(object sender, RoutedEventArgs e)
    {
        if (_alertMeeting is { JoinLink: { } link })
        {
            _alertMeeting = null;
            Collapse(returnFocus: false);
            TryStart(new(link) { UseShellExecute = true });
            return;
        }

        if (_alertReminder is { } reminder)
        {
            _alertReminder = null;
            AddReminder(DateTime.Now.AddMinutes(SnoozeMinutes), reminder.Text);
            Collapse(returnFocus: true);
            return;
        }

        switch (_phase)
        {
            case PomodoroPhase.Focus: StartTimer(TimeSpan.FromMinutes(5), T("Mola", "Break"), PomodoroPhase.Break); break;
            case PomodoroPhase.Break: StartFocus(); break;
            default: StartTimer(TimeSpan.FromMinutes(5), AlertText.Text, PomodoroPhase.None); break;
        }

        Collapse(returnFocus: true);
    }

    private void OnAlertDismissClick(object sender, RoutedEventArgs e)
    {
        (_alertReminder, _alertMeeting) = (null, null);
        // Süre, not yazarken dolduysa yarım kalan nota geri dön.
        if (NoteInput.Text.Length > 0) Open(View.Note);
        else Collapse(returnFocus: true);
    }
}
