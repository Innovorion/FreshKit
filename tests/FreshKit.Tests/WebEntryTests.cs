using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FreshKit;
using Xunit;

public class WebEntryTests
{
    static string Json(string url) =>
        "{\"apps\":[{\"id\":\"Web.A\",\"name\":\"A\",\"category\":\"C\",\"source\":\"web\"" +
        (url == null ? "" : ",\"url\":\"" + url + "\"") + "}]}";

    [Fact] public void Parse_accepts_https_page()
        => Assert.Equal("https://example.com/x", Catalog.Parse(Json("https://example.com/x")).Apps[0].Url);

    [Theory]
    [InlineData(null)]
    [InlineData("http://example.com")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("calc.exe")]
    public void Parse_rejects_unsafe_page(string url) => Assert.Throws<InvalidDataException>(() => Catalog.Parse(Json(url)));

    static AppEntry Web => new AppEntry { Id = "Web.A", Name = "A", Category = "C", Source = "web", Url = "https://example.com/x" };

    [Fact] public async Task Queue_opens_the_page_and_does_not_call_winget()
    {
        var run = new FakeRunner();
        var opened = new List<string>();
        var res = await new InstallQueue(new Winget(run), opened.Add).RunAsync(new[] { Web }, null, null, null, CancellationToken.None);
        Assert.Equal(new[] { "https://example.com/x" }, opened);
        Assert.Empty(run.Calls);
        Assert.Equal(InstallStatus.PageOpened, res.Single().Status);
    }

    [Fact] public async Task Page_that_cannot_open_is_a_failure()
    {
        var res = await new InstallQueue(new Winget(new FakeRunner()), _ => throw new Win32Exception(2))
            .RunAsync(new[] { Web }, null, null, null, CancellationToken.None);
        Assert.Equal(InstallStatus.Failed, res.Single().Status);
    }

    [Fact] public void Embedded_catalog_offers_the_vendor_gpu_and_cpu_tools()
    {
        var c = Catalog.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        var names = c.Apps.Where(a => a.Category == "Donanım ve Sürücüler").Select(a => a.Name).ToList();
        foreach (var n in new[] { "NVIDIA App", "AMD Software: Adrenalin", "AMD Ryzen Master", "Intel Driver & Support Assistant" })
            Assert.Contains(n, names);
    }
}
