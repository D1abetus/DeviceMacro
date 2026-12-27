using System.Net;
using System.Security.Cryptography;
using DeviceMacro.App;

namespace DeviceMacro.Tests;

public class UpdaterTests
{
    internal sealed class FakeGitHub(string? json, byte[] file) : HttpMessageHandler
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

    internal static string Release(string tag, string? digest = null, string url = "https://github.com/D1abetus/DeviceMacro/releases/download/v/DeviceMacro.exe") =>
        $$"""{"tag_name":"{{tag}}","assets":[{"name":"DeviceMacro.exe","browser_download_url":"{{url}}","digest":"sha256:{{digest ?? Convert.ToHexStringLower(SHA256.HashData(NewFile))}}"}]}""";

    (Updater, FakeGitHub) Make(string? json) => Make(json, _exe);

    internal static (Updater, FakeGitHub) Make(string? json, string exe)
    {
        var web = new FakeGitHub(json, NewFile);
        return (new Updater(new HttpClient(web), exe, new Version(0, 2, 0)), web);
    }

    [Fact]
    public async Task Newer_version_is_offered_first_and_installed_only_when_asked()
    {
        var (u, web) = Make(Release("v0.10.0"));
        var update = await u.CheckAsync();
        Assert.Equal(new Version(0, 10, 0), update!.Version);
        Assert.Equal(0, web.Downloads);
        Assert.Equal("old", File.ReadAllText(_exe));

        await u.InstallAsync(update);
        Assert.Equal(NewFile, File.ReadAllBytes(_exe));
        Assert.Equal("old", File.ReadAllText(_exe + ".old"));
        u.CleanUp();
        Assert.Equal([_exe], Directory.GetFiles(Path.GetDirectoryName(_exe)!));
    }

    [Theory, InlineData("v0.2.0"), InlineData("v0.1.9"), InlineData("nightly"), InlineData(null)]
    public async Task Nothing_happens_without_a_newer_version(string? tag)
    {
        var (u, web) = Make(tag == null ? null : Release(tag));
        Assert.Null(await u.CheckAsync());
        Assert.Equal(0, web.Downloads);
        Assert.Equal("old", File.ReadAllText(_exe));
    }

    [Theory, InlineData("00", null), InlineData(null, "https://example.com/DeviceMacro.exe")]
    public async Task Damaged_or_foreign_downloads_are_refused(string? digest, string? url)
    {
        var (u, _) = Make(url == null ? Release("v9.0.0", digest) : Release("v9.0.0", digest, url));
        await Assert.ThrowsAsync<InvalidDataException>(async () => await u.InstallAsync((await u.CheckAsync())!));
        Assert.Equal("old", File.ReadAllText(_exe));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_exe)!));
    }
}
