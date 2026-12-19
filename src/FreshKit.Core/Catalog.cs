using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace FreshKit
{
    [DataContract]
    public class AppEntry
    {
        [DataMember(Name = "id")] public string Id { get; set; }
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "category")] public string Category { get; set; }
        [DataMember(Name = "source")] public string Source { get; set; }
        /// <summary>Official download page, only for source "web" (tools that winget does not carry).</summary>
        [DataMember(Name = "url")] public string Url { get; set; }
        /// <summary>Hardware tags; the app suits a PC that has any one of them. Empty means every PC.</summary>
        /// <summary>Only for source "github": how the release file's name ends.</summary>
        [DataMember(Name = "asset")] public string Asset { get; set; }
        /// <summary>"inno" for an Inno Setup installer; a setup exe is otherwise taken to be NSIS.</summary>
        [DataMember(Name = "installer")] public string Installer { get; set; }
        [DataMember(Name = "requires")] public string[] Requires { get; set; }
    }

    [DataContract]
    public class Bundle
    {
        [DataMember(Name = "name")] public string Name { get; set; }
        [DataMember(Name = "ids")] public string[] Ids { get; set; }
    }

    [DataContract]
    public class Catalog
    {
        [DataMember(Name = "apps")] public List<AppEntry> Apps { get; set; }
        [DataMember(Name = "bundles")] public List<Bundle> Bundles { get; set; }

        // Ids end up on a command line, so only this narrow character set is accepted.
        public static bool IsValidId(string id) =>
            id != null && Regex.IsMatch(id, @"^[A-Za-z0-9][A-Za-z0-9._+\-]*\z");

        public static Catalog Parse(string json)
        {
            var c = Json.Read<Catalog>(json);
            if (c.Apps == null || c.Apps.Count == 0) throw new InvalidDataException("Katalogda program yok.");
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in c.Apps)
            {
                if (a == null || !IsValidId(a.Id)) throw new InvalidDataException("Geçersiz program kimliği: " + a?.Id);
                if (string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Category))
                    throw new InvalidDataException("Ad veya kategori eksik: " + a.Id);
                if (a.Source == null) a.Source = "winget";
                if (a.Source != "winget" && a.Source != "msstore" && a.Source != "web" && a.Source != "github")
                    throw new InvalidDataException("Bilinmeyen kaynak: " + a.Source);
                // Only https pages are ever handed to the shell.
                if (a.Source == "web" && !(Uri.TryCreate(a.Url, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps))
                    throw new InvalidDataException("https adresi gerekli: " + a.Id);
                // These are downloaded and run, so only our own repositories are allowed.
                if (a.Source == "github" && !(a.Url != null && Regex.IsMatch(a.Url, @"^https://github\.com/innovorion-bit/[A-Za-z0-9_\-]+\z")
                        && !string.IsNullOrWhiteSpace(a.Asset) && Regex.IsMatch(a.Name, @"^[A-Za-z0-9][A-Za-z0-9 _\-]*\z")))
                    throw new InvalidDataException("Geçersiz GitHub uygulaması: " + a.Id);
                if (a.Requires != null && !a.Requires.All(t => HardwareProfile.KnownTags.Contains(t)))
                    throw new InvalidDataException("Bilinmeyen donanım şartı: " + a.Id);
                if (!ids.Add(a.Id)) throw new InvalidDataException("Yinelenen kimlik: " + a.Id);
            }
            if (c.Bundles == null) c.Bundles = new List<Bundle>();
            foreach (var b in c.Bundles)
                if (b == null || string.IsNullOrWhiteSpace(b.Name) || b.Ids == null || !b.Ids.All(i => i != null && ids.Contains(i)))
                    throw new InvalidDataException("Hatalı paket: " + b?.Name);
            return c;
        }

        /// <summary>catalog.json in exeDir if present, otherwise the embedded one.</summary>
        public static Catalog Load(string exeDir)
        {
            var file = Path.Combine(exeDir, "catalog.json");
            if (File.Exists(file)) return Parse(File.ReadAllText(file, Encoding.UTF8));
            using (var s = typeof(Catalog).Assembly.GetManifestResourceStream("catalog.json"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return Parse(r.ReadToEnd());
        }
    }

    static class Json
    {
        public static T Read<T>(string json) where T : class
        {
            try
            {
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json.TrimStart('\uFEFF'))))
                    return new DataContractJsonSerializer(typeof(T)).ReadObject(ms) as T
                           ?? throw new InvalidDataException("Boş JSON.");
            }
            catch (SerializationException e) { throw new InvalidDataException("JSON okunamadı.", e); }
        }

        public static void Write<T>(string path, T value)
        {
            using (var f = File.Create(path))
                new DataContractJsonSerializer(typeof(T)).WriteObject(f, value);
        }
    }
}
