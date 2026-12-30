using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FreshKit
{
    public partial class MainWindow : Window
    {
        readonly Winget _winget;
        readonly GithubInstaller _github;
        readonly List<AppItem> _items;
        readonly Catalog _catalog;
        CancellationTokenSource _cancel;
        bool _ready;
        const string CleanupArg = "--temizlik";

        readonly Func<HardwareProfile> _detect;

        public MainWindow() : this(new ProcessRunner(), HardwareProfile.Detect) { }

        public MainWindow(IProcessRunner runner, Func<HardwareProfile> detect)
        {
            _detect = detect;
            InitializeComponent();
            _winget = new Winget(runner);
            _github = GithubInstaller.ForThisPc(runner);
            _catalog = LoadCatalog();
            _items = _catalog.Apps.Select(a => new AppItem(a)).ToList();
            foreach (var i in _items) i.PropertyChanged += Item_Changed;

            var view = new ListCollectionView(_items);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(AppItem.Category)));
            Apps.ItemsSource = view;
            Bundles.ItemsSource = _catalog.Bundles;
            if (IsAdmin()) AdminButton.Visibility = Visibility.Collapsed;
            Cleanup.Start(new Cleaner(runner, new MachineRegistry()), IsAdmin(), () => RestartAsAdmin(CleanupArg));
            if (Environment.GetCommandLineArgs().Contains(CleanupArg)) Tabs.SelectedIndex = 1;
            Loaded += OnLoaded;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        // Dark title bar. Windows versions without the attribute just return an error code.
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            int on = 1;
            DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref on, sizeof(int));
        }

        static Catalog LoadCatalog()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            try { return Catalog.Load(dir); }
            catch (Exception e) when (e is InvalidDataException || e is IOException)
            {
                MessageBox.Show("catalog.json okunamadı, yerleşik liste kullanılacak.\n\n" + e.Message, "FreshKit");
                return Catalog.Load(Path.Combine(dir, "yok"));
            }
        }

        async void OnLoaded(object sender, RoutedEventArgs e)
        {
            var pc = await Task.Run(_detect);
            foreach (var i in _items) i.Incompatible = pc.WhyNot(i.Entry);
            Pc.Text = "Bilgisayarınız: " + pc.Summary;
            if (!await _winget.IsAvailableAsync())
            {
                Warning.Visibility = Visibility.Visible;
                Status.Text = "winget olmadan kurulum yapılamaz.";
                return;
            }
            Status.Text = "Kurulu programlar kontrol ediliyor...";
            var installed = await _winget.InstalledIdsAsync();
            foreach (var i in _items)
                i.IsInstalled = i.Entry.Source == "github" ? _github.IsInstalled(i.Entry) : installed.Contains(i.Entry.Id);
            _ready = true;
            UpdateCount();
        }

        bool Busy => _cancel != null;

        void Item_Changed(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AppItem.IsSelected) && !Busy) UpdateCount();
        }

        List<AppItem> Selected() => _items.Where(i => i.IsSelected).ToList();

        void UpdateCount()
        {
            var selected = Selected();
            int skip = selected.Count(i => i.IsInstalled);
            int count = selected.Count - skip;
            InstallButton.Content = count > 0 ? $"Seçilenleri kur ({count})" : "Seçilenleri kur";
            InstallButton.IsEnabled = _ready && count > 0;
            if (_ready)
                Status.Text = skip > 0 ? $"{count} program kurulacak, {skip} tanesi zaten kurulu." : $"{count} program seçildi.";
        }

        void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            var q = Search.Text.Trim();
            var view = (ListCollectionView)Apps.ItemsSource;
            view.Filter = o => q.Length == 0
                || ((AppItem)o).Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0
                || ((AppItem)o).Category.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        void Select(IEnumerable<string> ids)
        {
            var set = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
            foreach (var i in _items.Where(i => set.Contains(i.Entry.Id))) i.IsSelected = true;
        }

        void Bundle_Click(object sender, RoutedEventArgs e) => Select(((Bundle)((Button)sender).DataContext).Ids);

        void AllowAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _items) i.AllowIncompatible = AllowAll.IsChecked == true;
        }

        void Clear_Click(object sender, RoutedEventArgs e)
        {
            foreach (var i in _items) i.IsSelected = false;
        }

        void Save_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog { Filter = "FreshKit listesi (*.json)|*.json", FileName = "freshkit-listem.json" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                Profile.Save(dlg.FileName, Selected().Select(i => i.Entry.Id));
                Status.Text = "Liste kaydedildi: " + dlg.FileName;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Kaydedilemedi: " + ex.Message, "FreshKit");
            }
        }

        void Load_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "FreshKit listesi (*.json)|*.json" };
            if (dlg.ShowDialog(this) != true) return;
            try { LoadProfile(dlg.FileName); }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, "Liste yüklenemedi: " + ex.Message, "FreshKit");
            }
        }

        public void LoadProfile(string path)
        {
            var ids = Profile.Load(path);
            Clear_Click(null, null);
            Select(ids);
            UpdateCount();
            int unknown = ids.Count(id => !_items.Any(i => string.Equals(i.Entry.Id, id, StringComparison.OrdinalIgnoreCase)));
            if (unknown > 0) Status.Text += $" Listedeki {unknown} program katalogda yok, atlandı.";
            int unfit = _items.Count(i => !i.CanSelect && ids.Contains(i.Entry.Id, StringComparer.OrdinalIgnoreCase));
            if (unfit > 0) Status.Text += $" {unfit} program bu bilgisayara uymadığı için seçilmedi.";
        }

        void Install_Click(object sender, RoutedEventArgs e) => Install(Selected().Where(i => !i.IsInstalled).ToList());

        void Retry_Click(object sender, RoutedEventArgs e) => Install(_failed);

        List<AppItem> _failed = new List<AppItem>();

        async void Install(List<AppItem> items)
        {
            if (Busy || items.Count == 0) return;
            _cancel = new CancellationTokenSource();
            SetBusy(true);
            foreach (var i in _items) i.State = "";
            foreach (var i in items) i.State = "Sırada";
            Progress.Maximum = items.Count;
            Progress.Value = 0;

            AppItem current = null;
            var results = await new InstallQueue(_winget, OpenPage, _github).RunAsync(
                items.Select(i => i.Entry).ToList(),
                (n, app) =>
                {
                    current = items[n];
                    current.State = "Kuruluyor...";
                    Status.Text = $"Kuruluyor: {app.Name} ({n + 1}/{items.Count})";
                    AppendLog($"--- {app.Name} ({app.Id}) ---");
                },
                r =>
                {
                    current.State = r.Message;
                    if (r.Status != InstallStatus.Failed)
                    {
                        current.IsInstalled = r.Status != InstallStatus.PageOpened;
                        current.IsSelected = false;
                    }
                    AppendLog(r.Message);
                    Progress.Value++;
                },
                // Output arrives on a background thread.
                line => Dispatcher.BeginInvoke(new Action(() => AppendLog(line))),
                _cancel.Token);

            bool cancelled = _cancel.IsCancellationRequested;
            _cancel = null;
            SetBusy(false);
            foreach (var i in items.Skip(results.Count)) i.State = "Atlandı";
            _failed = items.Where(i => results.Any(r => r.App == i.Entry && r.Status == InstallStatus.Failed)).ToList();
            RetryButton.Visibility = _failed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateCount();

            int pages = results.Count(r => r.Status == InstallStatus.PageOpened);
            var summary = $"{(cancelled ? "Durduruldu" : "Bitti")}: {results.Count - _failed.Count - pages} kuruldu, {_failed.Count} başarısız";
            if (pages > 0) summary += $", {pages} indirme sayfası açıldı (oradan kurmanız gerekiyor)";
            if (_failed.Count > 0) summary += " (" + string.Join(", ", _failed.Select(i => i.Name)) + ")";
            if (results.Any(r => r.Status == InstallStatus.RebootRequired)) summary += ". Bilgisayarı yeniden başlatın";
            Status.Text = summary + ".";
            AppendLog(Status.Text);
        }

        void SetBusy(bool busy)
        {
            Apps.IsEnabled = Bundles.IsEnabled = ClearButton.IsEnabled = LoadButton.IsEnabled = AdminButton.IsEnabled = AllowAll.IsEnabled = !busy;
            InstallButton.IsEnabled = !busy;
            CancelButton.IsEnabled = true;
            CancelButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            if (busy) RetryButton.Visibility = Visibility.Collapsed;
        }

        void AppendLog(string line)
        {
            // Skip winget's spinner and progress bar redraws.
            if (string.IsNullOrWhiteSpace(line) || Regex.IsMatch(line, @"^\s*[-\\|/]\s*$|[█▒]")) return;
            Log.AppendText(line.Trim() + Environment.NewLine);
            Log.ScrollToEnd();
        }

        // Catalog.Parse has already limited these to https.
        static void OpenPage(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _cancel?.Cancel();
            CancelButton.IsEnabled = false;
            Status.Text = "Devam eden kurulum bitince durulacak...";
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (Busy && MessageBox.Show(this, "Kurulum sürüyor. Kapatırsanız sıradakiler kurulmaz. Kapatılsın mı?",
                    "FreshKit", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                e.Cancel = true;
            else if (Cleanup.Busy)
            {
                MessageBox.Show(this, "Temizlik sürüyor. Yarım kalmaması için bitmesini bekleyin.", "FreshKit");
                e.Cancel = true;
            }
            base.OnClosing(e);
        }

        static bool IsAdmin()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        void Admin_Click(object sender, RoutedEventArgs e) => RestartAsAdmin("");

        void RestartAsAdmin(string args)
        {
            if (Busy)
            {
                MessageBox.Show(this, "Önce süren kurulumun bitmesini bekleyin.", "FreshKit");
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, args) { UseShellExecute = true, Verb = "runas" });
                Close();
            }
            catch (Win32Exception) { } // the user declined the UAC prompt
        }

        void GetWinget_Click(object sender, RoutedEventArgs e) =>
            Process.Start(new ProcessStartInfo("https://aka.ms/getwinget") { UseShellExecute = true });
    }
}
