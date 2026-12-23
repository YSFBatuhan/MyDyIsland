using System.IO.Compression;
using System.Net;
using MyDyIsland.Core;
using Xunit;

public sealed class PhoneLinkTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ada").FullName;
    private readonly HttpClient _phone = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
    public void Dispose()
    {
        _phone.Dispose();
        Directory.Delete(_folder, true);
    }

    private string Make(string name, byte[] content)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public async Task Phone_gets_exactly_the_shared_files()
    {
        var big = new byte[3_000_000];
        new Random(1).NextBytes(big);
        var file = Make("Ödev <1> & şema.bin", big);
        Make("gizli.txt", [1]);
        Make("Klasör/alt/iç.txt", "merhaba"u8.ToArray());
        var sent = new List<string>();
        using var link = new PhoneLink([file, Path.Combine(_folder, "Klasör")], IPAddress.Loopback);
        link.Sent += name => { lock (sent) sent.Add(name); };

        var page = await _phone.GetStringAsync(link.Url);
        Assert.Contains("Ödev <1> & şema.bin", WebUtility.HtmlDecode(page));
        Assert.DoesNotContain("<1>", page);
        Assert.DoesNotContain("gizli", page);

        using var answer = await _phone.GetAsync(link.Url + "0");
        Assert.Equal("Ödev <1> & şema.bin", answer.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(big, await answer.Content.ReadAsByteArrayAsync());

        using var zip = new ZipArchive(new MemoryStream(await _phone.GetByteArrayAsync(link.Url + "1")));
        var entry = Assert.Single(zip.Entries);
        Assert.Equal("alt/iç.txt", entry.FullName);
        Assert.Equal("merhaba", await new StreamReader(entry.Open()).ReadToEndAsync());
        SpinWait.SpinUntil(() => { lock (sent) return sent.Count == 2; }, 2000);
        Assert.Equal(["Ödev <1> & şema.bin", "Klasör"], sent);
    }

    [Fact]
    public async Task Everything_else_is_refused()
    {
        using var link = new PhoneLink([Make("a.txt", [1])], IPAddress.Loopback);
        var root = new Uri(link.Url).GetLeftPart(UriPartial.Authority);
        foreach (var url in new[] { root + "/", root + "/yanlis/0", link.Url + "1", link.Url + "-1", link.Url + "..%2fgizli", link.Url + "0/../../x" })
            Assert.Equal(HttpStatusCode.NotFound, (await _phone.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _phone.PostAsync(link.Url, new StringContent("x"))).StatusCode);
    }

    [Fact]
    public async Task Closing_the_code_closes_the_door()
    {
        var link = new PhoneLink([Make("a.txt", [1])], IPAddress.Loopback);
        await _phone.GetStringAsync(link.Url);
        link.Dispose();
        await Assert.ThrowsAsync<HttpRequestException>(() => _phone.GetStringAsync(link.Url));
    }
}
