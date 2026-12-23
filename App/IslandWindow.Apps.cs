using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Telefonun bir uygulamasını, telefonun kendi ekranından ayrı bir ekranda açma.</summary>
public partial class IslandWindow
{
    private const int MostPhoneApps = 6, RememberedPhoneApps = 6;

    private string? _phoneAppsOf;
    private IReadOnlyList<PhoneApp> _phoneApps = [], _shownPhoneApps = [];

    private void OnMirrorAppsClick(object sender, RoutedEventArgs e) => Open(View.Apps);

    private async void PrepareApps()
    {
        AppsInput.Clear();
        AppsBack.Visibility = _separateApp is null ? Visibility.Collapsed : Visibility.Visible;
        ShowPhoneApps();
        if (_mirror.Serial is not { } serial || _phoneAppsOf == serial) return;

        // Liste bağlantı başına bir kez okunur; telefon adları tek tek topladığı için yavaştır.
        _phoneApps = [];
        AppsPlaceholder.Text = T("Uygulamalar telefondan okunuyor…", "Reading the apps from the phone…");
        try
        {
            var found = await PhoneMirror.ReadAppsAsync(serial, CancellationToken.None);
            if (_mirror.Serial != serial) return;
            _phoneApps = found;
            if (found.Count > 0) _phoneAppsOf = serial;
        }
        catch (Exception problem) when (problem is Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            Settings.LogProblem("scrcpy", problem.ToString());
        }

        if (_view != View.Apps) return;
        ShowPhoneApps();
        if (_phoneApps.Count == 0) AppsPlaceholder.Text = T("Uygulamalar okunamadı, paneli yeniden aç", "Could not read the apps, open this again");
        Resize();
    }

    private void OnAppsTextChanged(object sender, TextChangedEventArgs e)
    {
        AppsPlaceholder.Visibility = AppsInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPhoneApps();
        if (_view == View.Apps) Resize();
    }

    private void OnAppsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _shownPhoneApps.Count == 0 || AppsInput.Text.Trim().Length == 0) return;
        e.Handled = true;
        OpenSeparately(_shownPhoneApps[0]);
    }

    /// <summary>Arama boşken son kullanılanlar, sonra alfabetik sırayla diğerleri.</summary>
    private void ShowPhoneApps()
    {
        AppsPlaceholder.Text = T("Uygulama ara", "Search apps");
        _shownPhoneApps = AppsInput.Text.Trim().Length > 0
            ? QuickSearch.Rank(_phoneApps, a => a.Name, AppsInput.Text, MostPhoneApps)
            : [.. _phoneApps.OrderBy(a => _settings.PhoneApps.IndexOf(a.Package) is >= 0 and var place ? place : int.MaxValue).Take(MostPhoneApps)];
        AppsList.Children.Clear();
        foreach (var app in _shownPhoneApps)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = app.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = AppsInput.Text.Length > 0 && app == _shownPhoneApps[0] ? (Brush)FindResource("SurfaceHover") : Brushes.Transparent,
            };
            button.Click += (_, _) => OpenSeparately(app);
            AppsList.Children.Add(button);
        }
    }

    private void OpenSeparately(PhoneApp app)
    {
        if (_mirror.Serial is not { } serial) return;
        _settings.PhoneApps.Remove(app.Package);
        _settings.PhoneApps.Insert(0, app.Package);
        if (_settings.PhoneApps.Count > RememberedPhoneApps) _settings.PhoneApps.RemoveRange(RememberedPhoneApps, _settings.PhoneApps.Count - RememberedPhoneApps);
        _settings.Save();
        ShowPhone(serial, app);
        Open(View.Mirror, takeFocus: false);
    }

    private void OnAppsBackClick(object sender, RoutedEventArgs e)
    {
        if (_mirror.Serial is { } serial) ShowPhone(serial, null);
        Open(View.Mirror, takeFocus: false);
    }
}
