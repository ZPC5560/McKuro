using Avalonia.Controls;

namespace McKuro.Views;

public partial class PunishRolesView : UserControl
{
    public PunishRolesView() => InitializeComponent();

    private void OnStatsSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Avalonia.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width < 424 ? 2 : 4;
    }

    private void OnProgressSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Avalonia.Controls.Primitives.UniformGrid grid)
            grid.Columns = e.NewSize.Width switch { < 440 => 1, < 720 => 2, _ => 3 };
    }
}
