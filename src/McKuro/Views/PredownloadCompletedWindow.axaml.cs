using Avalonia.Controls;
using Avalonia.Interactivity;

namespace McKuro.Views;

public partial class PredownloadCompletedWindow : Window
{
    public PredownloadCompletedWindow() : this(null) { }

    public PredownloadCompletedWindow(long? installedBytes)
    {
        InitializeComponent();
        InstalledSizeRow.IsVisible = installedBytes is > 0;
        if (installedBytes is > 0)
        {
            InstalledSizeText.Text = PredownloadSpecWindow.FormatInstalledSize(installedBytes.Value);
        }
    }

    private void OnDismiss(object? sender, RoutedEventArgs e) => Close();
}
