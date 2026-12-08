using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Selva.App.ViewModels;
using Selva.App.Views;

namespace Selva.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Palette.Load();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainViewModel();
            desktop.MainWindow = new MainWindow { DataContext = vm };
            desktop.ShutdownRequested += (_, _) => vm.DisposeAsync().AsTask().Wait(2000);
            _ = vm.ConnectAsync(forceDemo: Program.Args.Contains("--demo"));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
