using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using PropertyChanged;
using RPGMakerUtils.Messages;
using RPGMakerUtils.Models;
using RPGMakerUtils.Resources;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace RPGMakerUtils.ViewModels
{
    [AddINotifyPropertyChangedInterface]
    internal class SearchPasswordViewModel : CommonViewModel
    {
        public ObservableCollection<PasswordDialog> PasswordDialogs { get; private set; } = new ObservableCollection<PasswordDialog>();

        private PasswordDialog _selectedPasswordDialog;

        public PasswordDialog SelectedPasswordDialog
        {
            get => _selectedPasswordDialog;
            set
            {
                _selectedPasswordDialog = value;
                CopySelectedCommand.NotifyCanExecuteChanged();
            }
        }

        public IAsyncRelayCommand SearchPasswordCommand { get; private set; }

        public IRelayCommand CopySelectedCommand { get; private set; }

        public SearchPasswordViewModel()
        {
            SearchPasswordCommand = new AsyncRelayCommand(SearchPassword, CanSearchPassword);
            CopySelectedCommand = new RelayCommand(CopySelected, CanCopySelected);
            WeakReferenceMessenger.Default.Register<GameInfoUpdatedMessage>(this, (r, m) =>
            {
                if (!string.Equals(GamePath, m.Value.GamePath, StringComparison.OrdinalIgnoreCase))
                {
                    PasswordDialogs.Clear();
                    SelectedPasswordDialog = null;
                }
                GamePath = m.Value.GamePath;
                GameVersion = m.Value.GameVersion;
                UpdateGameDataFiles();
                SearchPasswordCommand.NotifyCanExecuteChanged();
            });
        }

        protected override void RefreshCommands() => SearchPasswordCommand.NotifyCanExecuteChanged();

        public Task SearchPassword() => RunExclusiveAsync(SearchAsync);

        private async Task SearchAsync()
        {

            PasswordDialogs.Clear();
            IEnumerable<PasswordDialog> newPasswordDialogs = await Task.Run(() =>
                RPGMakerPasswordFinder.GetPasswordsFromGameData(GameDataFiles));

            foreach (var passwordDialog in newPasswordDialogs)
            {
                PasswordDialogs.Add(passwordDialog);
            }

            MessageBox.Show(
                $"搜索完成, 找到 {PasswordDialogs.Count} 个可能的密码",
                "搜索完成",
                MessageBoxButton.OK,
                MessageBoxImage.Information
            );
        }

        public bool CanSearchPassword() => GameDataFiles.Count() != 0 && !IsRunning;

        public void CopySelected()
        {
            if (SelectedPasswordDialog != null)
            {
                Clipboard.SetText(SelectedPasswordDialog.Password);
            }
        }

        public bool CanCopySelected() => SelectedPasswordDialog != null && !string.IsNullOrWhiteSpace(SelectedPasswordDialog.Password);
    }
}
