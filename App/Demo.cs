#if DEMO
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

public partial class IslandWindow
{
    /// <summary>Gerçek donanım olmadan kısa bilgileri sırayla gösterir (yalnızca -p:Demo=true derlemesinde, "bilgi" ve "takvim" parametreleriyle).</summary>
    partial void RunDemo()
    {
        if (Environment.GetCommandLineArgs().Contains("takvim"))
        {
            // "sakin": toplantı uyarısı araya girmesin.
            var start = DateTime.Now.AddMinutes(Environment.GetCommandLineArgs().Contains("sakin") ? 95 : 5).AddSeconds(25);
            Dispatcher.BeginInvoke(() =>
            {
                var today = DateTime.Today;
                Meeting[] google =
                [
                    new(today, today.AddDays(1), true, T("Yılbaşı hazırlığı", "New Year shopping"), null) { Calendar = "Google" },
                    new(start, start.AddHours(1), false, T("Ekip toplantısı", "Team meeting"), "https://meet.google.com/abc-defg-hij") { Calendar = "Google" },
                    new(today.AddDays(2).AddHours(18), today.AddDays(2).AddHours(19), false, T("Spor", "Gym"), null) { Calendar = "Google" },
                    new(today.AddDays(8), today.AddDays(9), true, T("Yılbaşı", "New Year"), null) { Calendar = "Google" },
                ];
                Meeting[] outlook =
                [
                    new(today.AddDays(1).AddHours(10), today.AddDays(1).AddHours(11), false, T("Proje sunumu", "Project demo"), "https://teams.microsoft.com/meet/123") { Calendar = "Outlook" },
                    new(today.AddDays(2).AddHours(14), today.AddDays(2).AddHours(15), false, T("Haftalık görüşme", "Weekly call"), null) { Calendar = "Outlook" },
                    new(today.AddDays(5), today.AddDays(8), true, T("İzin", "Day off"), null) { Calendar = "Outlook" },
                ];
                _settings.Calendars = [new("Google", ""), new("Outlook", "")];
                (_calendars["Google"], _calendars["Outlook"]) = (new(google, "", DateTime.Now), new(outlook, "", DateTime.Now));
                ShowCalendar();
            }, DispatcherPriority.Background);
        }

        if (!Environment.GetCommandLineArgs().Contains("bilgi")) return;
        var step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        timer.Tick += async (_, _) =>
        {
            switch (step++)
            {
                case 2:
                    foreach (var level in new[] { 0.45, 0.5, 0.55, 0.6 })
                    {
                        ShowInfo(new("volume", "IconSpeaker", "Ink", "", 1.6, level));
                        await Task.Delay(120);
                    }
                    break;
                case 3: ShowInfo(new("volume", "IconMuted", "Ink", "", 1.6, 0)); break;
                case 4: ShowInfo(new("device", "IconHeadphones", "Ink", "AirPods Pro", 2.6)); break;
                case 5: ShowInfo(new("power", "IconBolt", "Done", "Şarj oluyor %64", 2.6)); break;
                case 6: ShowInfo(new("power", "IconBattery", "Error", "Pil azaldı %20", 5)); timer.Stop(); break;
            }
        };
        timer.Start();
    }
}
#endif
