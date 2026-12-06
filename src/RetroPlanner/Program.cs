using RetroPlanner;
using RetroPlanner.Data;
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

Database db;
try
{
    db = Database.Open(DataPaths.DatabasePath);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Could not open the database at {DataPaths.DatabasePath}: {ex.Message}");
    return 1;
}

Theme.Apply(Theme.Parse(new SettingsRepository(db).Get(SettingsRepository.ColourScheme)));

using IApplication app = Application.Create().Init();
using var main = new MainWindow(app, db);
app.Run(main);
return 0;
