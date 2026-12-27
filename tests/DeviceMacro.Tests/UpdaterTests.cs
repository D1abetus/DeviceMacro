using System.Net;
using System.Security.Cryptography;
using DeviceMacro.App;

namespace DeviceMacro.Tests;

public class UpdaterTests
{
    sealed class FakeGitHub(string? json, byte[] file) : HttpMessageHandler
    {
        public int Downloads;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c)
        {
            bool api = r.RequestUri!.ToString() == Updater.LatestUrl;
            if (!api) Downloads++;
            if (api && json == null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage { Content = api ? new StringContent(json!) : new ByteArrayContent(file) });
        }
    }

    static readonly byte[] NewFile = [1, 2, 3];
    readonly string _exe = Path.Combine(Directory.CreateTempSubdirectory().FullName, "DeviceMacro.exe");

    public UpdaterTests() => File.WriteAllText(_exe, "old");

    static string Release(string tag, string? digest = null, string url = "https://github.com/D1abetus/DeviceMacro/releases/download/v/DeviceMacro.exe") =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"DeviceMacro.exe","browser_download_url":"{{url}}","digest":"sha256:{{digest ?? Convert.ToHexStringLower(SHA256.HashData(NewFile))}}"}]}""";

    (Updater, FakeGitHub) Make(string? json)
    {
        var web = new FakeGitHub(json, NewFile);
        return (new Updater(new HttpClient(web), _exe, new Version(0, 2, 0)), web);
    }

    [Fact]
    public async Task Newer_version_takes_the_place_of_the_old_one_once()
    {
        var (u, web) = Make(Release("v0.10.0"));
        Assert.Equal(new Version(0, 10, 0), await u.UpdateAsync());
        Assert.Equal(NewFile, File.ReadAllBytes(_exe));
        u.CleanUp(); // still the old version running, so its file stays as a way back
        Assert.Equal("old", File.ReadAllText(_exe + ".old"));
        Assert.Null(await u.UpdateAsync());
        Assert.Equal(1, web.Downloads);
        new Updater(new HttpClient(web), _exe, new Version(0, 10, 0)).CleanUp();
        Assert.False(File.Exists(_exe + ".old"));
    }

    [Theory, InlineData("v0.2.0"), InlineData("v0.1.9"), InlineData("nightly"), InlineData(null)]
    public async Task Nothing_happens_without_a_newer_version(string? tag)
    {
        var (u, web) = Make(tag == null ? null : Release(tag));
        Assert.Null(await u.UpdateAsync());
        Assert.Equal(0, web.Downloads);
        Assert.Equal("old", File.ReadAllText(_exe));
    }

    [Theory, InlineData("00", null), InlineData(null, "https://example.com/DeviceMacro.exe")]
    public async Task Damaged_or_foreign_downloads_are_refused(string? digest, string? url)
    {
        var (u, _) = Make(url == null ? Release("v9.0.0", digest) : Release("v9.0.0", digest, url));
        await Assert.ThrowsAsync<InvalidDataException>(() => u.UpdateAsync());
        Assert.Equal("old", File.ReadAllText(_exe));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_exe)!));
    }
}
