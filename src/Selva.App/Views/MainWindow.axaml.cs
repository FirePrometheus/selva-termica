using Avalonia.Controls;
using Selva.App.Controls;
using Selva.App.ViewModels;

namespace Selva.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var curve = this.FindControl<CurveEditor>("Curve")!;
        curve.Edited += (_, _) => (DataContext as MainViewModel)?.SelectedFan?.CurveEdited();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm) vm.UriLauncher = uri => Launcher.LaunchUriAsync(uri);
        };
    }
}
