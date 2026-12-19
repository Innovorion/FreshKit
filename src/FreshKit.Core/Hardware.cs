using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace FreshKit
{
    /// <summary>What this PC has, as tags that catalog entries can require.</summary>
    public class HardwareProfile
    {
        static readonly string[] CpuTags = { "intel-cpu", "amd-cpu" };
        static readonly string[] GpuTags = { "nvidia", "amd-gpu", "intel-gpu" };
        static readonly string[] MakerTags = { "asus", "msi", "lenovo", "hp" };
        static readonly string[] DeviceTags = { "logitech", "corsair", "razer" };

        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>
        {
            ["intel-cpu"] = "Intel işlemci", ["amd-cpu"] = "AMD işlemci",
            ["nvidia"] = "NVIDIA ekran kartı", ["amd-gpu"] = "AMD ekran kartı", ["intel-gpu"] = "Intel ekran kartı",
            ["asus"] = "ASUS", ["msi"] = "MSI", ["lenovo"] = "Lenovo", ["hp"] = "HP",
            ["logitech"] = "Logitech cihazı", ["corsair"] = "Corsair cihazı", ["razer"] = "Razer cihazı"
        };

        public static IEnumerable<string> KnownTags => Labels.Keys;

        readonly HashSet<string> _present = new HashSet<string>();
        // Tags we could not check. They never disable anything.
        readonly HashSet<string> _unknown = new HashSet<string>();

        public static HardwareProfile From(IEnumerable<string> cpuMakers, IEnumerable<string> gpuIds,
            IEnumerable<string> pcMakers, IEnumerable<string> deviceIds)
        {
            var p = new HardwareProfile();
            p.Probe(cpuMakers, CpuTags, (tag, v) => Has(v, tag == "intel-cpu" ? "GenuineIntel" : "AuthenticAMD"));
            // PCI vendor ids are there even before a display driver is installed.
            p.Probe(gpuIds, GpuTags, (tag, v) => Has(v, tag == "nvidia" ? "VEN_10DE" : tag == "amd-gpu" ? "VEN_1002" : "VEN_8086"));
            p.Probe(pcMakers, MakerTags, (tag, v) =>
                tag == "asus" ? Has(v, "ASUS") :
                tag == "msi" ? Has(v, "Micro-Star") || v.Trim().Equals("MSI", StringComparison.OrdinalIgnoreCase) :
                tag == "lenovo" ? Has(v, "LENOVO") :
                Has(v, "Hewlett") || v.Trim().Equals("HP", StringComparison.OrdinalIgnoreCase));
            p.Probe(deviceIds, DeviceTags, (tag, v) =>
            {
                var vendor = tag == "logitech" ? "046D" : tag == "corsair" ? "1B1C" : "1532";
                // USB ids read VID_046D, Bluetooth ids VID&0002046D.
                return Regex.IsMatch(v, @"VID(_|&(00)?0[12])" + vendor, RegexOptions.IgnoreCase);
            });
            return p;
        }

        static bool Has(string value, string part) => value.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        void Probe(IEnumerable<string> values, string[] tags, Func<string, string, bool> match)
        {
            var list = values.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
            foreach (var tag in tags)
                if (list.Count == 0) _unknown.Add(tag);
                else if (list.Any(v => match(tag, v))) _present.Add(tag);
        }

        /// <summary>Null when the app suits this PC, otherwise a Turkish reason.</summary>
        public string WhyNot(AppEntry app)
        {
            var need = app.Requires;
            if (need == null || need.Length == 0 || need.Any(t => _present.Contains(t) || _unknown.Contains(t))) return null;
            return "Bu bilgisayarda yok: " + string.Join(" / ", need.Select(t => Labels[t]));
        }

        public string Summary => _present.Count == 0 ? "Donanım algılanamadı" : string.Join(", ", Labels.Keys.Where(_present.Contains).Select(t => Labels[t]));

        /// <summary>Reads this PC through WMI. A failed query leaves its tags unknown.</summary>
        public static HardwareProfile Detect() => From(
            Query("SELECT Manufacturer FROM Win32_Processor", "Manufacturer"),
            Query("SELECT PNPDeviceID FROM Win32_VideoController", "PNPDeviceID"),
            Query("SELECT Manufacturer FROM Win32_ComputerSystem", "Manufacturer")
                .Concat(Query("SELECT Manufacturer FROM Win32_BaseBoard", "Manufacturer")),
            Query("SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%' OR DeviceID LIKE 'HID%'", "DeviceID"));

        static List<string> Query(string wql, string property)
        {
            var values = new List<string>();
            try
            {
                using (var search = new ManagementObjectSearcher(wql))
                using (var results = search.Get())
                    foreach (var o in results)
                        using (o) values.Add(o[property] as string);
            }
            catch (Exception e) when (e is ManagementException || e is COMException || e is UnauthorizedAccessException) { values.Clear(); }
            return values;
        }
    }
}
