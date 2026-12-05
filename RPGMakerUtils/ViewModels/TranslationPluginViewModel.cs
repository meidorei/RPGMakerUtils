using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using PropertyChanged;
using RPGMakerUtils.Messages;
using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace RPGMakerUtils.ViewModels
{
    [AddINotifyPropertyChangedInterface]
    internal class TranslationPluginViewModel : CommonViewModel
    {
        public string TranslateJsonPath { get; set; } = string.Empty;
        public string SelectedPluginVersion { get; set; } = PluginVersions.ComprehensiveTranslation;
        public IEnumerable<KeyValuePair<string, string>> AvailablePluginVersions { get; } = new[]
        {
            new KeyValuePair<string, string>("Comprehensive", PluginVersions.ComprehensiveTranslation),
            new KeyValuePair<string, string>("Broader", PluginVersions.BroaderTranslation),
            new KeyValuePair<string, string>("Faster", PluginVersions.FasterTranslation)
        };
        public string TranslationPluginPath => AssetFile(GameBackupLayout.Script);
        public string TargetJsonPath => AssetFile(GameBackupLayout.Dictionary);
        public IAsyncRelayCommand AddTranslationPluginCommand { get; }
        public IAsyncRelayCommand RestoreCommand { get; }

        public TranslationPluginViewModel()
        {
            AddTranslationPluginCommand = new AsyncRelayCommand(AddTranslationPluginAsync, CanAdd);
            RestoreCommand = new AsyncRelayCommand(() => RestoreFilesAsync(GameFeature.Plugin), () => CanChange(GameFeature.Plugin, true));
            WeakReferenceMessenger.Default.Register<GameInfoUpdatedMessage>(this, (r, m) =>
            {
                GamePath = m.Value.GamePath;
                GameVersion = m.Value.GameVersion;
                RefreshCommands();
            });
            WeakReferenceMessenger.Default.Register<TranslateJsonUpdatedMessage>(this, (r, m) =>
            {
                TranslateJsonPath = m.Value;
                AddTranslationPluginCommand.NotifyCanExecuteChanged();
            });
        }

        protected override void RefreshCommands()
        {
            AddTranslationPluginCommand.NotifyCanExecuteChanged();
            RestoreCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(TranslationPluginPath));
        }

        private bool CanAdd()
        {
            if (!CanChange(GameFeature.Plugin) || !File.Exists(TranslateJsonPath) || !File.Exists(GamePluginsJsPath)) return false;
            try { return !File.ReadAllText(GamePluginsJsPath).Contains("JtJsonTranslationManager"); }
            catch (IOException) { return false; }
            catch (System.UnauthorizedAccessException) { return false; }
        }

        private Task AddTranslationPluginAsync()
        {
            string root = GameWwwPath, dictionary = TranslateJsonPath, version = SelectedPluginVersion;
            return RunFileOperationAsync(() => GameModifications.InstallPlugin(root, dictionary, version));
        }
    }
}
