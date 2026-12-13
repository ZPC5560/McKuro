using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using McKuro.ViewModels;

namespace McKuro.Views;

public partial class SettingsView : UserControl
{
    private SettingsViewModel? _vm;
    private SettingsSubTabItem? _displayedTab;

    public SettingsView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => BindScrollState(DataContext as SettingsViewModel);
        DetachedFromVisualTree += (_, _) => BindScrollState(null);
        DataContextChanged += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is not null) BindScrollState(DataContext as SettingsViewModel);
        };
    }

    private void BindScrollState(SettingsViewModel? vm)
    {
        if (_vm == vm) return;
        if (_vm is not null) _vm.PropertyChanged -= OnPanelChanged;
        _vm = vm;
        if (vm is not null) vm.PropertyChanged += OnPanelChanged;
        SwitchScrollTarget();
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SelectedSubTab) && _displayedTab != _vm?.SelectedSubTab)
        {
            SwitchScrollTarget();
        }
    }

    private void SwitchScrollTarget()
    {
        // SelectedSubTab 先于模板切换通知，此时可以取得旧面板尚未被钳制的偏移。
        if (_displayedTab is not null) _displayedTab.ScrollOffsetY = PanelScroll.Offset.Y;
        _displayedTab = null;
        PanelScroll.LayoutUpdated -= RestoreScroll;
        if (_vm?.SelectedSubTab is not null) PanelScroll.LayoutUpdated += RestoreScroll;
    }

    private void RestoreScroll(object? sender, EventArgs e)
    {
        // 只在新模板布局完成后执行一次。连续切换时，只有最后一个面板会写回位置。
        PanelScroll.LayoutUpdated -= RestoreScroll;
        _displayedTab = _vm?.SelectedSubTab;
        if (_displayedTab is not null) PanelScroll.Offset = new Vector(0, _displayedTab.ScrollOffsetY);
    }

    private async void OnLive2DPanelLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SettingsViewModel vm } && vm.IsLive2DSupported)
        {
            vm.RefreshLive2DStatus();
            await vm.ScanLive2DModelsAsync();
        }
    }
}
