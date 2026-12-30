using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FreshKit
{
    public partial class CleanupView : UserControl
    {
        Cleaner _cleaner;
        bool _admin;
        Action _restartAsAdmin;
        List<CleanupItem> _items = new List<CleanupItem>();

        public CleanupView() { InitializeComponent(); }

        /// <summary>True while something is being deleted or restored.</summary>
        public bool Busy { get; private set; }

        public void Start(Cleaner cleaner, bool admin, Action restartAsAdmin)
        {
            _cleaner = cleaner;
            _admin = admin;
            _restartAsAdmin = restartAsAdmin;
            if (admin) AdminBar.Visibility = Visibility.Collapsed;
            // Loaded fires every time the tab is opened; scan only the first time.
            RoutedEventHandler first = null;
            first = async (s, e) => { Loaded -= first; await ScanAsync(); };
            Loaded += first;
        }

        async Task ScanAsync()
        {
            RefreshButton.IsEnabled = false;
            Status.Text = "Bilgisayar inceleniyor...";
            var scan = await _cleaner.ScanAsync();
            _items = scan.Items.Select(f => new CleanupItem(f, _admin)).ToList();
            foreach (var i in _items) i.PropertyChanged += Item_Changed;
            var view = new ListCollectionView(_items);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupItem.Category)));
            Items.ItemsSource = view;
            RefreshButton.IsEnabled = true;
            UpdateCount();
            Status.Text = scan.Error ?? $"{_items.Count(i => i.State == CleanupState.Present)} öğe silinebilir veya kapatılabilir.";
        }

        void Item_Changed(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CleanupItem.IsSelected) && !Busy) UpdateCount();
        }

        void UpdateCount()
        {
            int count = _items.Count(i => i.IsSelected);
            RemoveButton.Content = count > 0 ? $"Seçilenleri sil ({count})" : "Seçilenleri sil";
            RemoveButton.IsEnabled = count > 0;
        }

        async void Refresh_Click(object sender, RoutedEventArgs e) => await ScanAsync();

        void Admin_Click(object sender, RoutedEventArgs e) => _restartAsAdmin();

        async void Remove_Click(object sender, RoutedEventArgs e) => await RemoveAsync(_items.Where(i => i.IsSelected).ToList());

        async void Action_Click(object sender, RoutedEventArgs e)
        {
            var item = (CleanupItem)((Button)sender).DataContext;
            if (item.State == CleanupState.Present) await RemoveAsync(new List<CleanupItem> { item });
            else if (item.OpensStore) OpenStore(item);
            else await RunAsync(new List<CleanupItem> { item }, i => _cleaner.RestoreAsync(i.Entry), CleanupState.Present);
        }

        void OpenStore(CleanupItem item)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?PFN=" + Uri.EscapeDataString(item.Found.StoreFamily)) { UseShellExecute = true });
            }
            catch (Win32Exception ex) { item.Result = "Microsoft Store açılamadı: " + ex.Message; }
        }

        async Task RemoveAsync(List<CleanupItem> items)
        {
            if (Busy || items.Count == 0) return;
            var lines = items.Select(i => "• " + i.Name + (i.Warning.Length > 0 ? ": " + i.Warning : ""));
            var text = "Şunlar silinecek veya kapatılacak:\n\n" + string.Join("\n", lines);
            if (items.Any(i => i.Entry.Kind == CleanupKind.App)) text += "\n\nUygulamalar bu bilgisayardaki tüm kullanıcılardan silinir.";
            if (items.Any(i => i.Entry.Kind == CleanupKind.Service)) text += "\n\nHizmetler tamamen silinir. Yedekleri saklanır, buradan geri yükleyebilirsiniz.";
            if (MessageBox.Show(Window.GetWindow(this), text + "\n\nDevam edilsin mi?", "FreshKit", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            await RunAsync(items, i => _cleaner.RemoveAsync(i.Entry, l => Dispatcher.BeginInvoke(new Action(() => AppendLog(l)))), CleanupState.Removed);
        }

        async Task RunAsync(List<CleanupItem> items, Func<CleanupItem, Task<CleanupResult>> action, CleanupState after)
        {
            if (Busy) return;
            Busy = true;
            Items.IsEnabled = RemoveButton.IsEnabled = RefreshButton.IsEnabled = false;
            Progress.Maximum = items.Count;
            Progress.Value = 0;
            int failed = 0;
            bool reboot = false;
            try
            {
                foreach (var i in items)
                {
                    Status.Text = $"İşleniyor: {i.Name} ({Progress.Value + 1}/{items.Count})";
                    var r = await action(i);
                    if (r.Ok) i.State = after; else failed++;
                    reboot |= r.Reboot;
                    i.Result = r.Message;
                    AppendLog(i.Name + ": " + r.Message);
                    Progress.Value++;
                }
            }
            finally
            {
                Busy = false;
                Items.IsEnabled = RefreshButton.IsEnabled = true;
                UpdateCount();
            }
            Status.Text = $"Bitti: {items.Count - failed} tamamlandı, {failed} başarısız." + (reboot ? " Bilgisayarı yeniden başlatın." : "");
        }

        void AppendLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Log.AppendText(line.Trim() + Environment.NewLine);
            Log.ScrollToEnd();
        }
    }
}
