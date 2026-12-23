using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Görüntü ve videoları klasörlere ayırma. Klasör, çekim anında öndeki programdan bulunur; adadan değiştirilince o program için hatırlanır.</summary>
public partial class IslandWindow
{
    private const int FolderChoices = 6;

    /// <summary>Suggested, seçimin hangi program için hatırlanacağını belirler; program bilinmiyorsa boştur.</summary>
    private sealed record CapturePlace(string Suggested, string Folder);

    private CapturePlace _place = new("", "");
    private IReadOnlyList<string> _folders = [];

    private static string[] CaptureRoots => [FolderFor(Environment.SpecialFolder.MyPictures), FolderFor(Environment.SpecialFolder.MyVideos)];

    private Task<CapturePlace> FindPlaceAsync(nint window)
    {
        if (!_settings.SortCaptures || window == 0) return Task.FromResult(new CapturePlace("", ""));
        var chosen = new Dictionary<string, string>(_settings.CaptureFolders);
        return Task.Run(() =>
        {
            var suggested = "";
            try
            {
                if (Native.ProgramOf(window) is { } program) suggested = PlaceOf(program, window);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Program okunamadıysa çekim ana klasöre gider.
            }

            return new CapturePlace(suggested, chosen.GetValueOrDefault(suggested, CaptureFolders.Localize(suggested)));
        });
    }

    /// <summary>"Oyun/GTA V", "Tarayıcı/Chrome" gibi; hem çekimlerin klasörü hem sayılan sürenin adı.</summary>
    private static string PlaceOf(string program, nint window) =>
        CaptureFolders.Suggest(program, FileVersionInfo.GetVersionInfo(program).FileDescription, Native.TitleOf(window), IsKnownGame(program));

    /// <summary>Windows'un Oyun Çubuğu, tanıdığı oyunların listesini burada tutar.</summary>
    private static bool IsKnownGame(string program)
    {
        using var games = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        if (games is null) return false;
        foreach (var name in games.GetSubKeyNames())
        {
            using var game = games.OpenSubKey(name);
            if (program.Equals(game?.GetValue("MatchedExeFullPath") as string, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    private void ShowPlace()
    {
        CaptureFolderText.Text = _place.Folder.Length == 0 ? T("Klasör seç", "Choose folder") : _place.Folder.Replace("/", " › ");
        CaptureFolder.ToolTip = _place.Folder.Length == 0 ? T("Klasör seç", "Choose folder") : T("Klasörü değiştir", "Change folder");
    }

    private void OnCaptureFolderClick(object sender, RoutedEventArgs e)
    {
        if (FolderHost.Visibility == Visibility.Visible)
        {
            CloseFolders();
            return;
        }

        _folders = CaptureFolders.Existing(CaptureRoots);
        FolderHost.Visibility = Visibility.Visible;
        CaptureButtons.Visibility = Visibility.Collapsed;
        FolderInput.Text = _place.Folder;
        ShowFolders("");
        Resize();
        Activate();
        FolderInput.Focus();
        FolderInput.SelectAll();
    }

    private void CloseFolders()
    {
        FolderHost.Visibility = Visibility.Collapsed;
        CaptureButtons.Visibility = Visibility.Visible;
        Resize();
    }

    private void OnFolderTextChanged(object sender, TextChangedEventArgs e)
    {
        FolderPlaceholder.Visibility = FolderInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (FolderHost.Visibility != Visibility.Visible || !FolderInput.IsKeyboardFocused) return;
        ShowFolders(FolderInput.Text);
        Resize();
    }

    private void ShowFolders(string filter)
    {
        var wanted = Folding.Fold(CaptureFolders.Clean(filter));
        FolderList.Children.Clear();
        foreach (var folder in _folders.Where(f => Folding.Fold(f).Contains(wanted)).Take(FolderChoices))
        {
            var button = new Button
            {
                Content = new TextBlock { Text = folder.Replace("/", " › "), FontSize = 12, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis },
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 6),
            };
            button.Click += (_, _) => ChooseFolder(folder);
            FolderList.Children.Add(button);
        }

        FolderList.Visibility = FolderList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFolderKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true; // Esc yalnızca klasör seçimini kapatsın, görüntü kaybolmasın.
        if (e.Key == Key.Enter) ChooseFolder(CaptureFolders.Clean(FolderInput.Text));
        else CloseFolders();
    }

    private void ChooseFolder(string folder)
    {
        try
        {
            // Video zaten diskte; hemen yeni yerine taşınır. Görüntü ise Kaydet'e basınca oraya yazılır.
            if (_video is { } video) _video = CaptureFolders.Move(video, CaptureFolders.PathIn(FolderFor(Environment.SpecialFolder.MyVideos), folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            CaptureStatus.Text = T("Video taşınamadı, eski yerinde duruyor. ", "The video could not be moved, it is still in its old folder. ") + e.Message;
            CaptureStatus.Visibility = Visibility.Visible;
            CloseFolders();
            Shake();
            return;
        }

        CaptureStatus.Visibility = Visibility.Collapsed;
        _place = _place with { Folder = folder };
        if (_place.Suggested.Length > 0)
        {
            if (folder == CaptureFolders.Localize(_place.Suggested)) _settings.CaptureFolders.Remove(_place.Suggested);
            else _settings.CaptureFolders[_place.Suggested] = folder;
            _settings.Save();
        }

        ShowPlace();
        CloseFolders();
    }
}
