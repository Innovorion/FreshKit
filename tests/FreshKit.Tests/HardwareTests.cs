using System;
using System.IO;
using System.Linq;
using FreshKit;
using Xunit;

public class HardwareTests
{
    static readonly string[] None = new string[0];

    static HardwareProfile Pc(string cpu = "GenuineIntel", string gpu = @"PCI\VEN_10DE&DEV_2684", string maker = "ASUSTeK COMPUTER INC.", params string[] devices)
        => HardwareProfile.From(new[] { cpu }, new[] { gpu }, new[] { maker },
            devices.Length > 0 ? devices : new[] { @"USB\VID_8087&PID_0029" });

    static AppEntry Needs(params string[] tags) => new AppEntry { Id = "A.B", Name = "a", Category = "c", Requires = tags };

    [Theory]
    [InlineData("nvidia", true)]
    [InlineData("intel-cpu", true)]
    [InlineData("asus", true)]
    [InlineData("amd-gpu", false)]
    [InlineData("amd-cpu", false)]
    [InlineData("intel-gpu", false)]
    [InlineData("msi", false)]
    [InlineData("logitech", false)]
    public void Matches_what_the_pc_has(string tag, bool ok) => Assert.Equal(ok, Pc().WhyNot(Needs(tag)) == null);

    [Fact] public void Any_one_requirement_is_enough() => Assert.Null(Pc().WhyNot(Needs("intel-cpu", "intel-gpu")));
    [Fact] public void No_requirement_is_always_fine() => Assert.Null(Pc().WhyNot(Needs()));
    [Fact] public void Reason_names_the_missing_hardware() => Assert.Contains("AMD ekran kartı", Pc().WhyNot(Needs("amd-gpu")));

    [Theory]
    [InlineData("Micro-Star International Co., Ltd.", "msi")]
    [InlineData("LENOVO", "lenovo")]
    [InlineData("HP", "hp")]
    [InlineData("Hewlett-Packard", "hp")]
    public void Recognises_makers(string maker, string tag) => Assert.Null(Pc(maker: maker).WhyNot(Needs(tag)));

    [Theory]
    [InlineData(@"HID\VID_046D&PID_C52B", "logitech")]
    [InlineData(@"HID\{00001124-0000-1000-8000-00805f9b34fb}_VID&0002046d_PID&b342", "logitech")]
    [InlineData(@"USB\VID_1B1C&PID_1B2D", "corsair")]
    [InlineData(@"USB\VID_1532&PID_0084", "razer")]
    public void Recognises_peripherals(string device, string tag) => Assert.Null(Pc(devices: device).WhyNot(Needs(tag)));

    // A probe that returned nothing must never lock the user out.
    [Fact] public void Unknown_hardware_disables_nothing()
    {
        var pc = HardwareProfile.From(None, None, None, None);
        foreach (var tag in HardwareProfile.KnownTags) Assert.Null(pc.WhyNot(Needs(tag)));
    }

    [Fact] public void Unreadable_maker_only_frees_maker_tags()
    {
        var pc = HardwareProfile.From(new[] { "AuthenticAMD" }, new[] { @"PCI\VEN_1002&DEV_1" }, None, new[] { @"USB\VID_0001" });
        Assert.Null(pc.WhyNot(Needs("asus")));
        Assert.NotNull(pc.WhyNot(Needs("nvidia")));
    }

    [Fact] public void Catalog_rejects_unknown_requirement()
        => Assert.Throws<InvalidDataException>(() => Catalog.Parse(
            "{\"apps\":[{\"id\":\"A.B\",\"name\":\"a\",\"category\":\"c\",\"requires\":[\"voodoo\"]}]}"));

    [Theory]
    [InlineData("Web.NvidiaApp", "nvidia")]
    [InlineData("Web.AmdAdrenalin", "amd-gpu")]
    [InlineData("Web.AmdRyzenMaster", "amd-cpu")]
    [InlineData("Intel.IntelExtremeTuningUtility", "intel-cpu")]
    [InlineData("Logitech.GHUB", "logitech")]
    [InlineData("9WZDNCRFJ4MV", "lenovo")]
    public void Embedded_catalog_marks_hardware_tools(string id, string tag)
    {
        var c = Catalog.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()));
        Assert.Contains(tag, c.Apps.Single(a => a.Id == id).Requires);
    }
}
