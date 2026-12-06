using System.Globalization;
using System.Text;
using RetroPlanner.Data.Forecasts;

namespace RetroPlanner.Data.Charts;

/// <summary>What a chart cell shows, so the screen can colour it.</summary>
public enum ChartInk
{
    Blank,
    Axis,
    Sales,
    Forecast,
    RangeBelow,
    RangeAbove,
}

/// <summary>One month on the chart: its sales, or its forecast with the planning range.</summary>
public sealed record ChartMonth(string Period, double? Sales, ForecastMonth? Forecast);

/// <summary>A drawn chart: one line of text per row, and the ink of every cell.</summary>
public sealed class ChartGrid
{
    private readonly char[,] _chars;
    private readonly ChartInk[,] _inks;

    internal ChartGrid(int width, int height)
    {
        Width = width;
        Height = height;
        _chars = new char[height, width];
        _inks = new ChartInk[height, width];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                _chars[y, x] = ' ';
            }
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The value at the top of the scale.</summary>
    public double Top { get; internal set; }

    /// <summary>Months drawn; the oldest sales months are left out when the chart is too narrow.</summary>
    public int MonthsShown { get; internal set; }

    public char CharAt(int x, int y) => _chars[y, x];

    public ChartInk InkAt(int x, int y) => _inks[y, x];

    public string Line(int y)
    {
        var sb = new StringBuilder(Width);
        for (int x = 0; x < Width; x++)
        {
            sb.Append(_chars[y, x]);
        }

        return sb.ToString();
    }

    internal void Put(int x, int y, char c, ChartInk ink)
    {
        if (x >= 0 && x < Width && y >= 0 && y < Height)
        {
            _chars[y, x] = c;
            _inks[y, x] = ink;
        }
    }

    internal void Write(int x, int y, string text, ChartInk ink)
    {
        for (int i = 0; i < text.Length; i++)
        {
            Put(x + i, y, text[i], ink);
        }
    }
}

/// <summary>
/// A bar chart drawn with block characters from the classic console code page, so it shows
/// in any console font: monthly sales, then the forecast with its planning range.
/// </summary>
public static class DemandChart
{
    public const char SalesBar = '█';
    public const char ForecastBar = '▓';
    public const char RangeBelowBar = '▒';
    public const char RangeAboveBar = '░';
    public const char Tiny = '_';

    /// <summary>The legend line that explains the bar characters.</summary>
    public const string Legend = "█ sales   ▓ forecast   ▒ range below the forecast   ░ range above it   _ under half a step";

    private static readonly double[] NiceSteps = [1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10];

    /// <summary>Sales months followed by forecast months, ready to draw.</summary>
    public static IReadOnlyList<ChartMonth> Months(IEnumerable<(string Period, double Qty)> sales, IEnumerable<ForecastMonth> forecast) =>
        sales.Select(s => new ChartMonth(s.Period, s.Qty, null))
            .Concat(forecast.Select(f => new ChartMonth(f.Period, null, f)))
            .ToList();

    /// <summary>The smallest round number (1, 1.5, 2, 2.5, 3, 4, 5, 6 or 8 times a power of ten) at or above <paramref name="max"/>.</summary>
    public static double NiceTop(double max)
    {
        if (!(max > 0) || double.IsInfinity(max))
        {
            return 1;
        }

        double power = Math.Pow(10, Math.Floor(Math.Log10(max)));
        foreach (double step in NiceSteps)
        {
            double top = step * power;
            if (top >= max * (1 - 1e-12))
            {
                return top;
            }
        }

        return 10 * power;
    }

    /// <summary>
    /// Draws the chart in <paramref name="width"/> by <paramref name="height"/> cells: the bars,
    /// then an axis row, then a row of month labels. Each month is a bar 2 cells wide when there
    /// is room, otherwise 1, with a gap between bars. A cell is filled when the value reaches
    /// the middle of the cell.
    /// </summary>
    public static ChartGrid Render(IReadOnlyList<ChartMonth> months, int width, int height)
    {
        var grid = new ChartGrid(Math.Max(0, width), Math.Max(0, height));
        int plotHeight = height - 2;
        if (months.Count == 0 || plotHeight < 2)
        {
            grid.Write(0, 0, months.Count == 0 ? "No months to chart." : "Too little room for the chart.", ChartInk.Axis);
            return grid;
        }

        // The scale depends on the months shown, which depend on the room the scale labels
        // leave. Start from the labels for every month; if the labels for the months that fit
        // turn out wider, work it out again with that width.
        int middle = plotHeight / 2;
        int forecastCount = months.Count(m => m.Forecast is not null);
        int salesCount = months.Count - forecastCount;
        int labelWidth = LabelWidth(NiceTop(months.Max(Peak)), plotHeight, middle);
        int pitch = 2;
        List<ChartMonth> shown = [];
        double top = 1;
        for (int pass = 0; pass < 2; pass++)
        {
            int room = width - labelWidth - 1;
            pitch = months.Count * 3 <= room ? 3 : 2;
            int fit = room / pitch;
            if (fit < 1)
            {
                grid.Write(0, 0, "Too little room for the chart.", ChartInk.Axis);
                return grid;
            }

            int skip = Math.Max(0, salesCount - Math.Max(0, fit - forecastCount));
            shown = months.Skip(skip).Take(fit).ToList();
            top = NiceTop(shown.Max(Peak));
            int needed = LabelWidth(top, plotHeight, middle);
            if (needed <= labelWidth)
            {
                break;
            }

            labelWidth = needed;
        }

        int plotLeft = labelWidth + 1;
        double step = top / plotHeight;
        grid.Top = top;
        grid.MonthsShown = shown.Count;

        // Scale on the left: the top, the middle and 0 on the axis row.
        for (int y = 0; y < plotHeight; y++)
        {
            string label = y == 0 ? ScaleLabel(top, top) : y == middle ? ScaleLabel(MiddleValue(top, plotHeight, middle), top) : string.Empty;
            grid.Write(labelWidth - label.Length, y, label, ChartInk.Axis);
            grid.Put(labelWidth, y, label.Length > 0 ? '┤' : '│', ChartInk.Axis);
        }

        grid.Write(labelWidth - 1, plotHeight, "0", ChartInk.Axis);
        grid.Put(labelWidth, plotHeight, '└', ChartInk.Axis);
        for (int x = plotLeft; x < width; x++)
        {
            grid.Put(x, plotHeight, '─', ChartInk.Axis);
        }

        int barWidth = pitch - 1;
        int labelEnd = -1;
        for (int i = 0; i < shown.Count; i++)
        {
            var month = shown[i];
            int left = plotLeft + (i * pitch);
            for (int y = 0; y < plotHeight; y++)
            {
                double centre = (plotHeight - y - 0.5) * step;
                var (c, ink) = Cell(month, centre);
                if (y == plotHeight - 1 && Value(month) is double v && v > 0 && v < centre)
                {
                    (c, ink) = (Tiny, month.Forecast is null ? ChartInk.Sales : ChartInk.Forecast);
                }

                for (int b = 0; b < barWidth; b++)
                {
                    grid.Put(left + b, y, c, ink);
                }
            }

            // Month labels: the first month, then each January as the year.
            var date = Period.FirstDay(month.Period);
            string text = i == 0 ? date.ToString("MMM yy", CultureInfo.InvariantCulture)
                : date.Month == 1 ? date.Year.ToString(CultureInfo.InvariantCulture)
                : string.Empty;
            if (text.Length > 0 && left > labelEnd && left + text.Length <= width)
            {
                grid.Write(left, plotHeight + 1, text, ChartInk.Axis);
                labelEnd = left + text.Length;
            }
        }

        return grid;
    }

    private static (char, ChartInk) Cell(ChartMonth month, double centre)
    {
        if (month.Forecast is { } f)
        {
            if (centre <= f.Low)
            {
                return (ForecastBar, ChartInk.Forecast);
            }

            if (centre <= f.Forecast)
            {
                return (RangeBelowBar, ChartInk.RangeBelow);
            }

            return centre <= f.High ? (RangeAboveBar, ChartInk.RangeAbove) : (' ', ChartInk.Blank);
        }

        return month.Sales >= centre ? (SalesBar, ChartInk.Sales) : (' ', ChartInk.Blank);
    }

    private static double? Value(ChartMonth m) => m.Forecast?.Forecast ?? m.Sales;

    private static double Peak(ChartMonth m) => Math.Max(0, m.Forecast is { } f ? Math.Max(f.High, f.Forecast) : m.Sales ?? 0);

    /// <summary>The value at the top edge of the middle labelled row.</summary>
    private static double MiddleValue(double top, int plotHeight, int middle) => top * (plotHeight - middle) / plotHeight;

    private static int LabelWidth(double top, int plotHeight, int middle) =>
        Math.Max(ScaleLabel(top, top).Length, ScaleLabel(MiddleValue(top, plotHeight, middle), top).Length);

    /// <summary>Whole numbers on a scale of 10 or more; one decimal below that.</summary>
    private static string ScaleLabel(double value, double top) => top >= 10
        ? Math.Round(value).ToString("#,0", CultureInfo.InvariantCulture)
        : value.ToString("#,0.#", CultureInfo.InvariantCulture);
}
