using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using FreshKit;
using Xunit;

class FakeRegistry : IMachineRegistry
{
    public HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
    public bool KeyExists(string key) => Keys.Contains(key);
    public object Get(string key, string name) => Values.TryGetValue(key + "|" + name, out var v) ? v : null;
    public void Set(string key, string name, int value) => Values[key + "|" + name] = value;
    public void DeleteValue(string key, string name) => Values.Remove(key + "|" + name);
}

class ScriptedRunner : IProcessRunner
{
    public List<string> Calls = new List<string>();
    public Func<string, int> Handler = _ => 0;
    public string[] Lines = new string[0];
    public Task<int> RunAsync(string file, string args, Action<string> onLine)
    {
        Calls.Add(file + " " + args);
        foreach (var l in Lines) onLine?.Invoke(l);
        return Task.FromResult(Handler(file + " " + args));
    }
}

public class CleanupTests
{
    const string Services = @"SYSTEM\CurrentControlSet\Services\";
    readonly ScriptedRunner _run = new ScriptedRunner();
    readonly FakeRegistry _reg = new FakeRegistry();
    Cleaner Cleaner => new Cleaner(_run, _reg);
    static CleanupEntry Entry(string id) => CleanupList.All.Single(e => e.Id == id);

    [Fact] public void List_is_well_formed()
    {
        Assert.Equal(CleanupList.All.Count, CleanupList.All.Select(e => e.Id).Distinct().Count());
        foreach (var e in CleanupList.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Description) || string.IsNullOrWhiteSpace(e.Category));
            Assert.True(e.Kind == CleanupKind.Policy ? e.Policies.Length > 0 : e.Targets.Length > 0, e.Id);
            Assert.All(e.Targets, t => Assert.Matches(@"^[A-Za-z0-9.]+$", t));
        }
    }

    [Theory]
    [InlineData("WinDefend")] [InlineData("wuauserv")] [InlineData("mpssvc")] [InlineData("WSearch")]
    [InlineData("Microsoft.WindowsStore")] [InlineData("Microsoft.DesktopAppInstaller")] [InlineData("Microsoft.SecHealthUI")]
    public void Protected_parts_are_never_listed(string target)
        => Assert.DoesNotContain(CleanupList.All, e => e.Targets.Contains(target, StringComparer.OrdinalIgnoreCase));

    [Fact] public async Task Scan_lists_only_what_this_pc_has()
    {
        _run.Lines = new[] { "appx|Microsoft.Copilot|Microsoft.Copilot_8wekyb3d8bbwe|False", "feature|Recall|1", "" };
        _reg.Keys.Add(Services + "DiagTrack");
        var scan = await Cleaner.ScanAsync();
        Assert.Null(scan.Error);
        Assert.Equal(new[] { "copilot", "diagtrack", "recall" }, scan.Items.Select(i => i.Entry.Id).OrderBy(x => x));
        Assert.All(scan.Items, i => Assert.Equal(CleanupState.Present, i.State));
        Assert.Equal("Microsoft.Copilot_8wekyb3d8bbwe", scan.Items.Single(i => i.Entry.Id == "copilot").StoreFamily);
    }

    [Fact] public async Task Scan_hides_packages_windows_calls_nonremovable_and_disabled_recall()
    {
        _run.Lines = new[] { "appx|Microsoft.Copilot|x|True", "feature|Recall|2" };
        Assert.Empty((await Cleaner.ScanAsync()).Items);
    }

    [Fact] public async Task Scan_still_shows_services_when_powershell_fails()
    {
        _run.Handler = _ => throw new Win32Exception(2);
        _reg.Keys.Add(Services + "DiagTrack");
        var scan = await Cleaner.ScanAsync();
        Assert.NotNull(scan.Error);
        Assert.Single(scan.Items);
    }

    [Fact] public async Task Policy_is_removed_only_when_every_value_is_set()
    {
        _run.Lines = new[] { "appx|Microsoft.Paint|x|False" };
        var paint = Entry("paint-ai");
        _reg.Set(paint.Policies[0].Key, paint.Policies[0].Name, paint.Policies[0].Value);
        Assert.Equal(CleanupState.Present, (await Cleaner.ScanAsync()).Items.Single().State);

        Assert.True((await Cleaner.RemoveAsync(paint, null)).Ok);
        Assert.Equal(CleanupState.Removed, (await Cleaner.ScanAsync()).Items.Single().State);

        Assert.True((await Cleaner.RestoreAsync(paint)).Ok);
        Assert.Empty(_reg.Values);
    }

    [Fact] public async Task Service_is_backed_up_then_stopped_then_deleted()
    {
        _run.Handler = c => c.Contains(" stop ") ? 1062 : 0; // not running
        var r = await Cleaner.RemoveAsync(Entry("diagtrack"), null);
        Assert.True(r.Ok);
        Assert.Equal(3, _run.Calls.Count);
        Assert.Contains(@"reg.exe copy ""HKLM\SYSTEM\CurrentControlSet\Services\DiagTrack"" ""HKLM\SOFTWARE\FreshKit\SilinenHizmetler\DiagTrack"" /s /f", _run.Calls[0]);
        Assert.EndsWith("sc.exe stop DiagTrack", _run.Calls[1]);
        Assert.EndsWith("sc.exe delete DiagTrack", _run.Calls[2]);
        Assert.All(_run.Calls, c => Assert.StartsWith(Environment.SystemDirectory, c));
    }

    [Fact] public async Task Service_is_not_deleted_without_a_backup()
    {
        _run.Handler = c => c.Contains("reg.exe") ? 1 : 0;
        Assert.False((await Cleaner.RemoveAsync(Entry("diagtrack"), null)).Ok);
        Assert.Single(_run.Calls);
    }

    [Theory]
    [InlineData(0, true)] [InlineData(1072, true)] [InlineData(5, false)] [InlineData(1060, false)]
    public async Task Service_delete_exit_codes(int code, bool ok)
    {
        _run.Handler = c => c.Contains(" delete ") ? code : 0;
        Assert.Equal(ok, (await Cleaner.RemoveAsync(Entry("diagtrack"), null)).Ok);
    }

    [Fact] public async Task Deleted_service_with_backup_can_be_restored()
    {
        _reg.Keys.Add(@"SOFTWARE\FreshKit\SilinenHizmetler\DiagTrack");
        Assert.Equal(CleanupState.Removed, (await Cleaner.ScanAsync()).Items.Single().State);
        _run.Calls.Clear();
        var r = await Cleaner.RestoreAsync(Entry("diagtrack"));
        Assert.True(r.Ok && r.Reboot);
        Assert.Contains(@"copy ""HKLM\SOFTWARE\FreshKit\SilinenHizmetler\DiagTrack"" ""HKLM\SYSTEM\CurrentControlSet\Services\DiagTrack""", _run.Calls.Single());
    }

    [Fact] public async Task Service_waiting_for_reboot_counts_as_deleted_and_is_not_restored_yet()
    {
        _reg.Keys.Add(Services + "DiagTrack");
        _reg.Keys.Add(@"SOFTWARE\FreshKit\SilinenHizmetler\DiagTrack");
        _reg.Set(Services + "DiagTrack", "DeleteFlag", 1);
        Assert.Equal(CleanupState.Removed, (await Cleaner.ScanAsync()).Items.Single().State);
        _run.Calls.Clear();
        Assert.False((await Cleaner.RestoreAsync(Entry("diagtrack"))).Ok);
        Assert.Empty(_run.Calls);
    }

    [Fact] public async Task App_removal_covers_all_users_and_reports_failure()
    {
        Assert.True((await Cleaner.RemoveAsync(Entry("copilot"), null)).Ok);
        Assert.Contains("Remove-AppxPackage -AllUsers", _run.Calls.Single());
        Assert.Contains("'Microsoft.Copilot'", _run.Calls.Single());
        _run.Handler = _ => 1;
        Assert.False((await Cleaner.RemoveAsync(Entry("copilot"), null)).Ok);
    }

    [Fact] public async Task Missing_tool_is_reported_not_thrown()
    {
        _run.Handler = _ => throw new Win32Exception(2);
        foreach (var id in new[] { "copilot", "diagtrack", "recall" })
            Assert.False((await Cleaner.RemoveAsync(Entry(id), null)).Ok);
    }
}
