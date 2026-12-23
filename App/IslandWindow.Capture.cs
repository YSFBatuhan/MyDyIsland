using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Ekran görüntüsü ve video kayıt. Hiçbiri beklerken çalışmaz; ekran kartı kitaplığı da ilk kayıtta yüklenir.</summary>
public partial class IslandWindow
{
    private ScreenRecorder? _recorder;
    private DateTime _recordStarted;
    private bool _picking;
    private BitmapSource? _shot;
    private string? _video;

    private bool Recording => _recorder is not null;

    private static string FolderFor(Environment.SpecialFolder place) => Path.Combine(Environment.GetFolderPath(place), "MyDyIsland");
    private static string FileNameFor(string kind, string extension) => $"{kind} {DateTime.Now:yyyy-MM-dd HH.mm.ss}{extension}";

    private void OnShotClick(object sender, RoutedEventArgs e) => TakeShot();
    private void OnRecordClick(object sender, RoutedEventArgs e) => ToggleRecording();

    // ---- Ekran görüntüsü ----

    private async void TakeShot()
    {
        if (_picking) return;
        await PickAreaAsync(forVideo: false, async (picker, area, place) =>
        {
            _place = await place;
            _shot = picker.Crop(area);
            _video = null;
            Show();
            Reposition();
            ShowCapture();
            var center = Island.PointToScreen(new Point(Island.ActualWidth / 2, 60));
            await picker.FlyAsync(_shot, area, center);
        });
        if (_view != View.Capture) return;
        RememberWindow();
        Activate();
    }

    /// <summary>Adayı gizler, ekranı dondurup alan seçtirir, sonra adayı geri getirir.</summary>
    private async Task PickAreaAsync(bool forVideo, Func<ScreenPicker, PixelRect, Task<CapturePlace>, Task> onPicked)
    {
        _picking = true;
        if (!IsActive) RememberWindow();
        var previous = _previousWindow != 0 ? _previousWindow : _lastWindow;
        var place = FindPlaceAsync(previous);
        ScreenPicker? picker = null;
        try
        {
            // Ada fotoğrafa girmesin: hem yakalamadan çıkar hem gizle, sonra ekranın yenilenmesini bekle.
            ApplyHiding();
            Hide();
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            await Task.Delay(60);
            Native.WaitForScreen();
            picker = new ScreenPicker(forVideo ? _settings : null, (Brush)FindResource(forVideo ? "Record" : "Note"));
            if (await picker.PickAsync() is { } area) await onPicked(picker, area, place);
        }
        catch (Exception e) when (e is ExternalException or InvalidOperationException or OutOfMemoryException)
        {
            Show();
            ShowPeek(new("error", "IconCamera", "Error", T("Ekran okunamadı", "Screen could not be read"), 3));
        }
        finally
        {
            picker?.Close();
            _picking = false;
            ApplyHiding();
            if (!IsVisible) Show();
            Reposition();
            RefreshClock();
            if (previous != 0 && previous != _handle) Native.SetForegroundWindow(previous);
        }
    }

    private void ShowCapture()
    {
        var isVideo = _video is not null;
        CaptureThumb.Background = _shot is not null ? new ImageBrush(_shot) { Stretch = Stretch.UniformToFill } : (Brush)FindResource("Surface");
        CaptureThumbIcon.Visibility = isVideo ? Visibility.Visible : Visibility.Collapsed;
        CaptureTitle.Text = isVideo ? T("Kayıt hazır", "Recording ready") : T("Ekran görüntüsü", "Screenshot");
        CaptureDetail.Text = isVideo ? _videoDetail : $"{_shot!.PixelWidth} × {_shot.PixelHeight}";
        CapturePrimary.Content = isVideo ? T("Aç", "Open") : T("Kopyala", "Copy");
        CaptureSave.Content = isVideo ? T("Klasörü aç", "Open folder") : T("Kaydet", "Save");
        CaptureNote.IsEnabled = _settings.NotesFolder is not null;
        CaptureStatus.Visibility = FoundTextHost.Visibility = Visibility.Collapsed;
        CaptureSave.Visibility = CaptureFolder.Visibility = CaptureButtons.Visibility = Visibility.Visible;
        FolderHost.Visibility = Visibility.Collapsed;
        ShowPlace();
        CaptureText.Visibility = isVideo ? Visibility.Collapsed : Visibility.Visible;
        if (IsOpen) SetView(View.Compact);
        Open(View.Capture, takeFocus: false);
    }

    private string _videoDetail = "";

    private void OnCapturePrimaryClick(object sender, RoutedEventArgs e) => FinishCapture(_video is null ? T("Kopyalandı", "Copied") : null, () =>
    {
        if (HasFoundText) Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, FoundText.Text.Trim()), copy: true);
        else if (_video is null) Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap, _shot!), copy: true);
        else Process.Start(new ProcessStartInfo(_video) { UseShellExecute = true });
        return Task.CompletedTask;
    });

    private void OnCaptureNoteClick(object sender, RoutedEventArgs e) => FinishCapture(T("Nota eklendi", "Added to note"), async () =>
    {
        if (HasFoundText)
        {
            Notes.Append(NoteKind.Note, FoundText.Text.Trim(), DateTime.Now);
            return;
        }

        var (now, notes, video, shot) = (DateTime.Now, Notes, _video, _shot);
        var target = notes.AttachmentPath(video is null ? FileNameFor(T("Ekran", "Screenshot"), ".png") : Path.GetFileName(video), now);
        await Task.Run(() =>
        {
            if (video is null) SavePng(shot!, target);
            else File.Copy(video, target);
        });
        notes.Append(NoteKind.Note, $"![[{Path.GetFileName(target)}]]", now);
    });

    private void OnCaptureSaveClick(object sender, RoutedEventArgs e) => FinishCapture(_video is null ? SavedMessage : null, async () =>
    {
        if (_video is not null)
        {
            Process.Start("explorer.exe", $"/select,\"{_video}\"");
            return;
        }

        var (shot, folder) = (_shot!, _place.Folder);
        var path = Path.Combine(CaptureFolders.PathIn(FolderFor(Environment.SpecialFolder.MyPictures), folder), FileNameFor(T("Ekran", "Screenshot"), ".png"));
        await Task.Run(() => SavePng(shot, path));
    });

    private string SavedMessage => _place.Folder.Length == 0
        ? T("Kaydedildi", "Saved")
        : AudioDeviceName.Shorten(_place.Folder[(_place.Folder.LastIndexOf('/') + 1)..], 18) is var name ? T(name + " klasörüne kaydedildi", "Saved to " + name) : "";

    private void OnCaptureCloseClick(object sender, RoutedEventArgs e) => DropCapture(null);

    private async void FinishCapture(string? message, Func<Task> action)
    {
        CaptureButtons.IsEnabled = false;
        try
        {
            await action();
            DropCapture(message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException)
        {
            // Görüntü adada kalır, kullanıcı başka bir seçenek deneyebilir.
            CaptureStatus.Text = T("Olmadı, yeniden dene. ", "That did not work, try again. ") + e.Message;
            CaptureStatus.Visibility = Visibility.Visible;
            Resize();
            Shake();
        }
        finally
        {
            CaptureButtons.IsEnabled = true;
        }
    }

    private void DropCapture(string? message)
    {
        if (_view == View.Capture) Collapse(returnFocus: true);
        if (_afterAlert == View.Capture) _afterAlert = null;
        (_shot, _video) = (null, null);
        if (message is not null) ShowPeek(new("saved", "IconCheck", "Done", message, 2.2));
    }

    private static void SavePng(BitmapSource image, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var file = new FileStream(path, FileMode.CreateNew);
        encoder.Save(file);
    }

    // ---- Video kayıt ----

    private async void ToggleRecording()
    {
        if (_recorder is { } running)
        {
            running.Stop();
            return;
        }

        if (_picking) return;
        (nint Monitor, PixelRect Area, CapturePlace Place)? choice = null;
        await PickAreaAsync(forVideo: true, async (picker, area, place) =>
        {
            choice = (picker.MonitorHandle, area.ForVideo(picker.PixelWidth, picker.PixelHeight), await place);
        });
        if (choice is { } c) await RecordAsync(c.Monitor, c.Area, c.Place);
    }

    private async Task RecordAsync(nint monitor, PixelRect area, CapturePlace place)
    {
        var path = Path.Combine(CaptureFolders.PathIn(FolderFor(Environment.SpecialFolder.MyVideos), place.Folder), FileNameFor(T("Kayıt", "Recording"), ".mp4"));
        var wantsSound = _settings.RecordSound || _settings.RecordMicrophone;
        var (problem, hasSound) = await RecordOnceAsync(monitor, area, path, wantsSound);
        // Ses bir bilgisayarda kodlayıcıyı bozarsa hiç video olmamasındansa sessiz video iyidir.
        if (problem is not null && hasSound && DateTime.UtcNow - _recordStarted < TimeSpan.FromSeconds(4))
        {
            Settings.LogProblem("Sesli video kayıt", problem);
            (problem, hasSound) = await RecordOnceAsync(monitor, area, path, withSound: false);
        }

        var length = DateTime.UtcNow - _recordStarted;
        var file = new FileInfo(path);
        if (problem is not null || !file.Exists || file.Length == 0)
        {
            if (file.Exists) file.Delete(); // Az önce kendimizin açtığı yarım dosya.
            RefreshClock();
            Resize();
            Settings.LogProblem("Video kayıt", problem ?? "Dosya boş kaldı.");
            ShowPeek(new("error", "IconRecord", "Error", T("Kayıt başlatılamadı", "Recording could not start"), 4));
            return;
        }

        (_shot, _video, _place) = (null, path, place);
        _videoDetail = $"{Countdown.Format(length)} · {file.Length / 1048576.0:0.0} MB" + (wantsSound && !hasSound ? T(" · ses alınamadı", " · no sound") : "");
        ShowCapture();
    }

    private async Task<(string? Problem, bool HasSound)> RecordOnceAsync(nint monitor, PixelRect area, string path, bool withSound)
    {
        string? problem = null;
        using var sound = withSound ? new SoundCapture(_settings.RecordSound, _settings.RecordMicrophone) : null;
        using var recorder = new ScreenRecorder();
        _recorder = recorder;
        _recordStarted = DateTime.UtcNow;
        ApplyHiding(); // Ada videoda görünmesin.
        RefreshClock();
        Resize();
        var hasSound = false;
        try
        {
            hasSound = sound is not null && await sound.ReadyAsync();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await recorder.RecordAsync(monitor, area, path, hasSound ? sound : null);
        }
        catch (Exception e)
        {
            // Kodlayıcı ve ekran kartı sürücüsü çok çeşitli hatalar verebilir; hiçbiri adayı kapatmamalı.
            problem = e.ToString();
        }

        _recorder = null;
        ApplyHiding();
        return (problem, hasSound);
    }

    // ---- Görüntüdeki yazı ----

    private bool HasFoundText => FoundTextHost.Visibility == Visibility.Visible;

    private async void OnCaptureTextClick(object sender, RoutedEventArgs e)
    {
        if (_shot is not { } shot) return;
        CaptureButtons.IsEnabled = false;
        CaptureStatus.Visibility = Visibility.Collapsed;
        string? problem = null;
        try
        {
            var (text, isTurkish) = await TextFinder.ReadAsync(shot);
            if (_shot != shot || (_view != View.Capture && _afterAlert != View.Capture)) return; // Bu arada görüntü kapatıldı.
            if (string.IsNullOrWhiteSpace(text)) problem = T("Bu görüntüde yazı bulamadım.", "No text found in this picture.");
            else
            {
                FoundText.Text = text;
                FoundTextHost.Visibility = Visibility.Visible;
                CaptureTitle.Text = T("Görüntüdeki yazı", "Text in the picture");
                CaptureSave.Visibility = CaptureText.Visibility = CaptureFolder.Visibility = Visibility.Collapsed;
                if (!isTurkish && !Texts.IsEnglish) problem = T("Türkçe harfler yanlış çıkabilir. ", "Turkish letters may come out wrong. ") + LanguageHelp;
            }
        }
        catch (Exception problemFound)
        {
            // Yazı tanıma Windows'un ek bir parçası; eksik ya da bozuk olması adayı kapatmamalı.
            Settings.LogProblem("Görüntüden yazı alma", problemFound.ToString());
            problem = T("Yazı okunamadı. ", "The text could not be read. ") + LanguageHelp;
        }
        finally
        {
            CaptureButtons.IsEnabled = true;
        }

        if (problem is not null)
        {
            CaptureStatus.Text = problem;
            CaptureStatus.Visibility = Visibility.Visible;
        }

        Resize();
    }

    private static string LanguageHelp => T("Windows Ayarları'nda Zaman ve dil > Dil bölümünden Türkçeyi, yazı tanıma seçeneğiyle birlikte ekle.",
        "In Windows Settings, open Time & language > Language and add your language with its text recognition option.");
}
