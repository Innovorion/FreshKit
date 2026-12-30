using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace FreshKit
{
    public enum CleanupKind { App, Service, Feature, Policy }
    public enum CleanupState { Present, Removed }

    public class PolicyValue
    {
        public PolicyValue(string key, string name, int value) { Key = key; Name = name; Value = value; }
        public string Key { get; }
        public string Name { get; }
        public int Value { get; }
    }

    public class CleanupEntry
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        /// <summary>What stops working, or empty.</summary>
        public string Warning { get; set; } = "";
        public CleanupKind Kind { get; set; }
        /// <summary>Package, service or feature names.</summary>
        public string[] Targets { get; set; } = new string[0];
        public PolicyValue[] Policies { get; set; } = new PolicyValue[0];
        /// <summary>For policies: the package the setting belongs to.</summary>
        public string Host { get; set; }
    }

    public class CleanupFound
    {
        public CleanupEntry Entry { get; set; }
        public CleanupState State { get; set; }
        /// <summary>Package family name, for reopening the app's Store page.</summary>
        public string StoreFamily { get; set; }
    }

    public class CleanupScan
    {
        public List<CleanupFound> Items { get; } = new List<CleanupFound>();
        public string Error { get; set; }
    }

    public class CleanupResult
    {
        public bool Ok { get; set; }
        public bool Reboot { get; set; }
        public string Message { get; set; }
    }

    /// <summary>HKEY_LOCAL_MACHINE, 64-bit view.</summary>
    public interface IMachineRegistry
    {
        bool KeyExists(string key);
        object Get(string key, string name);
        void Set(string key, string name, int value);
        void DeleteValue(string key, string name);
    }

    public class MachineRegistry : IMachineRegistry
    {
        static T With<T>(Func<RegistryKey, T> use)
        {
            using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64)) return use(root);
        }

        public bool KeyExists(string key) => With(r =>
        {
            try { using (var k = r.OpenSubKey(key)) return k != null; }
            catch (SecurityException) { return true; } // there, but not readable by this user
        });

        public object Get(string key, string name) => With(r =>
        {
            try { using (var k = r.OpenSubKey(key)) return k?.GetValue(name); }
            catch (SecurityException) { return null; }
        });

        public void Set(string key, string name, int value) => With(r =>
        {
            using (var k = r.CreateSubKey(key)) k.SetValue(name, value, RegistryValueKind.DWord);
            return true;
        });

        public void DeleteValue(string key, string name) => With(r =>
        {
            using (var k = r.OpenSubKey(key, true)) k?.DeleteValue(name, false);
            return true;
        });
    }

    /// <summary>
    /// Compiled in on purpose, unlike catalog.json: these actions run as administrator, so a file
    /// next to the exe must not decide what gets deleted.
    /// </summary>
    public static class CleanupList
    {
        const string Ai = "Yapay zeka", Service = "Gereksiz hizmetler", Apps = "Hazır uygulamalar";
        const string Edge = @"SOFTWARE\Policies\Microsoft\Edge";
        const string Paint = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint";
        const string XboxWarning = "Game Pass ve Xbox oyunları etkilenir.";

        static CleanupEntry App(string category, string id, string name, string description, string warning, params string[] packages) =>
            new CleanupEntry { Kind = CleanupKind.App, Category = category, Id = id, Name = name, Description = description, Warning = warning, Targets = packages };

        static CleanupEntry Svc(string category, string service, string name, string description, string warning = "") =>
            new CleanupEntry { Kind = CleanupKind.Service, Category = category, Id = service.ToLowerInvariant(), Name = name, Description = description, Warning = warning, Targets = new[] { service } };

        static CleanupEntry Policy(string id, string name, string description, string host, params PolicyValue[] values) =>
            new CleanupEntry { Kind = CleanupKind.Policy, Category = Ai, Id = id, Name = name, Description = description, Host = host, Policies = values };

        public static readonly IReadOnlyList<CleanupEntry> All = new[]
        {
            App(Ai, "copilot", "Copilot", "Microsoft'un sohbet yardımcısı.", "", "Microsoft.Copilot", "Microsoft.Windows.Ai.Copilot.Provider"),
            App(Ai, "m365-copilot", "Microsoft 365 Copilot", "Office giriş uygulaması ve Copilot sohbeti.", "Word ve Excel etkilenmez.", "Microsoft.MicrosoftOfficeHub"),
            App(Ai, "cortana", "Cortana", "Eski sesli yardımcı.", "", "Microsoft.549981C3F5F10"),
            new CleanupEntry { Kind = CleanupKind.Feature, Category = Ai, Id = "recall", Name = "Recall", Targets = new[] { "Recall" },
                Description = "Ekranın düzenli görüntüsünü alıp aranabilir geçmiş tutar." },
            Svc(Ai, "WSAIFabricSvc", "Windows yapay zeka hizmeti", "Yerel yapay zeka modellerini arka planda çalıştırır.",
                "Windows'un yerel yapay zeka özellikleri çalışmaz."),
            Policy("click-to-do", "Click to Do", "Ekrandaki metin ve görseller için yapay zeka önerileri.", "MicrosoftWindows.Client.CoreAI",
                new PolicyValue(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1)),
            Policy("edge-ai", "Edge'deki Copilot", "Edge kenar çubuğu, Copilot ve yapay zekayla yazma.", "Microsoft.MicrosoftEdge.Stable",
                new PolicyValue(Edge, "HubsSidebarEnabled", 0),
                new PolicyValue(Edge, "Microsoft365CopilotChatIconEnabled", 0),
                new PolicyValue(Edge, "CopilotPageContext", 0),
                new PolicyValue(Edge, "CopilotCDPPageContext", 0),
                new PolicyValue(Edge, "ComposeInlineEnabled", 0),
                new PolicyValue(Edge, "EdgeHistoryAISearchEnabled", 0),
                new PolicyValue(Edge, "GenAILocalFoundationalModelSettings", 1)),
            Policy("paint-ai", "Paint'teki yapay zeka", "Cocreator, görüntü oluşturucu ve üretken dolgu.", "Microsoft.Paint",
                new PolicyValue(Paint, "DisableCocreator", 1),
                new PolicyValue(Paint, "DisableImageCreator", 1),
                new PolicyValue(Paint, "DisableGenerativeFill", 1)),
            Policy("notepad-ai", "Not Defteri'ndeki yapay zeka", "Yazma, özetleme ve yeniden yazma önerileri.", "Microsoft.WindowsNotepad",
                new PolicyValue(@"SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures", 1)),

            Svc(Service, "DiagTrack", "Telemetri", "Kullanım ve tanılama verisini Microsoft'a gönderir."),
            Svc(Service, "dmwappushservice", "WAP ileti yönlendirme", "Uzaktan cihaz yönetimi iletilerini taşır.",
                "Şirket veya okul yönetimindeki bilgisayarda silmeyin."),
            Svc(Service, "WerSvc", "Hata raporlama", "Çöken programların raporunu Microsoft'a gönderir."),
            Svc(Service, "RetailDemo", "Mağaza demosu", "Mağazadaki teşhir bilgisayarları içindir."),
            Svc(Service, "MapsBroker", "İndirilen haritalar", "Çevrimdışı haritaları günceller."),
            Svc(Service, "RemoteRegistry", "Uzak kayıt defteri", "Ağdan kayıt defteri düzenlemeye izin verir.",
                "Şirket ağındaki yönetim araçları kullanabilir."),
            Svc(Service, "XblAuthManager", "Xbox Live oturumu", "Xbox hesabıyla oturum açar.", XboxWarning),
            Svc(Service, "XblGameSave", "Xbox oyun kaydı", "Oyun kayıtlarını buluta eşitler.", XboxWarning),
            Svc(Service, "XboxNetApiSvc", "Xbox Live ağı", "Xbox çok oyunculu bağlantılarını yönetir.", XboxWarning),
            Svc(Service, "XboxGipSvc", "Xbox aksesuarları", "Xbox kollarını ve aksesuarlarını yönetir.", "Xbox kolu kullanıyorsanız silmeyin."),

            App(Apps, "gamebar", "Xbox Game Bar", "Oyun içi kayıt ve panel.", "Oyun kaydı ve paneli çalışmaz.", "Microsoft.XboxGamingOverlay"),
            App(Apps, "xbox", "Xbox", "Xbox mağazası ve Game Pass.", XboxWarning, "Microsoft.GamingApp"),
            App(Apps, "phone-link", "Telefon Bağlantısı", "Telefonu bilgisayara bağlar.", "", "Microsoft.YourPhone"),
            App(Apps, "widgets", "Pencere öğeleri", "Görev çubuğundaki haber ve hava durumu paneli.", "",
                "MicrosoftWindows.Client.WebExperience", "Microsoft.WidgetsPlatformRuntime"),
            App(Apps, "bing-search", "Bing web araması", "Başlat menüsünde web sonuçları gösterir.", "", "Microsoft.BingSearch"),
            App(Apps, "news", "Haberler", "Microsoft haber uygulaması.", "", "Microsoft.BingNews"),
            App(Apps, "weather", "Hava Durumu", "Microsoft hava durumu uygulaması.", "", "Microsoft.BingWeather"),
            App(Apps, "clipchamp", "Clipchamp", "Video düzenleyici.", "", "Clipchamp.Clipchamp"),
            App(Apps, "outlook", "Yeni Outlook", "Posta ve takvim uygulaması.", "Postalarınızı buradan okuyorsanız silmeyin.", "Microsoft.OutlookForWindows"),
            App(Apps, "teams", "Teams", "Sohbet ve görüntülü toplantı.", "Toplantılarda kullanıyorsanız silmeyin.", "MSTeams"),
            App(Apps, "todo", "Microsoft To Do", "Yapılacaklar listesi.", "", "Microsoft.Todos"),
            App(Apps, "power-automate", "Power Automate", "Görev otomasyonu aracı.", "", "Microsoft.PowerAutomateDesktop"),
            App(Apps, "solitaire", "Solitaire Collection", "Reklamlı kart oyunları.", "", "Microsoft.MicrosoftSolitaireCollection"),
            App(Apps, "feedback", "Geri Bildirim Merkezi", "Microsoft'a görüş gönderir.", "", "Microsoft.WindowsFeedbackHub"),
            App(Apps, "get-help", "Yardım Alın", "Microsoft destek uygulaması.", "Windows sorun gidericileri bunu açar.", "Microsoft.GetHelp"),
            App(Apps, "tips", "İpuçları", "Windows tanıtım uygulaması.", "", "Microsoft.Getstarted"),
            App(Apps, "maps", "Haritalar", "Eski harita uygulaması.", "", "Microsoft.WindowsMaps"),
            App(Apps, "dev-home", "Dev Home", "Geliştirici paneli.", "", "Microsoft.Windows.DevHome"),
            App(Apps, "family", "Aile", "Aile grubu ve ebeveyn denetimi.", "Çocuk hesabı yönetiyorsanız silmeyin.", "MicrosoftCorporationII.MicrosoftFamily"),
        };
    }

    public class Cleaner
    {
        const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";
        // Under HKLM\SOFTWARE so that only administrators can alter what a restore writes back.
        const string BackupKey = @"SOFTWARE\FreshKit\SilinenHizmetler\";

        readonly IProcessRunner _run;
        readonly IMachineRegistry _reg;
        public Cleaner(IProcessRunner run, IMachineRegistry reg) { _run = run; _reg = reg; }

        // Full paths: a bare name would be looked up next to FreshKit.exe first, and this runs as administrator.
        static string Tool(string name) => Path.Combine(Environment.SystemDirectory, name);

        Task<int> PowerShell(string script, Action<string> onLine) => _run.RunAsync(
            Tool(@"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" +
            "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ProgressPreference='SilentlyContinue'; $ErrorActionPreference='Stop'; " +
            "try { " + script + " } catch { Write-Output $_.Exception.Message; exit 1 }\"", onLine);

        public async Task<CleanupScan> ScanAsync()
        {
            var scan = new CleanupScan();
            var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // name -> family
            var removable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool recall = false;
            var lines = new List<string>();
            try
            {
                int code = await PowerShell(
                    "Get-AppxPackage | ForEach-Object { 'appx|' + $_.Name + '|' + $_.PackageFamilyName + '|' + $_.NonRemovable }; " +
                    "Get-CimInstance Win32_OptionalFeature -Filter 'Name=''Recall''' | ForEach-Object { 'feature|Recall|' + $_.InstallState }",
                    l => { lock (lines) lines.Add(l); });
                if (code != 0) scan.Error = "Yüklü uygulamaların bir kısmı okunamadı.";
            }
            catch (Win32Exception e) { scan.Error = "Yüklü uygulamalar okunamadı: " + e.Message; }

            foreach (var p in lines.Select(l => l.Trim().Split('|')))
            {
                if (p[0] == "appx" && p.Length == 4)
                {
                    packages[p[1]] = p[2];
                    if (!p[3].Equals("True", StringComparison.OrdinalIgnoreCase)) removable.Add(p[1]);
                }
                else if (p[0] == "feature" && p.Length == 3) recall = p[2] == "1";
            }

            foreach (var e in CleanupList.All)
            {
                CleanupState? state = null;
                string family = null;
                switch (e.Kind)
                {
                    case CleanupKind.App:
                        var name = e.Targets.FirstOrDefault(removable.Contains);
                        if (name != null) { state = CleanupState.Present; family = packages[name]; }
                        break;
                    case CleanupKind.Feature:
                        if (recall) state = CleanupState.Present;
                        break;
                    case CleanupKind.Service:
                        if (_reg.KeyExists(ServicesKey + e.Targets[0]) && !PendingDelete(e)) state = CleanupState.Present;
                        else if (_reg.KeyExists(BackupKey + e.Targets[0])) state = CleanupState.Removed;
                        break;
                    case CleanupKind.Policy:
                        if (packages.ContainsKey(e.Host))
                            state = e.Policies.All(v => v.Value.Equals(_reg.Get(v.Key, v.Name))) ? CleanupState.Removed : CleanupState.Present;
                        break;
                }
                if (state != null) scan.Items.Add(new CleanupFound { Entry = e, State = state.Value, StoreFamily = family });
            }
            return scan;
        }

        bool PendingDelete(CleanupEntry e) => 1.Equals(_reg.Get(ServicesKey + e.Targets[0], "DeleteFlag"));

        static CleanupResult Done(string message, bool reboot = false) => new CleanupResult { Ok = true, Reboot = reboot, Message = message };
        static CleanupResult Fail(string message) => new CleanupResult { Message = message };

        static async Task<CleanupResult> Guard(Func<Task<CleanupResult>> action)
        {
            try { return await action(); }
            catch (Exception e) when (e is Win32Exception || e is UnauthorizedAccessException || e is SecurityException || e is IOException)
            {
                return Fail("Yapılamadı: " + e.Message);
            }
        }

        public Task<CleanupResult> RemoveAsync(CleanupEntry e, Action<string> onLine) => Guard(async () =>
        {
            switch (e.Kind)
            {
                case CleanupKind.App:
                    var names = string.Join(",", e.Targets.Select(t => "'" + t + "'"));
                    return await PowerShell(
                        "foreach ($n in " + names + ") { " +
                        "Get-AppxPackage -AllUsers -Name $n | Remove-AppxPackage -AllUsers; " +
                        // Without this Windows installs the app again for every new user.
                        "Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq $n } | Remove-AppxProvisionedPackage -Online | Out-Null; " +
                        "if (Get-AppxPackage -Name $n) { throw 'Paket hala yüklü: ' + $n } }", onLine) == 0
                        ? Done("Silindi") : Fail("Silinemedi, nedeni ayrıntılarda");
                case CleanupKind.Feature:
                    return await PowerShell("Disable-WindowsOptionalFeature -Online -FeatureName " + e.Targets[0] + " -Remove -NoRestart | Out-Null", onLine) == 0
                        ? Done("Silindi, yeniden başlatma gerekiyor", true) : Fail("Silinemedi, nedeni ayrıntılarda");
                case CleanupKind.Service:
                    return await DeleteService(e.Targets[0]);
                default:
                    foreach (var v in e.Policies) _reg.Set(v.Key, v.Name, v.Value);
                    return Done("Kapatıldı");
            }
        });

        async Task<CleanupResult> DeleteService(string name)
        {
            if (await CopyKey(ServicesKey + name, BackupKey + name) != 0)
                return Fail("Yedeği alınamadığı için silinmedi");
            await _run.RunAsync(Tool("sc.exe"), "stop " + name, null); // fails when it is not running, which is fine
            int code = await _run.RunAsync(Tool("sc.exe"), "delete " + name, null);
            switch (code)
            {
                case 0: return Done("Silindi");
                case 1072: return Done("Yeniden başlatınca silinecek", true);
                case 1060: return Fail("Windows hizmeti henüz tanımıyor, önce bilgisayarı yeniden başlatın");
                case 5: return Fail("Windows bu hizmetin silinmesine izin vermedi");
                default: return Fail($"Silinemedi (hata {code})");
            }
        }

        Task<int> CopyKey(string from, string to) =>
            _run.RunAsync(Tool("reg.exe"), $"copy \"HKLM\\{from}\" \"HKLM\\{to}\" /s /f /reg:64", null);

        /// <summary>Undoes a deleted service or a policy. Apps come back from the Store instead.</summary>
        public Task<CleanupResult> RestoreAsync(CleanupEntry e) => Guard(async () =>
        {
            if (e.Kind == CleanupKind.Policy)
            {
                foreach (var v in e.Policies) _reg.DeleteValue(v.Key, v.Name);
                return Done("Geri açıldı");
            }
            if (e.Kind != CleanupKind.Service) return Fail("Bu öğe buradan geri yüklenemez");
            if (PendingDelete(e)) return Fail("Önce bilgisayarı yeniden başlatın, sonra geri yükleyin");
            return await CopyKey(BackupKey + e.Targets[0], ServicesKey + e.Targets[0]) == 0
                ? Done("Geri yüklendi, yeniden başlatınca çalışır", true) : Fail("Geri yüklenemedi");
        });
    }
}
