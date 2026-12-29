using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using McKuro.ViewModels;

namespace McKuro.Views;

public partial class ModuleLauncherView : UserControl
{
    public ModuleLauncherView() => InitializeComponent();

    private void OnOpenDirectory(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this)?.DataContext is MainWindowViewModel shell) shell.OpenCurrentGameDirectory();
    }
}

public sealed class ModulePageTemplate : IDataTemplate
{
    public bool Match(object? data) => data is ModulePage;
    public Control? Build(object? param) => (param as ModulePage)?.BuildView();
}
