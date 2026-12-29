using CommunityToolkit.Mvvm.ComponentModel;
using McKuro.Core.Services.Game;

namespace McKuro.ViewModels;

/// <summary>由主窗口在选中游戏改变时统一通知。页面只负责自己的数据及在途请求。</summary>
internal interface IGamePage
{
    void ApplyGlobalGame(KuroGame game);
}

/// <summary>ViewModel 基类。</summary>
public abstract class ViewModelBase : ObservableObject
{
    public virtual void SetPageActive(bool active) { }

    /// <summary>主窗口可见性变化(最小化/托盘隐藏或恢复)时由壳层通知。</summary>
    public virtual void SetShellVisible(bool visible) { }

    /// <summary>导航进入本页时由 <see cref="MainWindowViewModel.NavigateTo"/> 统一调用。</summary>
    public virtual void OnNavigatedTo() { }
}
