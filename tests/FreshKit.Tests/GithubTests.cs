using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FreshKit;
using Xunit;

public class GithubTests
{
    readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fk-" + Guid.NewGuid().ToString("N"))).FullName;
    readonly FakeRunner _run = new FakeRunner();
    readonly List<string> _shortcuts = new List<string>();

    static AppEntry App(string asset, string name = "Tool") => new AppEntry
    { Id = "Innovorion." + name, Name = name, Category = "c", Source = "github", Url = "https://github.com/innovorion-bit/tool", Asset = asset };

    GithubInstaller Installer(string assetName, byte[] data, string digest = null)
    {
        digest = digest ?? "sha256:" + BitConverter.ToString(SHA256.Create().ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        var json = "{\"assets\":[{\"name\":\"" + assetName + "\",\"browser_download_url\":\"https://github.com/innovorion-bit/tool/releases/download/v1/" + assetName +
                   "\",\"digest\":\"" + digest + "\"}]}";
        return new GithubInstaller(url => Task.FromResult(url.StartsWith("https://api.github.com/repos/innovorion-bit/tool/releases/latest")
            ? Encoding.UTF8.GetBytes(json) : data), _run, Path.Combine(_root, "Programs"), (name, target) => _shortcuts.Add(target), _ => false);
    }

    static byte[] Zip(params string[] entries)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var e in entries)
                using (var w = new StreamWriter(z.CreateEntry(e).Open())) w.Write("x");
        return ms.ToArray();
    }

    [Fact] public async Task Portable_exe_is_copied_and_gets_a_shortcut()
    {
        var r = await Installer("Tool.exe", new byte[] { 1, 2 }).InstallAsync(App("Tool.exe"));
        Assert.Equal(InstallStatus.Installed, r.Status);
        var exe = Path.Combine(_root, "Programs", "Tool", "Tool.exe");
        Assert.True(File.Exists(exe));
        Assert.Equal(new[] { exe }, _shortcuts);
        Assert.Empty(_run.Calls);
    }

    [Fact] public async Task Zip_is_extracted_and_the_app_exe_gets_the_shortcut()
    {
        var r = await Installer("Tool-1.0-win-x64.zip", Zip("Tool.exe", "lib/a.dll")).InstallAsync(App("win-x64.zip"));
        Assert.Equal(InstallStatus.Installed, r.Status);
        Assert.True(File.Exists(Path.Combine(_root, "Programs", "Tool", "lib", "a.dll")));
        Assert.EndsWith(@"Tool\Tool.exe", _shortcuts.Single());
    }

    [Fact] public async Task Zip_cannot_write_outside_its_folder()
    {
        var r = await Installer("t.zip", Zip("../evil.txt", "Tool.exe")).InstallAsync(App(".zip"));
        Assert.Equal(InstallStatus.Failed, r.Status);
        Assert.False(File.Exists(Path.Combine(_root, "Programs", "evil.txt")));
    }

    [Fact] public async Task Setup_runs_silently()
    {
        var r = await Installer("Tool_1.0_x64-setup.exe", new byte[] { 1 }).InstallAsync(App("x64-setup.exe"));
        Assert.Equal(InstallStatus.Installed, r.Status);
        Assert.EndsWith("Tool_1.0_x64-setup.exe /S", _run.Calls.Single());
    }

    [Theory]
    [InlineData("sha256:00")]
    [InlineData("")]
    public async Task Wrong_or_missing_checksum_runs_nothing(string digest)
    {
        var r = await Installer("Tool-setup.exe", new byte[] { 1 }, digest).InstallAsync(App("-setup.exe"));
        Assert.Equal(InstallStatus.Failed, r.Status);
        Assert.Empty(_run.Calls);
        Assert.Empty(_shortcuts);
    }

    [Fact] public async Task Inno_setup_gets_inno_silent_switches()
    {
        var app = App("Tool-Setup.exe");
        app.Installer = "inno";
        await Installer("Tool-Setup.exe", new byte[] { 1 }).InstallAsync(app);
        Assert.EndsWith("Tool-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-", _run.Calls.Single());
    }

    [Theory]
    [InlineData("WinForge", "https://github.com/innovorion-bit/WinForge-Indir", "WinForge-Setup.exe", "inno")]
    [InlineData("Glowbar", "https://github.com/innovorion-bit/glowbar-indir", "Glowbar.exe", null)]
    [InlineData("Voys", "https://github.com/innovorion-bit/voys", "x64-setup.exe", null)]
    public void Embedded_catalog_points_at_the_download_repos(string name, string url, string asset, string installer)
    {
        var app = Catalog.Load(_root).Apps.Single(a => a.Name == name);
        Assert.Equal(new[] { url, asset, installer }, new[] { app.Url, app.Asset, app.Installer });
    }

    [Fact] public async Task Second_install_reports_already_installed()
    {
        var installer = Installer("Tool.exe", new byte[] { 1 });
        await installer.InstallAsync(App("Tool.exe"));
        Assert.True(installer.IsInstalled(App("Tool.exe")));
        Assert.Equal(InstallStatus.AlreadyInstalled, (await installer.InstallAsync(App("Tool.exe"))).Status);
    }

    [Fact] public async Task Queue_sends_github_apps_to_the_installer_not_winget()
    {
        var res = await new InstallQueue(new Winget(_run), null, Installer("Tool.exe", new byte[] { 1 }))
            .RunAsync(new[] { App("Tool.exe") }, null, null, null, CancellationToken.None);
        Assert.Equal(InstallStatus.Installed, res.Single().Status);
        Assert.Empty(_run.Calls);
    }

    [Theory]
    [InlineData("https://github.com/someone-else/tool", "a.exe", "Tool")]
    [InlineData("https://evil.com/innovorion-bit/tool", "a.exe", "Tool")]
    [InlineData("https://github.com/innovorion-bit/tool", "", "Tool")]
    [InlineData("https://github.com/innovorion-bit/tool", "a.exe", "..")]
    public void Catalog_rejects_untrusted_github_entries(string url, string asset, string name)
        => Assert.Throws<InvalidDataException>(() => Catalog.Parse(
            $"{{\"apps\":[{{\"id\":\"A.B\",\"name\":\"{name}\",\"category\":\"c\",\"source\":\"github\",\"url\":\"{url}\",\"asset\":\"{asset}\"}}]}}"));

    [Theory]
    [InlineData("Voys")]
    [InlineData("WinForge")]
    [InlineData("Glowbar")]
    public void Embedded_catalog_has_our_apps(string name)
    {
        var app = Catalog.Load(_root).Apps.Single(a => a.Name == name);
        Assert.Equal("github", app.Source);
    }
}
