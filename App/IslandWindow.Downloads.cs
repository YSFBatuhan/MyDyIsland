using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Tarayıcıdan inen dosyayı haber verir. İndirilenler klasörünü Windows izler, ada yoklama yapmaz.</summary>
public partial class IslandWindow
{
    private const string DownloadPeek = "download";

    private FileSystemWatcher? _downloads;
    private string? _downloaded;

    private void WatchDownloads(bool on)
    {
        if (on == _downloads is not null) return;
        _downloads?.Dispose();
        _downloads = null;
        if (!on)
        {
            _downloaded = null;
            return;
        }

        if (Native.DownloadsFolder() is not { } folder || !Directory.Exists(folder)) return;
        try
        {
            _downloads = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
            _downloads.Renamed += (_, e) =>
            {
                if (Downloads.IsFinished(e.OldName, e.Name)) Dispatcher.BeginInvoke(() => OnDownloaded(e.FullPath));
            };
            _downloads.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Klasör izlenemiyor (örneğin kopuk ağ sürücüsü); ada geri kalanıyla çalışır.
            _downloads?.Dispose();
            _downloads = null;
        }
    }

    private void OnDownloaded(string path)
    {
        _downloaded = path;
        if (_view == View.Shelf)
        {
            ShowLastDownload();
            Resize();
        }

        if (Quiet) return;
        ShowPeek(new(DownloadPeek, "IconDownload", "Done", T("İndi: ", "Downloaded: ") + AudioDeviceName.Shorten(Path.GetFileName(path), 28), 6));
    }

    private void ShowLastDownload()
    {
        LastDownload.Visibility = _downloaded is null ? Visibility.Collapsed : Visibility.Visible;
        LastDownloadText.Text = T("Son inen: ", "Last download: ") + Path.GetFileName(_downloaded);
    }

    private void OnLastDownloadClick(object sender, RoutedEventArgs e) => Open(View.Download);

    private async void PrepareDownload()
    {
        if (_downloaded is not { } path) return;
        DownloadName.Text = Path.GetFileName(path);
        DownloadName.ToolTip = path;
        DownloadDetail.Text = T("İndirildi", "Downloaded");
        DownloadIcon.Source = null;
        var (size, icon) = await ShellIcons.RunAsync(() => (File.Exists(path) ? new FileInfo(path).Length : -1, ShellIcons.ReadFile(path, 88)));
        if (_view != View.Download || _downloaded != path) return;
        DownloadIcon.Source = icon;
        DownloadDetail.Text = size < 0 ? T("Dosya artık orada değil", "The file is no longer there") : Downloads.Size(size) + T(" · İndirilenler", " · Downloads");
    }

    private void OnDownloadOpenClick(object sender, RoutedEventArgs e)
    {
        if (_downloaded is { } path && TryStart(new(path) { UseShellExecute = true })) Collapse(returnFocus: false);
        else Shake();
    }

    private void OnDownloadFolderClick(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_downloaded) && TryStart(new("explorer.exe", $"/select,\"{_downloaded}\""))) Collapse(returnFocus: false);
        else Shake();
    }

    private void OnDownloadShelfClick(object sender, RoutedEventArgs e)
    {
        if (_downloaded is not { } path || !File.Exists(path))
        {
            Shake();
            return;
        }

        if (Shelf.Add(_settings.Shelf, [path]).Added > 0) _settings.Save();
        Open(View.Shelf);
    }

    private void OnDownloadPhoneClick(object sender, RoutedEventArgs e)
    {
        if (_downloaded is { } path) SendToPhone([path], DownloadDetail);
    }
}
