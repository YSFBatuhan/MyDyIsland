using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MyDyIsland.Core;

namespace MyDyIsland;

public partial class IslandWindow
{
    private bool _hotkeyReady, _micKeyReady, _shotKeyReady, _recordKeyReady;

    private void PrepareSetup()
    {
        var obsidian = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obsidian", "obsidian.json");
        var vaults = ObsidianVaults.Find(obsidian);
        SetupHint.Text = vaults.Count > 0
            ? T("Obsidian kasalarını buldum. Notlar seçtiğin kasanın günlük notuna eklenir.", "Found your Obsidian vaults. Notes go into the daily note of the one you choose.")
            : T("Obsidian kasanı ya da herhangi bir klasörü seç. Her gün için bir not dosyası açılır.", "Choose your Obsidian vault or any folder. Each day gets its own note file.");
        SetupAutoStart.Visibility = _settings.NotesFolder is null ? Visibility.Visible : Visibility.Collapsed;

        VaultList.Children.Clear();
        foreach (var vault in vaults.Take(4))
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = Path.GetFileName(vault.TrimEnd('\\', '/')), FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock
            {
                Text = vault, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var button = new Button { Content = text, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6) };
            button.Click += (_, _) => UseFolder(vault);
            VaultList.Children.Add(button);
        }
    }

    private void UseFolder(string folder)
    {
        if (_settings.NotesFolder is null) SetAutoStart(SetupAutoStart.IsChecked == true);
        _settings.NotesFolder = folder;
        _settings.Save();
        Open(View.Note);
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Notların kaydedileceği klasör", "Folder for your notes") };
        _dialogOpen = true; // Klasör penceresi açılınca ada kapanmasın.
        var chosen = dialog.ShowDialog(this) == true;
        _dialogOpen = false;
        if (chosen) UseFolder(dialog.FolderName);
    }

    private void PrepareSettings()
    {
        FolderText.Text = _settings.NotesFolder ?? T("Henüz seçilmedi", "Not chosen yet");
        FolderText.ToolTip = _settings.NotesFolder;
        (_settings.Attached ? AttachedChoice : FloatingChoice).IsChecked = true;
        (_settings.Glass ? GlassChoice : PlainChoice).IsChecked = true;
        (_settings.Light ? LightChoice : DarkChoice).IsChecked = true;
        (Texts.IsEnglish ? EnglishChoice : TurkishChoice).IsChecked = true;
        AutoStartBox.IsChecked = Settings.StartsWithWindows;
        HoverBox.IsChecked = _settings.OpenOnHover;
        MusicBox.IsChecked = _settings.ShowMusic;
        InfoBox.IsChecked = _settings.ShowInfo;
        ClipBox.IsChecked = _settings.KeepClips;
        SortBox.IsChecked = _settings.SortCaptures;
        HideBox.IsChecked = _settings.HideFromSharing;
        DayBox.IsChecked = _settings.ShowDay;
        DownloadBox.IsChecked = _settings.ShowDownloads;
        UsageBox.IsChecked = _settings.CountUsage;
        ShowCalendarStatus();
        CaptureKeysText.Text = _micKeyReady && _shotKeyReady && _recordKeyReady ? "Ctrl + Alt + F6 / F7 / F8" : T("Bir kısayolu başka program kullanıyor", "Another app uses one of the shortcuts");
        ShowHotkey();
    }

    private void OnFeatureClick(object sender, RoutedEventArgs e)
    {
        _settings.OpenOnHover = HoverBox.IsChecked == true;
        _settings.ShowMusic = MusicBox.IsChecked == true;
        _settings.ShowInfo = InfoBox.IsChecked == true;
        _settings.KeepClips = ClipBox.IsChecked == true;
        _settings.SortCaptures = SortBox.IsChecked == true;
        _settings.ShowDay = DayBox.IsChecked == true;
        _settings.ShowDownloads = DownloadBox.IsChecked == true;
        _settings.CountUsage = UsageBox.IsChecked == true;
        _settings.Save();
        UpdateWatchers();
    }

    private void OnShapeClick(object sender, RoutedEventArgs e)
    {
        _settings.Attached = AttachedChoice.IsChecked == true;
        _settings.Save();
        _attach.To(_settings.Attached ? 1 : 0);
        StartMotion();
    }

    private void ShowHotkey()
    {
        HotkeyButton.Content = Hotkey.Presets[Math.Clamp(_settings.Hotkey, 0, Hotkey.Presets.Length - 1)].Label;
        HotkeyStatus.Text = _hotkeyReady ? T("Değiştirmek için tıkla", "Click to change") : T("Başka program kullanıyor, tıklayıp değiştir", "Used by another app, click to change");
        HotkeyStatus.Foreground = (Brush)FindResource(_hotkeyReady ? "Muted" : "Error");
    }

    private void OnChangeFolderClick(object sender, RoutedEventArgs e) => Open(View.Setup);

    private void OnHotkeyClick(object sender, RoutedEventArgs e)
    {
        _settings.Hotkey = (_settings.Hotkey + 1) % Hotkey.Presets.Length;
        _settings.Save();
        RegisterHotkey();
        ShowHotkey();
    }

    private void OnAutoStartClick(object sender, RoutedEventArgs e)
    {
        SetAutoStart(AutoStartBox.IsChecked == true);
        AutoStartBox.IsChecked = Settings.StartsWithWindows;
    }

    private static void SetAutoStart(bool enabled)
    {
        try
        {
            Settings.StartsWithWindows = enabled;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Şirket politikası engelleyebilir; ada yine de çalışır, ayar ekranı gerçek durumu gösterir.
        }
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Application.Current.Shutdown();
}
