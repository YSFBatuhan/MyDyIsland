using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Dosya rafı ve son kopyalananlar.</summary>
public partial class IslandWindow
{
    private readonly DispatcherTimer _dragLeave = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly ClipHistory _clips = new();
    private readonly Dictionary<string, BitmapSource> _shelfIcons = new(StringComparer.OrdinalIgnoreCase);
    private const int ShelfColumns = 5;
    private bool _draggingOut, _openedByDrag, _watchingClips;
    private Point _shelfPress;
    private bool _shelfPressed;

    private void PrepareShelf()
    {
        _dragLeave.Tick += (_, _) => EndDragOver();
        _searchDelay.Tick += async (_, _) => await SearchAsync();
        MakeDraggable(ShelfAll, () => _settings.Shelf.ToArray(), null);
    }

    // ---- Rafa bırakma ----

    private void OnIslandDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) && _view is View.Note) return; // Sürüklenen yazıyı not kutusu alır.
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (_draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop) || _picking || _view is View.Setup or View.Alert or View.Capture or View.Connect) return;
        e.Effects = ShelfEffect(e);
        _dragLeave.Stop();
        if (_view == View.Shelf) return;
        _openedByDrag = !IsOpen;
        Open(View.Shelf, takeFocus: false);
    }

    /// <summary>
    /// Asla "taşıma" bildirmeyiz: kaynak program (örneğin Dosya Gezgini) taşındı sanıp dosyanın aslını silerdi.
    /// Dosya yerinde kaldığı için doğrusu "bağlantı"dır; bazı programlar yalnızca kopyaya izin verir.
    /// </summary>
    private static DragDropEffects ShelfEffect(DragEventArgs e) =>
        e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;

    private void OnIslandDragLeave(object sender, DragEventArgs e) => _dragLeave.Start(); // Parçalar arasında geçerken de gelir; bekleyip anlarız.

    private void EndDragOver()
    {
        _dragLeave.Stop();
        if (_openedByDrag && _view == View.Shelf) Collapse(returnFocus: false);
        _openedByDrag = false;
    }

    private void OnIslandDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        _dragLeave.Stop();
        if (_draggingOut || _view != View.Shelf) return;
        e.Effects = ShelfEffect(e);
        var (added, refused) = Shelf.Add(_settings.Shelf, paths);
        if (added > 0) _settings.Save();
        ShowShelf();
        if (refused > 0) ShelfStatus.Text = T($"Raf doldu, {refused} dosya eklenemedi. En çok {Shelf.Capacity} dosya durur.", $"The shelf is full, {Files(refused)} left out. It holds {Shelf.Capacity} files.");
        Resize();
        if (!_openedByDrag) return;
        _openedByDrag = false;
        Collapse(returnFocus: false);
        if (refused > 0) ShowPeek(new("full", "IconShelf", "Error", T($"Raf doldu, {refused} dosya eklenemedi", $"Shelf full, {Files(refused)} left out"), 3.5));
        else ShowPeek(new("saved", "IconCheck", "Done", added == 1 ? T("Rafa eklendi", "Added to shelf") : added == 0 ? T("Zaten rafta", "Already on the shelf") : T($"{added} dosya rafa eklendi", $"{added} files added to shelf"), 2.5));
    }

    // ---- Raftan alma ----

    private void ShowShelfCount() => ShelfTabText.Text = _settings.Shelf.Count == 0 ? T("Raf", "Shelf") : T("Raf", "Shelf") + $" {_settings.Shelf.Count}";

    private void ShowShelf()
    {
        ShowShelfCount();
        var isEmpty = _settings.Shelf.Count == 0;
        ShelfEmpty.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        ShelfActions.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
        ShelfAll.Visibility = _settings.Shelf.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShelfStatus.Text = T("Almak için sürükle, açmak için tıkla", "Drag to take out, click to open");
        foreach (var gone in _shelfIcons.Keys.Except(_settings.Shelf, StringComparer.OrdinalIgnoreCase).ToList()) _shelfIcons.Remove(gone);
        ShowLastDownload();
        ShelfItems.Children.Clear();
        foreach (var path in _settings.Shelf) ShelfItems.Children.Add(ShelfTile(path));
        ShowClips();
    }

    private Grid ShelfTile(string path)
    {
        var picture = new Image { Width = 44, Height = 44, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        var label = new TextBlock
        {
            Text = name.Length > 0 ? name : path, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
        };
        var remove = CloseButton(T("Raftan çıkar", "Remove from shelf"));
        remove.HorizontalAlignment = HorizontalAlignment.Right;
        remove.VerticalAlignment = VerticalAlignment.Top;
        remove.Visibility = Visibility.Hidden;
        remove.Click += (_, _) => TakeOff([path]);
        var body = new Border
        {
            Background = Brushes.Transparent, CornerRadius = new(12), Padding = new(8, 10, 8, 8), Cursor = Cursors.Hand, ToolTip = path,
            Child = new StackPanel { Children = { picture, label } },
        };
        var tile = new Grid { Width = 113, Children = { body, remove } };
        tile.MouseEnter += (_, _) => (body.Background, remove.Visibility) = ((Brush)FindResource("Surface"), Visibility.Visible);
        tile.MouseLeave += (_, _) => (body.Background, remove.Visibility) = (Brushes.Transparent, Visibility.Hidden);
        MakeDraggable(body, () => [path], () => OpenShelfItem(path));
        LoadPicture(path, picture, tile);
        return tile;
    }

    private async void LoadPicture(string path, Image picture, Grid tile)
    {
        if (_shelfIcons.TryGetValue(path, out var known)) picture.Source = known;
        // Çıkarılmış disk ya da kopuk ağ klasörü uzun sürebilir; bu yüzden arayüzün dışında bakılır.
        var (exists, icon) = await ShellIcons.RunAsync(() => (File.Exists(path) || Directory.Exists(path), known ?? ShellIcons.ReadFile(path, 88)));
        if (icon is not null) picture.Source = _shelfIcons[path] = icon;
        if (exists) return;
        tile.Opacity = 0.4;
        ((FrameworkElement)tile.Children[0]).ToolTip = path + T("\nDosya artık burada değil", "\nThe file is no longer here");
    }

    /// <summary>Basılı tutup çekince dosyalar sürüklenir, çekmeden bırakınca click çalışır.</summary>
    private void MakeDraggable(FrameworkElement element, Func<string[]> paths, Action? click)
    {
        element.PreviewMouseLeftButtonDown += (_, e) => (_shelfPress, _shelfPressed) = (e.GetPosition(this), true);
        element.PreviewMouseMove += (_, e) =>
        {
            if (!_shelfPressed || e.LeftButton != MouseButtonState.Pressed) return;
            var moved = e.GetPosition(this) - _shelfPress;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _shelfPressed = false;
            DragOut(element, paths());
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (!_shelfPressed) return;
            _shelfPressed = false;
            click?.Invoke();
        };
    }

    private void DragOut(FrameworkElement source, string[] paths)
    {
        var present = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
        if (present.Length == 0)
        {
            Shake();
            return;
        }

        _draggingOut = true;
        try
        {
            // Yalnızca kopyaya izin verilir; dosyanın aslı hiçbir zaman yerinden oynamaz.
            var result = DragDrop.DoDragDrop(source, new DataObject(DataFormats.FileDrop, present), DragDropEffects.Copy);
            if (result != DragDropEffects.None) TakeOff(present);
        }
        catch (COMException)
        {
            Shake(); // Karşı program bırakmayı yarıda kesti; dosya rafta kalır.
        }
        finally
        {
            _draggingOut = false;
        }

        RefreshClock(); // Sürüklerken bekleyen hatırlatma varsa şimdi çıkar.
        if (!IsActive && !Island.IsMouseOver && _view == View.Shelf) Collapse(returnFocus: false);
    }

    private void TakeOff(string[] paths)
    {
        _settings.Shelf.RemoveAll(paths.Contains);
        _settings.Save();
        ShowShelf();
        if (_view == View.Shelf) Resize();
    }

    private void OpenShelfItem(string path)
    {
        if (TryStart(new(path) { UseShellExecute = true })) Collapse(returnFocus: false);
        else Shake();
    }

    private void OnShelfClearClick(object sender, RoutedEventArgs e) => TakeOff([.. _settings.Shelf]);

    // ---- Son kopyalananlar ----

    private void WatchClipboard(bool on)
    {
        if (on == _watchingClips) return;
        _watchingClips = on;
        if (on) Native.AddClipboardFormatListener(_handle);
        else
        {
            Native.RemoveClipboardFormatListener(_handle);
            _clips.Clear();
        }
    }

    private async void ReadClip()
    {
        for (var attempt = 0; attempt < 3 && _watchingClips; attempt++)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data is null || IsPrivate(data)) return;
                if (data.GetData(DataFormats.UnicodeText) is string text) _clips.Add(text);
                if (_view == View.Shelf)
                {
                    ShowClips();
                    Resize();
                }

                return;
            }
            catch (COMException)
            {
                await Task.Delay(60); // Pano o an başka programda açık.
            }
        }
    }

    /// <summary>Şifre programları kopyaladıklarını bu işaretlerle "geçmişe alma" diye bildirir.</summary>
    private static bool IsPrivate(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return true;
        return data.GetDataPresent("CanIncludeInClipboardHistory")
            && data.GetData("CanIncludeInClipboardHistory") is MemoryStream flag && flag.ReadByte() == 0;
    }

    private void ShowClips()
    {
        ClipPanel.Visibility = _clips.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClipList.Children.Clear();
        // İki sıra dosya varken ada ekrana sığsın diye liste kısalır.
        foreach (var text in _clips.Items.Take(_settings.Shelf.Count > ShelfColumns ? 3 : ClipHistory.Capacity))
        {
            var button = new Button
            {
                Content = new TextBlock { Text = text.Trim().ReplaceLineEndings(" "), TextTrimming = TextTrimming.CharacterEllipsis },
                HorizontalContentAlignment = HorizontalAlignment.Left, Background = Brushes.Transparent, Padding = new(10, 6, 10, 6), Focusable = false,
                ToolTip = T("Kopyalamak için tıkla", "Click to copy"),
            };
            button.Click += (_, _) => CopyClip(text);
            ClipList.Children.Add(button);
        }
    }

    private void CopyClip(string text)
    {
        try
        {
            Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, text), copy: true);
        }
        catch (COMException)
        {
            Shake();
            return;
        }

        Collapse(returnFocus: true);
        ShowPeek(new("saved", "IconCheck", "Done", T("Kopyalandı", "Copied"), 2));
    }

    private void OnClipClearClick(object sender, RoutedEventArgs e)
    {
        _clips.Clear();
        ShowClips();
        Resize();
    }
}
