using System.ComponentModel;

namespace FreshKit
{
    public class CleanupItem : INotifyPropertyChanged
    {
        readonly bool _admin;
        CleanupState _state;
        bool _selected;
        string _result = "";

        public CleanupItem(CleanupFound found, bool admin) { Found = found; _state = found.State; _admin = admin; }
        public CleanupFound Found { get; }
        public CleanupEntry Entry => Found.Entry;
        public string Name => Entry.Name;
        public string Category => Entry.Category;
        public string Description => Entry.Description;
        public string Warning => Entry.Warning;

        bool IsPolicy => Entry.Kind == CleanupKind.Policy;
        public CleanupState State { get => _state; set { _state = value; if (value == CleanupState.Removed) IsSelected = false; RaiseAll(); } }
        public bool CanSelect => _admin && State == CleanupState.Present;
        public bool IsSelected { get => _selected; set { _selected = value && CanSelect; Raise(nameof(IsSelected)); } }

        public string StateText => State == CleanupState.Present ? (IsPolicy ? "Açık" : "Yüklü") : (IsPolicy ? "Kapalı" : "Silindi");
        public string ActionText => State == CleanupState.Present ? (IsPolicy ? "Kapat" : "Sil")
            : IsPolicy ? "Geri aç"
            : Entry.Kind == CleanupKind.Service ? "Geri yükle"
            : Found.StoreFamily != null ? "Mağazada aç" : "";
        public bool OpensStore => State == CleanupState.Removed && Entry.Kind == CleanupKind.App;
        public bool CanAct => _admin || OpensStore;

        /// <summary>Outcome of the last action.</summary>
        public string Result { get => _result; set { _result = value; Raise(nameof(Result)); } }

        void RaiseAll()
        {
            foreach (var n in new[] { nameof(CanSelect), nameof(StateText), nameof(ActionText), nameof(CanAct) }) Raise(n);
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
