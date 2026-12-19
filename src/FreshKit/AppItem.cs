using System.ComponentModel;

namespace FreshKit
{
    public class AppItem : INotifyPropertyChanged
    {
        bool _selected, _installed;
        string _state = "";

        public AppItem(AppEntry entry) { Entry = entry; }
        public AppEntry Entry { get; }
        public string Name => Entry.Name;
        public string Category => Entry.Category;
        public string Note => Incompatible ?? (Entry.Source == "web" ? "resmi sayfası açılır" : "");

        string _incompatible;
        bool _allow;
        /// <summary>Why this PC cannot use the app, or null.</summary>
        public string Incompatible { get => _incompatible; set { _incompatible = value; Recheck(); } }
        public bool AllowIncompatible { get => _allow; set { _allow = value; Recheck(); } }
        public bool CanSelect => _incompatible == null || _allow;

        void Recheck()
        {
            if (!CanSelect) IsSelected = false;
            Raise(nameof(CanSelect));
            Raise(nameof(Note));
        }
        public bool IsSelected { get => _selected; set { _selected = value && CanSelect; Raise(nameof(IsSelected)); } }
        public bool IsInstalled { get => _installed; set { _installed = value; Raise(nameof(IsInstalled)); } }
        public string State { get => _state; set { _state = value; Raise(nameof(State)); } }

        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
