using RetroPlanner.Data;
using RetroPlanner.Data.Charts;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

public sealed class DemandChartTests : IDisposable
{
    private readonly TestDatabase _t = new();

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-5, 1)]
    [InlineData(1, 1)]
    [InlineData(7, 8)]
    [InlineData(0.7, 0.8)]
    [InlineData(30, 30)]
    [InlineData(31, 40)]
    [InlineData(101, 150)]
    [InlineData(999, 1000)]
    [InlineData(2500, 2500)]
    public void The_scale_tops_out_at_a_round_number(double max, double expected)
    {
        Assert.Equal(expected, DemandChart.NiceTop(max), 9);
    }

    [Fact]
    public void A_small_chart_draws_sales_forecast_and_range_exactly()
    {
        var months = DemandChart.Months(
            [("2026-11", 10), ("2026-12", 20)],
            [new ForecastMonth("2027-01", 20, 10, 30)]);

        var grid = DemandChart.Render(months, 12, 5);

        Assert.Equal(
            [
                "30┤      ░░ ",
                "20┤   ██ ▒▒ ",
                "  │██ ██ ▓▓ ",
                " 0└─────────",
                "   Nov 26   ",
            ],
            Enumerable.Range(0, grid.Height).Select(grid.Line));
        Assert.Equal(30, grid.Top);
        Assert.Equal(3, grid.MonthsShown);
        Assert.Equal(ChartInk.Sales, grid.InkAt(3, 2));
        Assert.Equal(ChartInk.Forecast, grid.InkAt(9, 2));
        Assert.Equal(ChartInk.RangeBelow, grid.InkAt(9, 1));
        Assert.Equal(ChartInk.RangeAbove, grid.InkAt(9, 0));
        Assert.Equal(ChartInk.Axis, grid.InkAt(2, 2));
    }

    [Fact]
    public void Scale_labels_are_never_cut_off()
    {
        // 9 bar rows on a scale to 100: the middle label is at 55.56, shown as 56.
        var months = DemandChart.Months([("2026-01", 100), ("2026-02", 40)], []);

        var grid = DemandChart.Render(months, 30, 11);

        Assert.StartsWith("100┤", grid.Line(0));
        Assert.StartsWith(" 56┤", grid.Line(4));
        Assert.StartsWith("  0└", grid.Line(9));
    }

    [Fact]
    public void A_narrow_chart_drops_the_oldest_sales_but_keeps_every_forecast_month()
    {
        var sales = Enumerable.Range(0, 36).Select(i => (Period.Add("2023-12", i), 50.0 + i));
        var forecast = Enumerable.Range(0, 12).Select(i => new ForecastMonth(Period.Add("2026-12", i), 80, 60, 100));
        var months = DemandChart.Months(sales, forecast);

        var grid = DemandChart.Render(months, 40, 8);

        int plotLeft = "100".Length + 1;
        int fit = (40 - plotLeft) / 2; // 1-cell bars with a gap: 48 months do not fit at 3 cells each
        Assert.Equal(fit, grid.MonthsShown);
        int bottom = grid.Height - 3;
        int lastBar = plotLeft + ((fit - 1) * 2);
        int firstForecastBar = plotLeft + ((fit - 12) * 2);
        Assert.Equal(ChartInk.Sales, grid.InkAt(plotLeft, bottom));
        Assert.Equal(ChartInk.Sales, grid.InkAt(firstForecastBar - 2, bottom));
        Assert.Equal(ChartInk.Forecast, grid.InkAt(firstForecastBar, bottom));
        Assert.Equal(ChartInk.Forecast, grid.InkAt(lastBar, bottom));
        Assert.Equal(100, grid.Top);
    }

    [Fact]
    public void A_month_too_small_for_one_cell_still_shows_a_mark()
    {
        var months = DemandChart.Months([("2026-01", 100), ("2026-02", 1), ("2026-03", 0)], []);

        var grid = DemandChart.Render(months, 20, 6);

        int bottom = grid.Height - 3;
        int plotLeft = "100".Length + 1;
        Assert.Equal(DemandChart.SalesBar, grid.CharAt(plotLeft, bottom));
        Assert.Equal(DemandChart.Tiny, grid.CharAt(plotLeft + 3, bottom));
        Assert.Equal(' ', grid.CharAt(plotLeft + 6, bottom));
    }

    [Fact]
    public void No_months_or_no_room_gives_a_message_instead_of_a_broken_chart()
    {
        Assert.StartsWith("No months", DemandChart.Render([], 40, 10).Line(0));
        var one = DemandChart.Months([("2026-01", 5)], []);
        Assert.StartsWith("Too little", DemandChart.Render(one, 40, 3).Line(0));
        Assert.Equal("To", DemandChart.Render(one, 2, 10).Line(0));
    }

    [Fact]
    public void Sales_history_for_the_chart_fills_gaps_up_to_the_forecast_month()
    {
        var org = _t.Orgs.Create("Chart");
        _t.Import(org, ImportKind.Sku, TestDatabase.Table(["SKU"], ["JA"]));
        _t.Import(org, ImportKind.Sales, TestDatabase.Table(["Date", "SKU", "Qty"], ["2026-01-10", "JA", 10], ["2026-04-10", "JA", 7], ["2026-04-20", "JA", -2]));
        long sku = _t.Skus.List(org.Id).Single().Id;

        var history = new ForecastRepository(_t.Db).SalesHistory(org.Id, sku, "2026-05");

        Assert.Equal(
            [("2026-01", 10.0), ("2026-02", 0.0), ("2026-03", 0.0), ("2026-04", 5.0), ("2026-05", 0.0)],
            history);
    }

    [Fact]
    public void Settings_are_saved_and_replaced()
    {
        var settings = new SettingsRepository(_t.Db);

        Assert.Null(settings.Get(SettingsRepository.ColourScheme));
        settings.Set(SettingsRepository.ColourScheme, "HighContrast");
        Assert.Equal("HighContrast", settings.Get(SettingsRepository.ColourScheme));
        settings.Set(SettingsRepository.ColourScheme, "Classic");
        Assert.Equal("Classic", new SettingsRepository(_t.Db).Get(SettingsRepository.ColourScheme));
    }

    public void Dispose() => _t.Dispose();
}
