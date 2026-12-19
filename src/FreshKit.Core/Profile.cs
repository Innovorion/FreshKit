using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace FreshKit
{
    /// <summary>A saved selection: {"apps":["Google.Chrome", ...]}.</summary>
    public static class Profile
    {
        [DataContract]
        class Data { [DataMember(Name = "apps")] public List<string> Apps { get; set; } }

        public static void Save(string path, IEnumerable<string> ids) =>
            Json.Write(path, new Data { Apps = ids.Distinct().ToList() });

        public static List<string> Load(string path)
        {
            var d = Json.Read<Data>(File.ReadAllText(path, Encoding.UTF8));
            if (d.Apps == null || !d.Apps.All(Catalog.IsValidId))
                throw new InvalidDataException("Bu dosya bir FreshKit listesi değil.");
            return d.Apps;
        }
    }
}
