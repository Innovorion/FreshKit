using System;
using System.IO;
using System.Linq;
using FreshKit;
using Xunit;

public class CatalogProfileTests
{
    const string Ok = "{\"apps\":[{\"id\":\"A.One\",\"name\":\"One\",\"category\":\"C\"},{\"id\":\"9NKSQGP7F2NH\",\"name\":\"Two\",\"category\":\"C\",\"source\":\"msstore\"}],\"bundles\":[{\"name\":\"B\",\"ids\":[\"A.One\"]}]}";

    [Fact] public void Parse_reads_apps_bundles_and_default_source()
    {
        var c = Catalog.Parse(Ok);
        Assert.Equal(2, c.Apps.Count);
        Assert.Equal("winget", c.Apps[0].Source);
        Assert.Equal("msstore", c.Apps[1].Source);
        Assert.Equal(new[] { "A.One" }, c.Bundles[0].Ids);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"apps\":[]}")]
    [InlineData("{\"apps\":[{\"id\":\"A.One\",\"name\":\"One\"}]}")]
    [InlineData("{\"apps\":[{\"id\":\"A --override x\",\"name\":\"n\",\"category\":\"c\"}]}")]
    [InlineData("{\"apps\":[{\"id\":\"A.One\",\"name\":\"n\",\"category\":\"c\",\"source\":\"evil\"}]}")]
    [InlineData("{\"apps\":[{\"id\":\"A.One\",\"name\":\"n\",\"category\":\"c\"},{\"id\":\"a.one\",\"name\":\"m\",\"category\":\"c\"}]}")]
    [InlineData("{\"apps\":[{\"id\":\"A.One\",\"name\":\"n\",\"category\":\"c\"}],\"bundles\":[{\"name\":\"B\",\"ids\":[\"Nope\"]}]}")]
    public void Parse_rejects_bad_data(string json) => Assert.Throws<InvalidDataException>(() => Catalog.Parse(json));

    [Theory]
    [InlineData("Notepad++.Notepad++", true)]
    [InlineData("-e", false)]
    [InlineData("a b", false)]
    [InlineData("a\"b", false)]
    [InlineData("A.One\n", false)]
    [InlineData(null, false)]
    public void IsValidId(string id, bool valid) => Assert.Equal(valid, Catalog.IsValidId(id));

    [Fact] public void Embedded_catalog_is_valid_and_has_the_four_bundles()
    {
        var c = Catalog.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        Assert.True(c.Apps.Count >= 55);
        Assert.Equal(new[] { "Temel", "Oyuncu", "Yazılımcı", "Ofis" }, c.Bundles.Select(b => b.Name));
    }

    [Fact] public void Catalog_next_to_exe_wins()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())).FullName;
        File.WriteAllText(Path.Combine(dir, "catalog.json"), Ok);
        Assert.Equal(2, Catalog.Load(dir).Apps.Count);
    }

    [Fact] public void Profile_round_trips_without_duplicates()
    {
        var p = Path.GetTempFileName();
        Profile.Save(p, new[] { "A.One", "B.Two", "A.One" });
        Assert.Equal(new[] { "A.One", "B.Two" }, Profile.Load(p));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("{}")]
    [InlineData("{\"apps\":[\"--bad arg\"]}")]
    [InlineData("{\"apps\":[null]}")]
    public void Profile_rejects_bad_file(string text)
    {
        var p = Path.GetTempFileName();
        File.WriteAllText(p, text);
        Assert.Throws<InvalidDataException>(() => Profile.Load(p));
    }
}
