using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// The desktop: menu bar on top, blue work area, F-key bar at the bottom.
/// M0 only wires the keys that work today (F1, F10, Alt+X); the rest arrive with
/// the features behind them so the bar never shows a dead key.
/// </summary>
internal sealed class MainWindow : Runnable
{
    private readonly IApplication _app;

    public MainWindow(IApplication app)
    {
        _app = app;
        MenuBar.DefaultKey = Key.F10; // F9 is kept free for Export.
        Title = AppInfo.Name;
        Width = Dim.Fill();
        Height = Dim.Fill();
        BorderStyle = LineStyle.None;
        SchemeName = Theme.Desktop;

        var menu = new MenuBar(
        [
            new MenuBarItem("_File",
            [
                new MenuItem("E_xit", Key.X.WithAlt, Quit),
            ]),
            new MenuBarItem("_Help",
            [
                new MenuItem("_About...", Key.F1, ShowAbout),
            ]),
        ]);

        var welcome = new Window
        {
            Title = "Welcome",
            X = Pos.Center(),
            Y = Pos.Center(),
            Width = 64,
            Height = 11,
            BorderStyle = LineStyle.Double,
            SchemeName = Theme.Desktop,
        };
        welcome.Add(new Label
        {
            X = 2,
            Y = 1,
            Text = $"""
                {AppInfo.Name} {AppInfo.Version}

                This is the M0 shell. Organisations, imports and
                forecasts arrive in the next milestones.

                F1 About   F10 Menu   Alt+X Exit
                """,
        });

        var status = new StatusBar(
        [
            new Shortcut(Key.F1, "Help", ShowAbout) { BindKeyToApplication = true },
            new Shortcut(Key.F10, "Menu", () => menu.InvokeCommand(Command.HotKey)),
            new Shortcut(Key.X.WithAlt, "Exit", Quit) { BindKeyToApplication = true },
        ]);

        Add(menu, welcome, status);
    }

    private void ShowAbout() => AboutDialog.Show(_app);

    private void Quit() => _app.RequestStop();
}
