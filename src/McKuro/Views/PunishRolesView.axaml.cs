using Avalonia.Controls;

namespace McKuro.Views;

public partial class PunishRolesView : UserControl
{
    public PunishRolesView() => InitializeComponent();

    private void OnSkinGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (DataContext is ViewModels.PunishRolesViewModel vm)
            vm.SkinColumns = Math.Max(1, (int)(e.NewSize.Width / 190));
    }

    private void OnStatsSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Avalonia.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width < 424 ? 2 : 4;
    }
}
