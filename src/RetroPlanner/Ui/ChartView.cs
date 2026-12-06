using RetroPlanner.Data.Charts;
using Terminal.Gui.ViewBase;

namespace RetroPlanner.Ui;

/// <summary>Draws a <see cref="DemandChart"/> to fit the view, coloured by the current theme.</summary>
internal sealed class ChartView : View
{
    private readonly IReadOnlyList<ChartMonth> _months;

    public ChartView(IReadOnlyList<ChartMonth> months)
    {
        _months = months;
        CanFocus = false;
    }

    /// <summary>Months drawn the last time the chart was shown, for the caption.</summary>
    public int MonthsShown { get; private set; }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        var size = Viewport.Size;
        var grid = DemandChart.Render(_months, size.Width, size.Height);
        MonthsShown = grid.MonthsShown;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                SetAttribute(Theme.Chart(grid.InkAt(x, y)));
                AddRune(x, y, new System.Text.Rune(grid.CharAt(x, y)));
            }
        }

        return true;
    }
}
