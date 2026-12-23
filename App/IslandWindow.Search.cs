using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MyDyIsland.Core;

namespace MyDyIsland;

/// <summary>Hızlı arama. Uygulama listesi yalnızca arama açılınca okunur, kapanınca bellekten atılır.</summary>
public partial class IslandWindow
{
    private const int MostApps = 3, MostNotes = 4;

    private readonly DispatcherTimer _searchDelay = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private CancellationTokenSource? _search;
    private Task<List<AppEntry>>? _apps;

    private sealed class AppEntry(string name, string target)
    {
        public string Name => name;
        public string Target => target;
        public ImageSource? Icon { get; private set; }
        private bool _asked;

        public async Task LoadIconAsync()
        {
            if (_asked) return;
            _asked = true;
            Icon = await ShellIcons.RunAsync(() => ShellIcons.ReadFile(target, 40));
        }
    }

    private void OnSearchClick(object sender, RoutedEventArgs e) => StartSearch();

    private void StartSearch()
    {
        if (_view != View.Note) Open(View.Note);
        SetMode(NoteMode.Search);
        NoteInput.Focus();
        SearchSoon();
        Resize();
    }

    private void LeaveSearch()
    {
        if (_mode != NoteMode.Search) return;
        _searchDelay.Stop();
        _search?.Cancel();
        _apps = null;
        NoteInput.Clear();
        SetMode(NoteMode.Note);
    }

    private void SearchSoon()
    {
        _apps ??= Task.Run(LoadApps);
        _search?.Cancel();
        _searchDelay.Stop();
        if (NoteInput.Text.Trim().Length == 0) ShowRows([]);
        else _searchDelay.Start();
    }

    private async Task SearchAsync()
    {
        _searchDelay.Stop();
        if (_mode != NoteMode.Search || _apps is not { } loading) return;
        var cancel = (_search = new()).Token;
        var query = NoteInput.Text;
        var vault = _settings.NotesFolder!;

        // Uygulamalar hemen görünür, notlar diskten okundukça eklenir.
        var apps = QuickSearch.Rank(await loading, a => a.Name, query, MostApps);
        if (cancel.IsCancellationRequested) return;
        ShowResults(apps, []);
        _ = LoadIconsAsync(apps, cancel);
        try
        {
            var notes = await Task.Run(() => QuickSearch.FindNotes(vault, query, MostNotes, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            ShowResults(apps, notes);
            if (apps.Count == 0 && notes.Count == 0) SetStatus(T("Sonuç bulunamadı", "Nothing found"), isError: false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // Yeni bir harf yazıldı ya da kasa o an okunamadı; uygulama sonuçları yerinde kalır.
        }
    }

    private async Task LoadIconsAsync(IReadOnlyList<AppEntry> apps, CancellationToken cancel)
    {
        await Task.WhenAll(apps.Select(a => a.LoadIconAsync()));
        if (cancel.IsCancellationRequested || _mode != NoteMode.Search) return;
        DrawRows();
    }

    private void ShowResults(IReadOnlyList<AppEntry> apps, IReadOnlyList<NoteHit> notes)
    {
        var selected = _selectedRow;
        ShowRows([
            .. apps.Select(a => new Row(a.Name, T("Uygulama", "App"), () => Launch(a.Target), () => a.Icon)),
            .. notes.Select(n => new Row(n.Title, n.Line.Length > 0 ? n.Line : T("Not", "Note"), () => OpenNote(n.Path), () => _noteIcon ??= NoteIcon())),
        ]);
        if (selected < _rows.Count && selected > 0)
        {
            _selectedRow = selected; // Notlar sonradan eklenirken seçim başa dönmesin.
            DrawRows();
        }

        SetStatus(T("Enter açar, yukarı ve aşağı oklarla seçilir", "Enter opens, up and down arrows select"), isError: false);
        Resize();
    }

    private ImageSource? _noteIcon;

    private DrawingImage NoteIcon()
    {
        var pen = new Pen((Brush)FindResource("Note"), 1.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        // Saydam çerçeve, simgeyi diğerleriyle aynı 16x16 alana oturtur.
        var image = new DrawingImage(new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))),
                new GeometryDrawing(null, pen, (Geometry)FindResource("IconPen")),
            },
        });
        image.Freeze();
        return image;
    }

    private static async Task<List<AppEntry>> LoadApps()
    {
        var found = new Dictionary<string, AppEntry>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (name, id) in await ShellIcons.RunAsync(ShellIcons.ListStartMenu) ?? [])
            if (!id.Contains("://")) found.TryAdd(name, new(name, ShellIcons.AppsFolder + id));

        // Kabuk listesi alınamazsa ya da eksikse Başlat menüsündeki kısayollar tamamlar.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var place in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var folder = Environment.GetFolderPath(place);
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.lnk", options))
                found.TryAdd(Path.GetFileNameWithoutExtension(file), new(Path.GetFileNameWithoutExtension(file), file));
        }

        return found.Values.Where(a => !Folding.Fold(a.Name).Contains("uninstall") && !Folding.Fold(a.Name).Contains("kaldir")).ToList();
    }

    private void OpenNote(string path)
    {
        var isVault = Directory.Exists(Path.Combine(_settings.NotesFolder!, ".obsidian"));
        if (isVault && TryStart(new("obsidian://open?path=" + Uri.EscapeDataString(path)) { UseShellExecute = true })) LeaveAfterLaunch();
        else Launch(path);
    }

    private void Launch(string target)
    {
        // Mağaza uygulamaları doğrudan başlatılamaz, Gezgin açar.
        var start = target.StartsWith(ShellIcons.AppsFolder, StringComparison.Ordinal)
            ? new ProcessStartInfo("explorer.exe") { ArgumentList = { target } }
            : new ProcessStartInfo(target) { UseShellExecute = true };
        if (TryStart(start)) LeaveAfterLaunch();
        else
        {
            SetStatus(T("Açılamadı", "Could not open it"), isError: true);
            Resize();
            Shake();
        }
    }

    private void LeaveAfterLaunch() => Collapse(returnFocus: false); // Odak açılan programa kalsın.

    private static bool TryStart(ProcessStartInfo start)
    {
        try
        {
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }
}
