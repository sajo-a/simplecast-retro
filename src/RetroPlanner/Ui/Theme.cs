using RetroPlanner.Data.Charts;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace RetroPlanner.Ui;

/// <summary>The two colour schemes the user can switch between.</summary>
internal enum ColourMode
{
    /// <summary>Blue desktop, grey menu and status bars, grey dialogs.</summary>
    Classic,

    /// <summary>Black background, white text, bright yellow and cyan highlights.</summary>
    HighContrast,
}

/// <summary>
/// Colour schemes in a DOS-era style, plus a high-contrast mode. Uses the 16 classic console
/// colours only, so it renders the same in Windows Terminal and the classic console. Screens
/// ask for their highlight colours here, so switching mode changes every screen.
/// </summary>
internal static class Theme
{
    public const string Desktop = "RetroDesktop";

    public static ColourMode Mode { get; private set; } = ColourMode.Classic;

    private static ColorName16 Back => Mode == ColourMode.Classic ? ColorName16.Blue : ColorName16.Black;

    private static Attribute RowFocus => Mode == ColourMode.Classic
        ? new Attribute(ColorName16.Black, ColorName16.Cyan)
        : new Attribute(ColorName16.Black, ColorName16.BrightCyan);

    public static ColourMode Parse(string? value) =>
        Enum.TryParse<ColourMode>(value, ignoreCase: true, out var mode) ? mode : ColourMode.Classic;

    public static void Apply(ColourMode mode)
    {
        Mode = mode;
        if (mode == ColourMode.Classic)
        {
            ApplyClassic();
        }
        else
        {
            ApplyHighContrast();
        }
    }

    /// <summary>Table cells that need attention: values from defaults, low confidence, no stock count.</summary>
    public static Scheme Flag() => new(new Attribute(ColorName16.BrightYellow, Back)) { Focus = RowFocus };

    /// <summary>Table cells that need action now, such as "Order now".</summary>
    public static Scheme Alert() => Mode == ColourMode.Classic
        ? new Scheme(new Attribute(ColorName16.BrightRed, Back)) { Focus = RowFocus }
        : new Scheme(new Attribute(ColorName16.White, ColorName16.Red)) { Focus = RowFocus };

    /// <summary>The colour of each kind of chart cell.</summary>
    public static Attribute Chart(ChartInk ink) => ink switch
    {
        ChartInk.Axis => new Attribute(Mode == ColourMode.Classic ? ColorName16.Gray : ColorName16.White, Back),
        ChartInk.Forecast => new Attribute(ColorName16.BrightYellow, Back),
        ChartInk.RangeBelow => new Attribute(ColorName16.BrightCyan, Back),
        ChartInk.RangeAbove => new Attribute(Mode == ColourMode.Classic ? ColorName16.Cyan : ColorName16.Gray, Back),
        _ => new Attribute(ColorName16.White, Back),
    };

    private static void ApplyClassic()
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

        Register(desktop, bars, dialog, error);
    }

    /// <summary>
    /// White on black with bright highlights: every pairing is a bright colour on black or
    /// black on a bright colour, for low vision, glare or a projector.
    /// </summary>
    private static void ApplyHighContrast()
    {
        var desktop = new Scheme(new Attribute(ColorName16.White, ColorName16.Black))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.BrightCyan),
            HotNormal = new Attribute(ColorName16.BrightYellow, ColorName16.Black),
            HotFocus = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
            Disabled = new Attribute(ColorName16.Gray, ColorName16.Black),
            Highlight = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
        };

        var bars = new Scheme(new Attribute(ColorName16.Black, ColorName16.White))
        {
            Focus = new Attribute(ColorName16.White, ColorName16.Black),
            HotNormal = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
            HotFocus = new Attribute(ColorName16.BrightYellow, ColorName16.Black),
            Disabled = new Attribute(ColorName16.DarkGray, ColorName16.White),
            Highlight = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
        };

        var dialog = new Scheme(new Attribute(ColorName16.White, ColorName16.Black))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.BrightCyan),
            HotNormal = new Attribute(ColorName16.BrightYellow, ColorName16.Black),
            HotFocus = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
            Disabled = new Attribute(ColorName16.Gray, ColorName16.Black),
            Highlight = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
        };

        var error = new Scheme(new Attribute(ColorName16.BrightYellow, ColorName16.Black))
        {
            Focus = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
            HotNormal = new Attribute(ColorName16.White, ColorName16.Black),
            HotFocus = new Attribute(ColorName16.Black, ColorName16.White),
            Highlight = new Attribute(ColorName16.Black, ColorName16.BrightYellow),
        };

        Register(desktop, bars, dialog, error);
    }

    private static void Register(Scheme desktop, Scheme bars, Scheme dialog, Scheme error)
    {
        SchemeManager.AddScheme(Desktop, desktop);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Base)!, desktop);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Menu)!, bars);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Dialog)!, dialog);
        SchemeManager.AddScheme(SchemeManager.SchemesToSchemeName(Schemes.Error)!, error);
    }
}
