using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace McKuro.Views;

public partial class PunishRolesView : UserControl
{
    public PunishRolesView() => InitializeComponent();

    private void OnSkinGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (DataContext is ViewModels.PunishRolesViewModel vm)
            vm.SkinColumns = Math.Max(1, (int)(e.NewSize.Width / 190));
    }

    private void OnCommanderSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        var stacked = e.NewSize.Width < 876;
        Grid.SetRow(CommanderStats, stacked ? 1 : 0);
        Grid.SetColumn(CommanderStats, stacked ? 0 : 1);
        Grid.SetColumnSpan(CommanderStats, stacked ? 3 : 1);
        CommanderStats.Columns = e.NewSize.Width < 400 ? 2 : 4;
        CommanderStats.Width = stacked ? double.NaN : 448;
        CommanderStats.Margin = stacked ? new Thickness(0, 10, 0, 0) : default;
    }

    private void OnEquipmentSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is UniformGrid grid)
            grid.Columns = Math.Max(1, Math.Min(grid.Children.Count, (int)(e.NewSize.Width / 144)));
    }

    private void OnFrameChanged(object? sender, SelectionChangedEventArgs e)
    {
        BuildScroll?.ScrollToHome();
    }
}
