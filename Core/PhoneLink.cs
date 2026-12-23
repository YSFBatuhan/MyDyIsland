using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MyDyIsland.Core;

/// <summary>
/// Seçilen dosyaları aynı ağdaki telefona sunan küçük web sunucusu. Yalnızca QR kod ekrandayken yaşar, tahmin edilemez
/// bir adres kullanır, yalnızca verilen dosyaları gösterir ve hiçbir şey kabul etmez.
/// </summary>
public sealed class PhoneLink : IDisposable
{
    private const int LongestRequest = 8192, MostClients = 8;
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _listener;
    private readonly SemaphoreSlim _slots = new(MostClients);
    private readonly ConcurrentDictionary<TcpClient, bool> _clients = new();
    private readonly string[] _paths;
    private readonly string _token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));

    public string Url { get; }

    /// <summary>Dosyanın tamamı gönderilince, arka plan iş parçacığından gelir.</summary>
    public event Action<string>? Sent;

    public PhoneLink(IEnumerable<string> paths, IPAddress address)
    {
        _paths = paths.ToArray();
        _listener = new TcpListener(address, 0);
        _listener.Start();
        Url = $"http://{address}:{((IPEndPoint)_listener.LocalEndpoint).Port}/{_token}/";
        _ = AcceptAsync();
    }

    /// <summary>Telefonun ulaşabileceği ağ adresi: önce Wi-Fi, sonra kablo; VPN ve sanal kartlar atlanır.</summary>
    public static IPAddress? FindAddress() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
        .Where(n => !new[] { "virtual", "vpn", "tap-", "hyper-v", "vmware", "wireguard", "tailscale" }.Any(w => $"{n.Name} {n.Description}".Contains(w, StringComparison.OrdinalIgnoreCase)))
        .Select(n => (n.NetworkInterfaceType, Properties: n.GetIPProperties()))
        .Where(n => n.Properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
        .OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : 1)
        .SelectMany(n => n.Properties.UnicastAddresses)
        .Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                await _slots.WaitAsync(_stop.Token);
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // Bağlantı kapatıldı.
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        _clients[client] = true;
        try
        {
            await using var stream = client.GetStream();
            var path = await ReadPathAsync(stream);
            if (path is not null) await AnswerAsync(stream, path);
            client.Client.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or UnauthorizedAccessException)
        {
            // Telefon bağlantıyı kesti ya da dosya o an okunamadı.
        }
        finally
        {
            _clients.TryRemove(client, out _);
            client.Dispose();
            _slots.Release();
        }
    }

    private async Task<string?> ReadPathAsync(NetworkStream stream)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        patience.CancelAfter(TimeSpan.FromSeconds(10));
        var buffer = new byte[LongestRequest];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), patience.Token);
            if (read == 0) return null;
            length += read;
            if (buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0) continue;
            var parts = Encoding.ASCII.GetString(buffer, 0, buffer.AsSpan(0, length).IndexOf("\r\n"u8)).Split(' ');
            return parts is ["GET", var path, _] ? path : "";
        }

        return null;
    }

    private async Task AnswerAsync(NetworkStream stream, string path)
    {
        var root = $"/{_token}/";
        if (path == root)
        {
            var page = Utf8.GetBytes(Page());
            await HeadAsync(stream, "200 OK", $"Content-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\n");
            await stream.WriteAsync(page, _stop.Token);
            return;
        }

        var preview = path.EndsWith("/resim", StringComparison.Ordinal);
        var number = path.StartsWith(root, StringComparison.Ordinal) ? path[root.Length..].Replace("/resim", "") : "";
        if (!int.TryParse(number, out var index) || index < 0 || index >= _paths.Length)
        {
            await HeadAsync(stream, "404 Not Found", "Content-Length: 0\r\n");
            return;
        }

        var item = _paths[index];
        if (Directory.Exists(item))
        {
            await HeadAsync(stream, "200 OK", $"Content-Type: application/zip\r\n{SaveAs(NameOf(item) + ".zip")}");
            await SendFolderAsync(stream, item);
        }
        else
        {
            await using var file = new FileStream(item, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var type = preview && ImageType(item) is { } image ? $"Content-Type: {image}\r\n" : "Content-Type: application/octet-stream\r\n" + SaveAs(NameOf(item));
            await HeadAsync(stream, "200 OK", $"{type}Content-Length: {file.Length}\r\n");
            await file.CopyToAsync(stream, 1 << 16, _stop.Token);
        }

        if (!preview) Sent?.Invoke(NameOf(item));
    }

    private async Task HeadAsync(NetworkStream stream, string status, string headers) =>
        await stream.WriteAsync(Utf8.GetBytes($"HTTP/1.1 {status}\r\n{headers}Connection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" +
            "Referrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; img-src 'self'; style-src 'unsafe-inline'\r\n\r\n"), _stop.Token);

    private static string SaveAs(string name) => $"Content-Disposition: attachment; filename*=UTF-8''{Uri.EscapeDataString(name)}\r\n";

    private async Task SendFolderAsync(NetworkStream stream, string folder)
    {
        await using var zip = await ZipArchive.CreateAsync(stream, ZipArchiveMode.Create, leaveOpen: true, Utf8, _stop.Token);
        // Bağlantı klasörleri izlenmez: hem döngüye girmeyelim hem de klasörün dışındaki dosyalar gitmesin.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(folder, "*", options))
        {
            var entry = zip.CreateEntry(Path.GetRelativePath(folder, file).Replace('\\', '/'), CompressionLevel.Fastest);
            await using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await using var target = await entry.OpenAsync(_stop.Token);
            await source.CopyToAsync(target, _stop.Token);
        }
    }

    private static string NameOf(string path) => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : "Disk";

    private static string? ImageType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        _ => null,
    };

    private string Page()
    {
        var items = new StringBuilder();
        for (var i = 0; i < _paths.Length; i++)
        {
            var name = WebUtility.HtmlEncode(NameOf(_paths[i]));
            var isFolder = Directory.Exists(_paths[i]);
            var image = !isFolder && ImageType(_paths[i]) is not null ? $"<img src=\"{i}/resim\" alt=\"\">" : "";
            items.Append($"<li>{image}<a href=\"{i}\" download><span>{name}</span><b>{(isFolder ? T("Zip indir", "Download zip") : T("İndir", "Download"))}</b></a></li>");
        }

        return $$"""
            <!doctype html><html lang="{{T("tr", "en")}}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>MyDyIsland</title>
            <style>body{margin:0;padding:24px 16px;background:#000;color:#f5f5f7;font:17px -apple-system,system-ui,sans-serif}h1{font-size:22px}ul{list-style:none;padding:0;margin:0}
            li{background:#1c1c1f;border-radius:18px;margin:0 0 12px;overflow:hidden}img{display:block;width:100%;max-height:60vh;object-fit:contain;background:#111}
            a{display:flex;gap:12px;align-items:center;justify-content:space-between;padding:16px;color:inherit;text-decoration:none}span{overflow-wrap:anywhere}b{color:#64d2ff;white-space:nowrap}</style></head>
            <body><h1>{{T("Bilgisayarından gelenler", "From your computer")}}</h1><ul>{{items}}</ul></body></html>
            """;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
        foreach (var client in _clients.Keys) client.Dispose();
    }
}
