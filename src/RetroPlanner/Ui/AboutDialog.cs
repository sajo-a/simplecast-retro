using RetroPlanner.Data;
using RetroPlanner.Engine;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>About / Help screen: version, licence, privacy statement and data location.</summary>
internal static class AboutDialog
{
    public static string Text =>
        $"""
        {AppInfo.Name}
        Version {AppInfo.Version} · engine {EngineInfo.Version}
        {AppInfo.Copyright}
        {AppInfo.Tagline}

        Monthly SKU forecasts, safety stock and reorder
        suggestions from your own sales history.

        {AppInfo.Licence}

        Privacy:
        {AppInfo.Privacy.Replace(". ", "." + Environment.NewLine)}

        Data folder{(DataPaths.IsPortable ? " (portable)" : "")}:
        {DataPaths.DataFolder}
        """;

    public static void Show(IApplication app)
    {
        var body = new Label { X = 2, Y = 1, Text = Text };
        using var dialog = new Dialog
        {
            Title = "About",
            Width = Dim.Width(body) + 6,
            Height = Dim.Auto(),
        };

        // Plain [ OK ] button: the library's default decorations use glyphs that
        // classic console fonts cannot draw.
        var ok = new Button
        {
            Text = "[ _OK ]",
            NoDecorations = true,
            ShadowStyle = ShadowStyles.None,
            X = Pos.Center(),
            Y = Pos.Bottom(body) + 1,
        };
        ok.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(dialog);
        };

        dialog.Add(body, ok);
        ok.SetFocus();
        app.Run(dialog);
    }
}
