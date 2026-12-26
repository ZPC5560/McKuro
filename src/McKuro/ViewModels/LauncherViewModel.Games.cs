using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed partial class LauncherViewModel
{
    // 切换只改变启动页显示，不重定向鸣潮的全局服务。重新启动后仍默认展示鸣潮。
    private int _selectionGeneration;
    private bool _wavesNavigationDeferred;
    private KuroGame _selectedGame;

    public PunishLauncherViewModel Punish { get; }
    public IReadOnlyList<string> GameNames { get; } =
        [LanguageService.Get("Nav.Launcher"), LanguageService.Get("Launcher.Punish.Name")];
    public bool IsPunishSelected => _selectedGame == KuroGame.Punish;
    public bool PlayWavesVideo => !IsPunishSelected && VideoEnabled;

    public int GameIndex
    {
        get => IsPunishSelected ? 1 : 0;
        set
        {
            if (value is not (0 or 1) || value == GameIndex || IsOperationRunning) return;
            ++_selectionGeneration;
            _selectedGame = value == 1 ? KuroGame.Punish : KuroGame.Waves;
            CloseGameMenu();
            IsResourceLevelPickerOpen = false;
            IsPackManagerOpen = false;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsPunishSelected));
            OnPropertyChanged(nameof(PlayWavesVideo));
            NotifyOperationStateChanged();

            if (IsPunishSelected)
            {
                Punish.OnNavigatedTo();
                return;
            }

            Punish.SetPageActive(false);
            // 无变更时保留原始鸣潮页面。战双页期间收到的鸣潮目录/导航消息延迟到此处处理。
            if (_wavesNavigationDeferred || _needsReload)
            {
                _wavesNavigationDeferred = false;
                if (_needsReload) RefreshState();
                OnNavigatedTo();
            }
        }
    }

    public override void SetPageActive(bool active)
    {
        if (!active) Punish.SetPageActive(false);
    }
}
