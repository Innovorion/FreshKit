using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;

namespace FreshKit
{
    public enum InstallStatus { Installed, AlreadyInstalled, RebootRequired, PageOpened, Failed }

    public class InstallResult
    {
        public AppEntry App { get; set; }
        public InstallStatus Status { get; set; }
        public string Message { get; set; }
    }

    public class Winget
    {
        readonly IProcessRunner _run;
        public Winget(IProcessRunner run) { _run = run; }

        public async Task<bool> IsAvailableAsync()
        {
            try { return await _run.RunAsync("winget", "--version", null) == 0; }
            catch (Win32Exception) { return false; }
        }

        public static string InstallArgs(AppEntry app)
        {
            if (!Catalog.IsValidId(app.Id) || !Catalog.IsValidId(app.Source))
                throw new ArgumentException("Geçersiz program kimliği: " + app.Id);
            return $"install --id {app.Id} --exact --source {app.Source} --silent " +
                   "--accept-package-agreements --accept-source-agreements --disable-interactivity";
        }

        public static InstallResult Interpret(AppEntry app, int exitCode)
        {
            InstallStatus status;
            string message;
            switch (unchecked((uint)exitCode))
            {
                case 0: status = InstallStatus.Installed; message = "Kuruldu"; break;
                case 0x8A15002B: // no applicable upgrade
                case 0x8A150061: // package already installed
                case 0x8A15010D: // installer says already installed
                    status = InstallStatus.AlreadyInstalled; message = "Zaten kurulu"; break;
                case 3010:
                case 0x8A150109:
                case 0x8A15010B:
                    status = InstallStatus.RebootRequired; message = "Kuruldu, yeniden başlatma gerekiyor"; break;
                default:
                    status = InstallStatus.Failed; message = Describe(unchecked((uint)exitCode)); break;
            }
            return new InstallResult { App = app, Status = status, Message = message };
        }

        static string Describe(uint code)
        {
            switch (code)
            {
                case 0x8A150011: return "Dosya doğrulaması (hash) tutmadı, güvenlik için kurulmadı";
                case 0x8A150014: return "Paket winget deposunda bulunamadı";
                case 0x8A150056: return "Bu kurucu yönetici olarak çalışmıyor; FreshKit'i normal açıp deneyin";
                case 0x8A15010A: return "Kurulumdan önce bilgisayarı yeniden başlatın";
                default: return $"Kurulamadı (hata 0x{code:X8})";
            }
        }

        public async Task<InstallResult> InstallAsync(AppEntry app, Action<string> onLine)
        {
            try { return Interpret(app, await _run.RunAsync("winget", InstallArgs(app), onLine)); }
            catch (Exception e) when (e is Win32Exception || e is ArgumentException)
            {
                return new InstallResult { App = app, Status = InstallStatus.Failed, Message = "winget çalıştırılamadı: " + e.Message };
            }
        }

        [DataContract] class Export { [DataMember] public List<Source> Sources { get; set; } }
        [DataContract] class Source { [DataMember] public List<Package> Packages { get; set; } }
        [DataContract] class Package { [DataMember] public string PackageIdentifier { get; set; } }

        /// <summary>Ids of installed packages; empty if winget cannot tell.</summary>
        public async Task<HashSet<string>> InstalledIdsAsync()
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var file = Path.Combine(Path.GetTempPath(), "freshkit-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                // Exit code is ignored: export is non-zero when some installed apps are in no source.
                await _run.RunAsync("winget", $"export -o \"{file}\" --accept-source-agreements --disable-interactivity", null);
                if (File.Exists(file))
                {
                    var data = Json.Read<Export>(File.ReadAllText(file, Encoding.UTF8));
                    foreach (var p in (data.Sources ?? new List<Source>()).SelectMany(s => s.Packages ?? new List<Package>()))
                        if (p.PackageIdentifier != null) ids.Add(p.PackageIdentifier);
                }
            }
            catch (Exception e) when (e is Win32Exception || e is InvalidDataException || e is IOException) { }
            finally { try { File.Delete(file); } catch (IOException) { } }
            return ids;
        }
    }
}
