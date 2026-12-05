using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using PropertyChanged;
using RPGMakerUtils.Messages;
using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System.IO;
using System.Threading.Tasks;

namespace RPGMakerUtils.ViewModels
{
    [AddINotifyPropertyChangedInterface]
    internal class EditFontViewModel : CommonViewModel
    {
        public string SystemFontPath = "C:\\Windows\\Fonts";
        private string _font = "msyh.ttc";

        public string Font
        {
            get => _font;
            set
            {
                _font = value;
                OnPropertyChanged(nameof(Font));
                OnPropertyChanged(nameof(FontPath));
                EditFontCommand.NotifyCanExecuteChanged();
            }
        }

        public string FontPath => string.IsNullOrWhiteSpace(Font) || Font.IndexOfAny(Path.GetInvalidPathChars()) >= 0
            ? string.Empty : Path.Combine(SystemFontPath, Font);
        public string GameFontCssPath => GameVersion == RPGMakerVersion.MV ? AssetFile(GameBackupLayout.Css) : string.Empty;
        public string GameFontCssBackupPath => GameVersion == RPGMakerVersion.MV ? AssetFile(GameBackupLayout.Css + ".zip") : string.Empty;
        public IAsyncRelayCommand EditFontCommand { get; }
        public IAsyncRelayCommand RestoreCommand { get; }

        public EditFontViewModel()
        {
            EditFontCommand = new AsyncRelayCommand(EditFontAsync, CanEditFont);
            RestoreCommand = new AsyncRelayCommand(() => RestoreFilesAsync(GameFeature.Font),
                () => GameVersion == RPGMakerVersion.MV && CanChange(GameFeature.Font, true));
            WeakReferenceMessenger.Default.Register<GameInfoUpdatedMessage>(this, (r, m) =>
            {
                GamePath = m.Value.GamePath;
                GameVersion = m.Value.GameVersion;
                RefreshCommands();
            });
        }

        protected override void RefreshCommands()
        {
            EditFontCommand.NotifyCanExecuteChanged();
            RestoreCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(GameFontCssBackupPath));
        }

        public bool CanEditFont() => File.Exists(FontPath) && File.Exists(GameFontCssPath) && CanChange(GameFeature.Font);

        private Task EditFontAsync()
        {
            string root = GameWwwPath, font = FontPath;
            return RunFileOperationAsync(() => GameModifications.EditFont(root, font));
        }
    }
}
