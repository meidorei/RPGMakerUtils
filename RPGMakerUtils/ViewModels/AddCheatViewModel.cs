using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using RPGMakerUtils.Messages;
using RPGMakerUtils.Resources;
using System;
using System.IO;
using System.Threading.Tasks;

namespace RPGMakerUtils.ViewModels
{
    internal class AddCheatViewModel : CommonViewModel
    {
        private CheatMovementSpeed movementSpeed;
        private double selectedMovementSpeed = CheatMovementSpeed.SuggestedSpeed;

        public IAsyncRelayCommand AddCheatCommand { get; }
        public IAsyncRelayCommand RestoreCommand { get; }
        public IAsyncRelayCommand ApplyMovementSpeedCommand { get; }
        public IAsyncRelayCommand ReleaseMovementSpeedCommand { get; }
        public string GameMainJsPath => AssetFile(GameBackupLayout.Main);
        public string GameMainJsBackupPath => AssetFile(GameBackupLayout.Main + ".zip");
        public string MovementSpeedStatus { get; private set; } = "请先导入 MV 或 MZ 游戏。";
        public bool CanSelectMovementSpeed => movementSpeed != null && !IsRunning;

        public double SelectedMovementSpeed
        {
            get => selectedMovementSpeed;
            set
            {
                if (SetProperty(ref selectedMovementSpeed, value))
                    ApplyMovementSpeedCommand.NotifyCanExecuteChanged();
            }
        }

        public AddCheatViewModel()
        {
            AddCheatCommand = new AsyncRelayCommand(AddCheatAsync, () => File.Exists(GameMainJsPath) && CanChange(GameFeature.Cheat));
            RestoreCommand = new AsyncRelayCommand(() => RestoreFilesAsync(GameFeature.Cheat, _ => ReloadMovementSpeed()), () => CanChange(GameFeature.Cheat, true));
            ApplyMovementSpeedCommand = new AsyncRelayCommand(() => SaveMovementSpeedAsync(SelectedMovementSpeed),
                () => CanSelectMovementSpeed && (!movementSpeed.IsFixed || movementSpeed.Speed != SelectedMovementSpeed));
            ReleaseMovementSpeedCommand = new AsyncRelayCommand(() => SaveMovementSpeedAsync(null),
                () => CanSelectMovementSpeed && movementSpeed.IsFixed);
            WeakReferenceMessenger.Default.Register<GameInfoUpdatedMessage>(this, (r, m) =>
            {
                GamePath = m.Value.GamePath;
                GameVersion = m.Value.GameVersion;
                ReloadMovementSpeed();
                RefreshCommands();
            });
        }

        private void ReloadMovementSpeed()
        {
            movementSpeed = null;
            if (string.IsNullOrEmpty(GameWwwPath))
                MovementSpeedStatus = "请先导入 MV 或 MZ 游戏。";
            else
            {
                try
                {
                    movementSpeed = CheatMovementSpeed.Load(GameWwwPath, GameVersion);
                    if (movementSpeed == null)
                        MovementSpeedStatus = "先点击下方的“安装作弊菜单”，即可设置移速。";
                    else if (movementSpeed.IsFixed)
                        MovementSpeedStatus = $"已固定为 {movementSpeed.Speed:0.##} 档。";
                    else
                        MovementSpeedStatus = "当前未固定，移速由存档或剧情决定。";
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MovementSpeedStatus = ex.Message + " 处理后可重新导入游戏。";
                }
            }
            double speed = movementSpeed?.Speed ?? CheatMovementSpeed.SuggestedSpeed;
            SelectedMovementSpeed = Math.Max(1, Math.Min(10, Math.Round(speed * 2, MidpointRounding.AwayFromZero) / 2));
        }

        protected override void RefreshCommands()
        {
            AddCheatCommand.NotifyCanExecuteChanged();
            RestoreCommand.NotifyCanExecuteChanged();
            ApplyMovementSpeedCommand.NotifyCanExecuteChanged();
            ReleaseMovementSpeedCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(CanSelectMovementSpeed));
            OnPropertyChanged(nameof(GameMainJsBackupPath));
        }

        private Task SaveMovementSpeedAsync(double? speed)
        {
            string root = GameWwwPath;
            var version = GameVersion;
            return RunExclusiveAsync(async () =>
            {
                try { await Task.Run(() => CheatMovementSpeed.Set(root, version, speed)); }
                finally { ReloadMovementSpeed(); }
            });
        }

        private Task AddCheatAsync()
        {
            string root = GameWwwPath;
            var version = GameVersion;
            return RunFileOperationAsync(() => GameModifications.AddCheat(root, version), _ => ReloadMovementSpeed());
        }
    }
}
