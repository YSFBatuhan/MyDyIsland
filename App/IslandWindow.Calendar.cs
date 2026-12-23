using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>
/// Takvimler: bağlı iCal adreslerini yarım saatte bir okuyup tek listede birleştirir, toplantıdan beş dakika önce haber verir.
/// Bağlı takvim yoksa internete hiç çıkmaz.
/// </summary>
public partial class IslandWindow
{
    private const int LargestCalendar = 20_000_000, MostCalendars = 5;
    /// <summary>Takvim ekranında gezilebilen aylar: bir geri, altı ileri.</summary>
    private const int MonthsBack = 1, MonthsAhead = 6;
    private static readonly TimeSpan MeetingNotice = TimeSpan.FromMinutes(5), MeetingGrace = TimeSpan.FromMinutes(5);

    /// <summary>Her takvimin son okunan hâli. Mark, indirilen metnin özetidir: metin değişmediyse yeniden çözülmez.</summary>
    private sealed record CalendarRead(IReadOnlyList<Meeting> Meetings, string Mark, DateTime At);

    private readonly DispatcherTimer _calendarRefresh = new() { Interval = TimeSpan.FromMinutes(30) };
    private readonly HashSet<(DateTime, string)> _announced = [];
    private readonly Dictionary<string, CalendarRead> _calendars = [];
    private IReadOnlyList<Meeting> _meetings = [];
    private Meeting? _alertMeeting;
    private HttpClient? _web;

    private async void StartCalendar()
    {
        if (_settings.Calendar is { } old)
        {
            // 0.12 ve öncesinde tek takvim vardı.
            if (Unprotect(old) is { } address && Uri.TryCreate(address, UriKind.Absolute, out var uri)) _settings.Calendars.Add(new(CalendarFeed.NameFor(uri, []), old));
            _settings.Calendar = null;
            _settings.Save();
        }

        if (_settings.Calendars.Count == 0) return;
        _calendarRefresh.Start();
        await RefreshCalendarAsync();
    }

    private async Task RefreshCalendarAsync()
    {
        await Task.WhenAll(_settings.Calendars.ToArray().Select(ReadAsync));
        ShowCalendar();

        async Task ReadAsync(CalendarSource source)
        {
            if (Unprotect(source.Address) is not { } address) return;
            try
            {
                var read = await DownloadAsync(address, source.Name, _calendars.GetValueOrDefault(source.Name));
                if (_settings.Calendars.Contains(source)) _calendars[source.Name] = read; // Bu arada kaldırılmış olabilir.
            }
            catch (Exception e) when (IsCalendarFault(e))
            {
                // İnternet yok ya da takvim o an yanıt vermiyor; eldeki liste geçerli kalır, yarım saat sonra yeniden denenir.
            }
        }
    }

    private void ShowCalendar()
    {
        _meetings = CalendarFeed.Merge(_calendars.Values.Select(c => c.Meetings));
        _announced.RemoveWhere(a => a.Item1 < DateTime.Now.AddDays(-1));
        if (_view == View.Timer && !_countdown.IsActive) ShowAgenda();
        else if (_view == View.Month) ShowMonth();
        else if (_view == View.Day) FillDay(DateTime.Now);
        if (IsOpen) Resize();
        RefreshClock();
    }

    private static bool IsCalendarFault(Exception e) => e is HttpRequestException or TaskCanceledException or FormatException or IOException or UriFormatException or InvalidOperationException;

    private async Task<CalendarRead> DownloadAsync(string address, string name, CalendarRead? before)
    {
        _web ??= new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
        {
            Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = LargestCalendar,
        };
        var text = await _web.GetStringAsync(address);
        var today = DateTime.Today;
        return await Task.Run(() =>
        {
            var mark = $"{today:yyyy-MM-dd} " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            if (before?.Mark == mark) return before with { At = DateTime.Now };
            var month = new DateTime(today.Year, today.Month, 1);
            var meetings = CalendarFeed.Read(text, month.AddMonths(-MonthsBack).AddDays(-7), month.AddMonths(MonthsAhead + 1).AddDays(14));
            return new CalendarRead([.. meetings.Select(m => m with { Calendar = name })], mark, DateTime.Now);
        });
    }

    private static readonly string[] CalendarColours = ["Shelf", "Music", "Note", "Done", "Time"];

    /// <summary>Takvimin bütün ekranlarda aynı olan rengi.</summary>
    private string ColourOf(string calendar) => CalendarColours[Math.Max(0, _settings.Calendars.FindIndex(c => c.Name == calendar)) % CalendarColours.Length];

    // ---- Uyarı ve liste ----

    private Meeting? NextMeeting(DateTime now) =>
        _meetings.FirstOrDefault(m => !m.IsAllDay && now < m.Start + MeetingGrace && !_announced.Contains((m.Start, m.Title)));

    private IEnumerable<Meeting> UpcomingMeetings(DateTime now) => _meetings.Where(m => (m.End > now || m.Start > now) && m.Start < now.Date.AddDays(2));

    private void FireMeeting(Meeting meeting)
    {
        _announced.Add((meeting.Start, meeting.Title));
        _alertMeeting = meeting;
        var minutes = (int)Math.Ceiling((meeting.Start - DateTime.Now).TotalMinutes);
        AlertTitle.Text = (minutes > 0 ? T($"{minutes} dk sonra", $"In {minutes} min") : T("Şimdi başladı", "Just started")) + $" · {meeting.Start:HH:mm}";
        AlertText.Text = meeting.Title;
        AlertAction.Content = T("Katıl", "Join");
        AlertAction.Visibility = meeting.JoinLink is null ? Visibility.Collapsed : Visibility.Visible;
        ShowAlert();
    }

    private Button? JoinButton(Meeting meeting)
    {
        if (meeting.JoinLink is not { } link) return null;
        var join = new Button { Content = T("Katıl", "Join"), Focusable = false, Padding = new Thickness(10, 3, 10, 4), Foreground = (Brush)FindResource("Shelf") };
        join.Click += (_, _) =>
        {
            if (TryStart(new(link) { UseShellExecute = true })) Collapse(returnFocus: false);
            else Shake();
        };
        return join;
    }

    private DockPanel MeetingRow(Meeting meeting, DateTime now)
    {
        var when = meeting.IsAllDay ? meeting.Start.Date > now.Date ? T("Yarın", "Tomorrow") : T("Bugün", "Today") : meeting.Start <= now ? T("Şimdi", "Now") : ReminderParser.Describe(meeting.Start, now);
        return AgendaRow(when, ColourOf(meeting.Calendar), meeting.Title, JoinButton(meeting));
    }

    // ---- Bağlama ----

    private void ShowCalendarStatus()
    {
        var names = string.Join(", ", _settings.Calendars.Select(c => c.Name));
        CalendarButton.Content = names.Length > 0 ? T("Düzenle", "Edit") : T("Bağla", "Connect");
        CalendarStatus.Text = names.Length > 0 ? names : T("Google ve Outlook'u adada gör", "See Google and Outlook here");
    }

    private void OnCalendarClick(object sender, RoutedEventArgs e)
    {
        Open(View.Calendar);
        CalendarInput.Focus();
    }

    private void PrepareCalendars()
    {
        CalendarInput.Clear();
        CalendarError.Visibility = Visibility.Collapsed;
        CalendarConnect.Content = T("Bağla", "Connect");
        // Bağlı olmayan hesabın adımları hazır gelsin.
        (_settings.Calendars.Any(c => c.Name.StartsWith("Google")) && !_settings.Calendars.Any(c => c.Name.StartsWith("Outlook")) ? OutlookChoice : GoogleChoice).IsChecked = true;
        ShowCalendarSteps();
        ShowCalendarList();
    }

    private void OnCalendarKindClick(object sender, RoutedEventArgs e)
    {
        ShowCalendarSteps();
        Resize();
    }

    private void ShowCalendarSteps() => CalendarSteps.Text = OutlookChoice.IsChecked == true
        ? T("1. Sayfayı aç. Outlook'ta Ayarlar > Takvim > Paylaşılan takvimler açılır.\n2. \"Takvim yayımla\" bölümünde takvimini ve tüm ayrıntıları seç, Yayımla'ya bas.\n3. Çıkan ICS bağlantısını kopyala ve buraya yapıştır.",
            "1. Open the page. It leads to Settings > Calendar > Shared calendars in Outlook.\n2. Under \"Publish a calendar\" choose your calendar and all details, then Publish.\n3. Copy the ICS link and paste it here.")
        : T("1. Sayfayı aç ve soldan takvimini seç.\n2. En alttaki \"iCal biçiminde gizli adres\" satırını kopyala.\n3. Buraya yapıştır.",
            "1. Open the page and choose your calendar on the left.\n2. Copy the \"Secret address in iCal format\" line at the bottom.\n3. Paste it here.");

    private void OnCalendarPageClick(object sender, RoutedEventArgs e)
    {
        var page = OutlookChoice.IsChecked == true ? "https://outlook.live.com/mail/options/calendar/SharedCalendars" : "https://calendar.google.com/calendar/r/settings";
        if (!TryStart(new(page) { UseShellExecute = true })) Shake();
    }

    private void ShowCalendarList()
    {
        CalendarList.Children.Clear();
        CalendarAdd.Visibility = CalendarConnect.Visibility = _settings.Calendars.Count < MostCalendars ? Visibility.Visible : Visibility.Collapsed;
        foreach (var source in _settings.Calendars)
        {
            var remove = CloseButton(T("Takvimi kaldır", "Remove calendar"));
            DockPanel.SetDock(remove, Dock.Right);
            remove.Click += (_, _) => RemoveCalendar(source);
            var status = _calendars.TryGetValue(source.Name, out var read) ? T($"Son okuma {read.At:HH:mm}", $"Last read {read.At:HH:mm}") : T("Henüz ulaşılamadı", "Not reached yet");
            CalendarList.Children.Add(new DockPanel
            {
                Children =
                {
                    remove, Dot(ColourOf(source.Name)),
                    new TextBlock { Text = source.Name, Margin = new Thickness(9, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = status, FontSize = 12, Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center },
                },
            });
        }
    }

    private Border Dot(string colour) => new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = (Brush)FindResource(colour), VerticalAlignment = VerticalAlignment.Center };

    private void RemoveCalendar(CalendarSource source)
    {
        _settings.Calendars.Remove(source);
        _settings.Save();
        _calendars.Remove(source.Name);
        if (_settings.Calendars.Count == 0)
        {
            _calendarRefresh.Stop();
            _announced.Clear();
        }

        ShowCalendarList();
        ShowCalendar();
    }

    private void OnCalendarCancelClick(object sender, RoutedEventArgs e) => Open(View.Month);
    private void OnCalendarConnectClick(object sender, RoutedEventArgs e) => ConnectCalendar();

    private void OnCalendarKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !CalendarConnect.IsEnabled) return;
        e.Handled = true;
        ConnectCalendar();
    }

    private static bool IsSafe(Uri address) => address.Scheme == Uri.UriSchemeHttps
#if DEMO
        || address.IsLoopback // Örnek takvimleri bu bilgisayardan okuyabilmek için.
#endif
        ;

    private async void ConnectCalendar()
    {
        var address = CalendarInput.Text.Trim();
        if (address.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) address = "https://" + address[9..];
        string? problem = null;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !IsSafe(uri)) problem = T("Adres https:// ile başlamalı.", "The address must start with https://");
        else if (_settings.Calendars.Any(c => Unprotect(c.Address) == address)) problem = T("Bu takvim zaten bağlı.", "This calendar is already connected.");
        else
        {
            CalendarConnect.IsEnabled = false;
            CalendarConnect.Content = T("Bağlanıyor…", "Connecting…");
            try
            {
                var name = CalendarFeed.NameFor(uri, [.. _settings.Calendars.Select(c => c.Name)]);
                var read = await DownloadAsync(address, name, null);
                _settings.Calendars.Add(new(name, Protect(address)));
                _settings.Save();
                _calendars[name] = read;
                _calendarRefresh.Start();
                ShowCalendar();
                if (_view == View.Calendar) Open(View.Month);
            }
            catch (FormatException)
            {
                problem = OutlookChoice.IsChecked == true
                    ? T("Bu adres takvim vermiyor. HTML değil, ICS bağlantısını kopyaladığından emin ol.", "This address is not a calendar. Make sure you copied the ICS link, not the HTML one.")
                    : T("Bu adres takvim vermiyor. \"iCal biçiminde gizli adres\" satırını kopyaladığından emin ol.", "This address is not a calendar. Make sure you copied the \"Secret address in iCal format\" line.");
            }
            catch (Exception e) when (IsCalendarFault(e) || e is CryptographicException)
            {
                problem = T("Takvime ulaşılamadı. Adresi ve internet bağlantını kontrol et.", "The calendar could not be reached. Check the address and your internet connection.");
            }
            finally
            {
                CalendarConnect.IsEnabled = true;
                CalendarConnect.Content = T("Bağla", "Connect");
            }
        }

        if (problem is null) return;
        CalendarError.Text = problem;
        CalendarError.Visibility = Visibility.Visible;
        Resize();
        Shake();
    }

    // Gizli adresi bilen herkes takvimi okuyabilir; bu yüzden ayar dosyasında açık yazılmaz.
    private static string Protect(string text) => Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));

    private static string? Unprotect(string? text)
    {
        if (text is null) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null; // Ayarlar başka bilgisayardan kopyalanmış; yeniden bağlamak gerekir.
        }
    }
}
