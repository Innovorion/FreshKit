using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FreshKit;
using Xunit;

class FakeRunner : IProcessRunner
{
    public List<string> Calls = new List<string>();
    public Func<string, int> Handler = _ => 0;
    public Task<int> RunAsync(string file, string args, Action<string> onLine)
    {
        Calls.Add(file + " " + args);
        return Task.FromResult(Handler(args));
    }
}

public class WingetTests
{
    static AppEntry App(string id, string source = "winget") => new AppEntry { Id = id, Name = id, Category = "c", Source = source };

    [Fact] public void InstallArgs_are_silent_exact_and_keep_hash_check()
    {
        var a = Winget.InstallArgs(App("Google.Chrome"));
        Assert.StartsWith("install --id Google.Chrome --exact --source winget", a);
        foreach (var f in new[] { "--silent", "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity" })
            Assert.Contains(f, a);
        Assert.DoesNotContain("ignore-security-hash", a);
    }

    [Fact] public void InstallArgs_refuses_invalid_id() => Assert.Throws<ArgumentException>(() => Winget.InstallArgs(App("x --force")));

    [Theory]
    [InlineData(0u, InstallStatus.Installed)]
    [InlineData(0x8A15002Bu, InstallStatus.AlreadyInstalled)]
    [InlineData(0x8A150061u, InstallStatus.AlreadyInstalled)]
    [InlineData(0x8A15010Du, InstallStatus.AlreadyInstalled)]
    [InlineData(3010u, InstallStatus.RebootRequired)]
    [InlineData(0x8A150109u, InstallStatus.RebootRequired)]
    [InlineData(0x8A15010Bu, InstallStatus.RebootRequired)]
    [InlineData(0x8A150011u, InstallStatus.Failed)]
    [InlineData(1u, InstallStatus.Failed)]
    public void Interpret_exit_codes(uint code, InstallStatus expected)
    {
        var r = Winget.Interpret(App("A.B"), unchecked((int)code));
        Assert.Equal(expected, r.Status);
        Assert.False(string.IsNullOrEmpty(r.Message));
    }

    [Fact] public async Task Missing_winget_is_reported_not_thrown()
    {
        var w = new Winget(new FakeRunner { Handler = _ => throw new Win32Exception(2) });
        Assert.False(await w.IsAvailableAsync());
        Assert.Empty(await w.InstalledIdsAsync());
        Assert.Equal(InstallStatus.Failed, (await w.InstallAsync(App("A.B"), null)).Status);
    }

    [Fact] public async Task InstalledIds_reads_export_file_case_insensitively()
    {
        var run = new FakeRunner();
        run.Handler = args =>
        {
            var path = Regex.Match(args, "-o \"([^\"]+)\"").Groups[1].Value;
            File.WriteAllText(path, "{\"Sources\":[{\"Packages\":[{\"PackageIdentifier\":\"Google.Chrome\"}]},{\"Packages\":[{\"PackageIdentifier\":\"X.Y\"}]}]}");
            return 1;
        };
        var ids = await new Winget(run).InstalledIdsAsync();
        Assert.Equal(2, ids.Count);
        Assert.Contains("google.chrome", ids);
    }

    [Fact] public async Task InstalledIds_is_empty_when_export_writes_nothing()
        => Assert.Empty(await new Winget(new FakeRunner { Handler = _ => 1 }).InstalledIdsAsync());

    [Fact] public async Task Queue_runs_in_order_and_continues_after_failure()
    {
        var run = new FakeRunner { Handler = a => a.Contains("B.B") ? 1 : 0 };
        var started = new List<string>();
        var res = await new InstallQueue(new Winget(run)).RunAsync(new[] { App("A.A"), App("B.B"), App("C.C") },
            (i, a) => started.Add(i + a.Id), null, null, CancellationToken.None);
        Assert.Equal(new[] { "0A.A", "1B.B", "2C.C" }, started);
        Assert.Equal(new[] { InstallStatus.Installed, InstallStatus.Failed, InstallStatus.Installed }, res.Select(r => r.Status));
    }

    [Fact] public async Task Queue_cancel_finishes_current_and_starts_no_more()
    {
        var cts = new CancellationTokenSource();
        var run = new FakeRunner { Handler = _ => { cts.Cancel(); return 0; } };
        var res = await new InstallQueue(new Winget(run)).RunAsync(new[] { App("A.A"), App("B.B") }, null, null, null, cts.Token);
        Assert.Single(res);
        Assert.Single(run.Calls);
    }
}
