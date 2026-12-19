using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace FreshKit
{
    /// <summary>
    /// Installs our own apps, which winget does not carry, from their latest GitHub release.
    /// The download must match the checksum GitHub publishes for it.
    /// </summary>
    public class GithubInstaller
    {
        readonly Func<string, Task<byte[]>> _get;
        readonly IProcessRunner _run;
        readonly string _programs;
        readonly Action<string, string> _shortcut;
        readonly Func<string, bool> _registered;

        public GithubInstaller(Func<string, Task<byte[]>> get, IProcessRunner run, string programsDir,
            Action<string, string> shortcut, Func<string, bool> registered)
        {
            _get = get;
            _run = run;
            _programs = programsDir;
            _shortcut = shortcut;
            _registered = registered;
        }

        public static GithubInstaller ForThisPc(IProcessRunner run) => new GithubInstaller(Download, run,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            CreateShortcut, InUninstallList);

        public bool IsInstalled(AppEntry app) => _registered(app.Name) || FindExe(Path.Combine(_programs, app.Name), app.Name) != null;

        static string FindExe(string dir, string name) =>
            Directory.Exists(dir) ? Directory.EnumerateFiles(dir, name + ".exe", SearchOption.AllDirectories).FirstOrDefault() : null;

        [DataContract] class Release { [DataMember(Name = "assets")] public List<Asset> Assets { get; set; } }
        [DataContract]
        class Asset
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "browser_download_url")] public string Url { get; set; }
            [DataMember(Name = "digest")] public string Digest { get; set; }
        }

        public async Task<InstallResult> InstallAsync(AppEntry app, Action<string> onLine = null)
        {
            try
            {
                if (IsInstalled(app)) return Result(app, InstallStatus.AlreadyInstalled, "Zaten kurulu");

                var repo = new Uri(app.Url).AbsolutePath.Trim('/');
                var json = Encoding.UTF8.GetString(await _get($"https://api.github.com/repos/{repo}/releases/latest"));
                var asset = Json.Read<Release>(json).Assets?.FirstOrDefault(a =>
                    a.Name != null && a.Name.EndsWith(app.Asset, StringComparison.OrdinalIgnoreCase));
                if (asset == null) return Result(app, InstallStatus.Failed, "Son sürümde indirilecek dosya yok");
                if (Path.GetFileName(asset.Name) != asset.Name || asset.Url == null || !asset.Url.StartsWith(app.Url + "/", StringComparison.OrdinalIgnoreCase))
                    return Result(app, InstallStatus.Failed, "Beklenmeyen indirme adresi, güvenlik için kurulmadı");

                onLine?.Invoke("İndiriliyor: " + asset.Url);
                var data = await _get(asset.Url);
                if (!string.Equals(asset.Digest, "sha256:" + Sha256(data), StringComparison.OrdinalIgnoreCase))
                    return Result(app, InstallStatus.Failed, "Dosya doğrulaması (hash) tutmadı, güvenlik için kurulmadı");

                if (asset.Name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)) return await RunSetup(app, asset.Name, data, onLine);
                return Unpack(app, asset.Name, data);
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException || e is IOException || e is UnauthorizedAccessException
                                      || e is Win32Exception || e is InvalidDataException || e is COMException)
            {
                return Result(app, InstallStatus.Failed, "Kurulamadı: " + e.Message);
            }
        }

        async Task<InstallResult> RunSetup(AppEntry app, string fileName, byte[] data, Action<string> onLine)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "freshkit-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                var file = Path.Combine(dir, fileName);
                File.WriteAllBytes(file, data);
                // /S is the silent switch of the NSIS installers Tauri builds; Inno Setup has its own.
                var args = app.Installer == "inno" ? "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-" : "/S";
                int code = await _run.RunAsync(file, args, onLine);
                return code == 0 ? Result(app, InstallStatus.Installed, "Kuruldu")
                                 : Result(app, InstallStatus.Failed, $"Kurulamadı (hata {code})");
            }
            finally
            {
                try { Directory.Delete(dir, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        // A portable exe or a zip goes to %LOCALAPPDATA%\Programs\<name> with a Start menu shortcut.
        InstallResult Unpack(AppEntry app, string fileName, byte[] data)
        {
            var dir = Path.GetFullPath(Path.Combine(_programs, app.Name)) + Path.DirectorySeparatorChar;
            if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using (var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read))
                {
                    var files = zip.Entries.Where(e => e.Name.Length > 0)
                        .Select(e => new { Entry = e, Target = Path.GetFullPath(Path.Combine(dir, e.FullName)) }).ToList();
                    // Check every path before writing anything.
                    if (files.Any(f => !f.Target.StartsWith(dir, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidDataException("Zip dosyası klasörünün dışına yazmak istiyor.");
                    foreach (var f in files)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(f.Target));
                        using (var from = f.Entry.Open())
                        using (var to = File.Create(f.Target)) from.CopyTo(to);
                    }
                }
            }
            else
            {
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, app.Name + ".exe"), data);
            }
            var exe = FindExe(dir, app.Name);
            if (exe == null) return Result(app, InstallStatus.Failed, "İndirilen pakette " + app.Name + ".exe yok");
            _shortcut(app.Name, exe);
            return Result(app, InstallStatus.Installed, "Kuruldu");
        }

        static InstallResult Result(AppEntry app, InstallStatus status, string message) =>
            new InstallResult { App = app, Status = status, Message = message };

        static string Sha256(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        static readonly HttpClient Http = CreateHttp();

        static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("FreshKit");
            return http;
        }

        static Task<byte[]> Download(string url) => Http.GetByteArrayAsync(url);

        static void CreateShortcut(string name, string target)
        {
            var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name + ".lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = target;
            shortcut.WorkingDirectory = Path.GetDirectoryName(target);
            shortcut.Save();
        }

        static bool InUninstallList(string name)
        {
            const string path = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (var key = hive.OpenSubKey(path))
                {
                    if (key == null) continue;
                    foreach (var sub in key.GetSubKeyNames())
                        using (var entry = key.OpenSubKey(sub))
                            if (string.Equals(entry?.GetValue("DisplayName") as string, name, StringComparison.OrdinalIgnoreCase))
                                return true;
                }
            return false;
        }
    }
}
