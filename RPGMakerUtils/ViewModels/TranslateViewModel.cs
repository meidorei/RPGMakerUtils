using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using PropertyChanged;
using RPGMakerUtils.Messages;
using RPGMakerUtils.Resources;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RPGMakerUtils.ViewModels
{
    [AddINotifyPropertyChangedInterface]
    internal class TranslateViewModel : CommonViewModel
    {
        public string TranslateJsonPath { get; set; } = string.Empty;
        public bool IsUnsafeMode { get; set; } = true;
        public IAsyncRelayCommand TranslateCommand { get; }
        public IAsyncRelayCommand RestoreCommand { get; }

        public TranslateViewModel()
        {
            TranslateCommand = new AsyncRelayCommand(TranslateAllAsync, CanTranslate);
            RestoreCommand = new AsyncRelayCommand(RestoreAsync, () => CanChange(GameFeature.Translation, true));
            WeakReferenceMessenger.Default.Register<GameInfoUpdatedMessage>(this, (r, m) =>
            {
                GamePath = m.Value.GamePath;
                GameVersion = m.Value.GameVersion;
                UpdateGameDataFiles();
                RefreshCommands();
            });
            WeakReferenceMessenger.Default.Register<TranslateJsonUpdatedMessage>(this, (r, m) =>
            {
                TranslateJsonPath = m.Value;
                TranslateCommand.NotifyCanExecuteChanged();
            });
        }

        protected override void RefreshCommands()
        {
            TranslateCommand.NotifyCanExecuteChanged();
            RestoreCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(GameDataBackupZipPath));
        }

        public bool CanTranslate() => GameDataFiles.Count != 0 && File.Exists(TranslateJsonPath)
            && File.Exists(GamePluginsJsPath) && CanChange(GameFeature.Translation);

        public Task TranslateAllAsync()
        {
            string root = GameWwwPath, dictionary = TranslateJsonPath;
            bool wide = IsUnsafeMode;
            var files = GameDataFiles.ToDictionary(f => "data/" + f.FileName, StringComparer.OrdinalIgnoreCase);
            var names = files.Values.Select(f => f.FileName).ToArray();
            IProgress<string> progress = new Progress<string>(path =>
            {
                if (files.TryGetValue(path, out var file)) file.IsDone = true;
            });
            return RunFileOperationAsync(() => GameModifications.Translate(root, dictionary, wide, names, progress.Report),
                complete => { foreach (var file in files.Values) file.IsDone = complete; });
        }

        public Task RestoreAsync() => RestoreFilesAsync(GameFeature.Translation, complete => UpdateGameDataFiles());
    }
}
