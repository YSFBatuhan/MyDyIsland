using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Takvim ekranı: bağlı bütün takvimler ve hatırlatmalar tek ayda.</summary>
public partial class IslandWindow
{
    private const int MonthRows = 5, DotsPerDay = 3;

    private DateTime _month, _day;

    private void PrepareMonth()
    {
        _day = DateTime.Today;
        _month = new(_day.Year, _day.Month, 1);
        ShowMonth();
    }

    private void OnMonthNextClick(object sender, RoutedEventArgs e) => TurnMonth(1);
    private void OnMonthPreviousClick(object sender, RoutedEventArgs e) => TurnMonth(-1);

    private void TurnMonth(int step)
    {
        _month = _month.AddMonths(step);
        _day = _month.Year == DateTime.Today.Year && _month.Month == DateTime.Today.Month ? DateTime.Today : _month;
        ShowMonth();
        Resize();
    }

    private void ShowMonth()
    {
        var today = DateTime.Today;
        var away = (_month.Year - today.Year) * 12 + _month.Month - today.Month;
        MonthPrevious.IsEnabled = away > -MonthsBack;
        MonthNext.IsEnabled = away < MonthsAhead;
        MonthTitle.Text = Capital(_month.ToString("MMMM yyyy", Culture));

        var days = CalendarFeed.MonthDays(_month);
        WeekDays.Children.Clear();
        foreach (var day in days.Take(7))
            WeekDays.Children.Add(new TextBlock { Text = day.ToString("ddd", Culture), FontSize = 11, Foreground = (Brush)FindResource("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 3) });

        MonthDays.Children.Clear();
        foreach (var day in days) MonthDays.Children.Add(DayCell(day, today));
        ShowDayEvents();

        MonthLegend.Children.Clear();
        foreach (var source in _settings.Calendars)
        {
            var dot = Dot(ColourOf(source.Name));
            MonthLegend.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0),
                Children = { dot, new TextBlock { Text = source.Name, FontSize = 12, Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
            });
        }

        var add = new Button
        {
            Content = new TextBlock { Text = _settings.Calendars.Count == 0 ? T("Google ya da Outlook bağla", "Connect Google or Outlook") : T("Takvim ekle", "Add calendar"), FontSize = 12 },
            Focusable = false, Padding = new Thickness(10, 4, 10, 4),
        };
        add.Click += OnCalendarClick;
        MonthLegend.Children.Add(add);
    }

    private Button DayCell(DateTime day, DateTime today)
    {
        var number = new TextBlock
        {
            Text = day.Day.ToString(Culture), HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = day == today ? FontWeights.Bold : FontWeights.Normal,
            Foreground = (Brush)FindResource(day == _day ? "OnInk" : day == today ? "Record" : "Ink"),
        };
        var dots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 5, Margin = new Thickness(0, 1, 0, 0) };
        var colours = _meetings.Where(m => m.IsOn(day)).Select(m => ColourOf(m.Calendar)).Concat(_settings.Reminders.Where(r => r.When.Date == day).Select(_ => "Time"));
        foreach (var colour in colours.Distinct().Take(DotsPerDay))
            dots.Children.Add(new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(1, 0, 1, 0), Background = (Brush)FindResource(colour) });
        var cell = new Button
        {
            Content = new StackPanel { Children = { number, dots } }, Focusable = false, Padding = new Thickness(0, 3, 0, 3), Margin = new Thickness(1),
            Background = day == _day ? (Brush)FindResource("Ink") : Brushes.Transparent, Opacity = day.Month == _month.Month ? 1 : 0.4,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(cell, day.ToString("d MMMM dddd", Culture));
        cell.Click += (_, _) =>
        {
            _day = day;
            ShowMonth();
            Resize();
        };
        return cell;
    }

    private void ShowDayEvents()
    {
        var now = DateTime.Now;
        MonthDayTitle.Text = _day == now.Date ? T("Bugün", "Today") : _day == now.Date.AddDays(1) ? T("Yarın", "Tomorrow") : _day.ToString("d MMMM dddd", Culture);
        MonthEvents.Children.Clear();
        var rows = _meetings.Where(m => m.IsOn(_day))
            .Select(m => (When: m.IsAllDay || m.Start < _day ? _day : m.Start, Row: (Func<UIElement>)(() =>
                AgendaRow(m.IsAllDay || m.Start < _day ? T("Tüm gün", "All day") : m.Start.ToString("HH:mm"), ColourOf(m.Calendar), m.Title, m.End > now ? JoinButton(m) : null, 60))))
            .Concat(_settings.Reminders.Where(r => r.When.Date == _day).Select(r => (r.When, Row: (Func<UIElement>)(() => AgendaRow(r.When.ToString("HH:mm"), "Time", r.Text, null, 60)))))
            .OrderBy(r => r.When).ToList();
        foreach (var (_, row) in rows.Take(MonthRows)) MonthEvents.Children.Add(row());
        if (rows.Count > MonthRows) MonthEvents.Children.Add(Small(T($"ve {rows.Count - MonthRows} tane daha", $"and {rows.Count - MonthRows} more")));
        if (rows.Count == 0) MonthEvents.Children.Add(new TextBlock { Text = T("Bu günde bir şey yok.", "Nothing on this day."), Foreground = (Brush)FindResource("Muted"), Margin = new Thickness(0, 4, 0, 0) });
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Culture) + text[1..];
}
