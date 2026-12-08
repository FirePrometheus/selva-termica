// Renders every tab of the app with the simulated backend and saves PNGs.
// Usage: dotnet run --project tools/Selva.Snap -- <output-folder> [width] [height]
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Selva.App;
using Selva.App.ViewModels;
using Selva.App.Views;

var outDir = args.Length > 0 ? args[0] : "screenshots";
int w = args.Length > 1 ? int.Parse(args[1]) : 1320, h = args.Length > 2 ? int.Parse(args[2]) : 860;
Directory.CreateDirectory(outDir);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

Palette.Load();
var vm = new MainViewModel();
var win = new MainWindow { DataContext = vm, Width = w, Height = h };
win.Show();
void Pump(int ms, Task? until = null)
{
    var end = DateTime.UtcNow.AddMilliseconds(ms);
    while (DateTime.UtcNow < end && !(until?.IsCompleted ?? false)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(15); }
}

// Await nothing on this thread: continuations run on the UI dispatcher, which only advances when pumped.
var connect = vm.ConnectAsync(forceDemo: true);
Pump(20000, connect);
if (!connect.IsCompleted) throw new TimeoutException("connect");
vm.SimulatedLoad = true;

Pump(9000);
var tabs = win.GetVisualDescendants().OfType<TabControl>().First();
string[] names = { "1-panel", "2-ventiladores", "3-componentes", "4-ajustes" };
for (int i = 0; i < names.Length; i++)
{
    tabs.SelectedIndex = i;
    if (i == 1) vm.SelectedFan = vm.Fans.First(f => f.Position == "front-1");
    Pump(1200);
    var frame = win.CaptureRenderedFrame();
    frame?.Save(Path.Combine(outDir, names[i] + ".png"));
    Console.WriteLine("saved " + names[i]);
}
var d = vm.DisposeAsync().AsTask(); Pump(3000, d);
