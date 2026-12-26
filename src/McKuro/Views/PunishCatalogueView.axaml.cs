using Avalonia.Controls;
using Avalonia.Interactivity;
using McKuro.ViewModels;

namespace McKuro.Views;

public partial class PunishCatalogueView : UserControl
{
    public PunishCatalogueView() => InitializeComponent();

    private async void OnOpenDetail(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PunishCatalogueViewModel vm)
        {
            await vm.OpenDetailAsync(async uri => TopLevel.GetTopLevel(this) is { } owner
                && await owner.Launcher.LaunchUriAsync(uri));
        }
    }
}
