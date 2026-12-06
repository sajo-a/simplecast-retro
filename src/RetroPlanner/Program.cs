using RetroPlanner;
using RetroPlanner.Diagnostics;
using RetroPlanner.Ui;
using Terminal.Gui.App;

// Command-line switches for checks that need no screen.
if (args.Contains("--version", StringComparer.OrdinalIgnoreCase))
{
    Console.WriteLine($"{AppInfo.Name} {AppInfo.Version}");
    return 0;
}

if (args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
{
    return SmokeTest.Run(Console.Out);
}

Theme.ApplyClassic();

using IApplication app = Application.Create().Init();
using var main = new MainWindow(app);
app.Run(main);
return 0;
