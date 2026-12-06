using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace RetroPlanner.Ui;

/// <summary>
/// Colour schemes in a DOS-era style: blue desktop, grey menu and status bars,
/// grey dialogs. Uses the 16 classic console colours only, so it renders the same
/// in Windows Terminal and the classic console.
/// </summary>
internal static class Theme
{
    public const string Desktop = "RetroDesktop";

    public static void ApplyClassic()
    {
        var desktop = new Scheme(new Attribute(ColorName16.White, ColorName16.Blue))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.Cyan),
            HotNormal = new Attribute(ColorName16.BrightYellow, ColorName16.Blue),
            HotFocus = new Attribute(ColorName16.BrightYellow, ColorName16.Cyan),
            Disabled = new Attribute(ColorName16.Gray, ColorName16.Blue),
        };

        var bars = new Scheme(new Attribute(ColorName16.Black, ColorName16.Gray))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.Green),
            HotNormal = new Attribute(ColorName16.Red, ColorName16.Gray),
            HotFocus = new Attribute(ColorName16.Red, ColorName16.Green),
            Disabled = new Attribute(ColorName16.DarkGray, ColorName16.Gray),
        };

        var dialog = new Scheme(new Attribute(ColorName16.Black, ColorName16.Gray))
        {
            Focus = new Attribute(ColorName16.White, ColorName16.Blue),
            HotNormal = new Attribute(ColorName16.Red, ColorName16.Gray),
            HotFocus = new Attribute(ColorName16.BrightYellow, ColorName16.Blue),
            Disabled = new Attribute(ColorName16.DarkGray, ColorName16.Gray),
        };

        var error = new Scheme(new Attribute(ColorName16.White, ColorName16.Red))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.Gray),
            HotNormal = new Attribute(ColorName16.BrightYellow, ColorName16.Red),
            HotFocus = new Attribute(ColorName16.Red, ColorName16.Gray),
        };

        SchemeManager.AddScheme(Desktop, desktop);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Base)!, desktop);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Menu)!, bars);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Dialog)!, dialog);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Error)!, error);
    }
}
