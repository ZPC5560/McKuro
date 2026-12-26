using McKuro.Core.Services.Game;
using McKuro.Services;

namespace McKuro.ViewModels;

public sealed partial class LauncherViewModel
{
    // 当前游戏由主窗口左侧游戏切换栏统一驱动；本页不再单独放游戏切换下拉框。
    private int _selectionGeneration;
    private bool _wavesNavigationDeferred;
    private KuroGame _selectedGame;
    private bool _pageVisible;

    public PunishLauncherViewModel Punish { get; }
    public bool IsPunishSelected => _selectedGame == KuroGame.Punish;
    public bool PlayWavesVideo => !IsPunishSelected && VideoEnabled;

    public int GameIndex => IsPunishSelected ? 1 : 0;

    internal bool CanChangeGameNow => !IsOperationRunning;
    internal KuroGame SelectedGlobalGame => _selectedGame;

    /// <summary>独立宿主（未挂载 MainWindowViewModel 的测试/预览）切页入口：走同一 ApplyGlobalGame 门控。</summary>
    internal void ApplyStandaloneGameForTest(int value)
    {
        if (value is 0 or 1 && value != GameIndex && !IsOperationRunning)
        {
            _pageVisible = true;
            ApplyGlobalGame(value == 1 ? KuroGame.Punish : KuroGame.Waves);
        }
    }

    /// <summary>由主窗口游戏协调器应用已裁决的全局游戏切换（协调器已完成门控与设置持久化）。</summary>
    internal void ApplyGlobalGame(KuroGame game)
    {
        if (_selectedGame == game) return;
        var wasPunish = IsPunishSelected;
        ++_selectionGeneration;
        _selectedGame = game;
        CloseGameMenu();
        IsResourceLevelPickerOpen = false;
        IsPackManagerOpen = false;
        OnPropertyChanged();
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(PlayWavesVideo));
        OnPropertyChanged(nameof(GameIndex));
        NotifyOperationStateChanged();

        if (IsPunishSelected)
        {
            Punish.SetPageActive(_pageVisible);
            if (_pageVisible) Punish.OnNavigatedTo();
            return;
        }

        Punish.SetPageActive(false);
        if (!_pageVisible || !wasPunish) return;
        if (_wavesNavigationDeferred || _needsReload)
        {
            _wavesNavigationDeferred = false;
            if (_needsReload) RefreshState();
        }
        OnNavigatedToWavesContent();
    }

    public override void SetPageActive(bool active)
    {
        _pageVisible = active;
        Punish.SetPageActive(active && IsPunishSelected);
    }

    internal void InitializeGlobalGame(bool active)
    {
        _selectedGame = AppServices.Settings.Current.SelectedGame == 1 ? KuroGame.Punish : KuroGame.Waves;
        _pageVisible = active;
        Punish.SetPageActive(active && IsPunishSelected);
        OnPropertyChanged(nameof(IsPunishSelected));
        OnPropertyChanged(nameof(PlayWavesVideo));
        OnPropertyChanged(nameof(GameIndex));
    }

    private void OnNavigatedToWavesContent()
    {
        // 复用 OnNavigatedTo 的鸣潮分支（OnNavigatedTo 顶部会按全局 SelectedGame 对齐，此时已对齐为 Waves）。
        OnNavigatedTo();
    }
}
