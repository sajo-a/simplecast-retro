using MiniExcelLib;
using MiniExcelLib.OpenXml;
using RetroPlanner.Data;
using RetroPlanner.Data.Demo;
using RetroPlanner.Data.Export;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Planning;
using RetroPlanner.Engine.Forecasting;
using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Tests.Data;

public sealed class PlanningServiceTests : IDisposable
{
    private readonly TestDatabase _t = new();

    private static readonly Org Org = new(1, "Test", DateTime.UtcNow, DateOrder.DayFirst, 7, 0.95, 1);

    private static Sku Sku(double? lead = 30, double? level = 0.95, double? onHand = 50, double? onOrder = 0, double? moq = null, double? pack = null) =>
        new(10, 1, "DHC-BOLT-M8", "Bolt", "EA", lead, level, moq, pack, onHand, onOrder);

    private static SkuForecast Forecast(double sigma, params double[] months) => new(
        10, "DHC-BOLT-M8", "Bolt", DemandClass.Stable, ForecastMethod.Ses, [0.3], ScoreMetric.Mape, 0.1, [],
        3, sigma, Confidence.High, false, false, "SES chosen", "2024-01", 36,
        months.Select((m, i) => new ForecastMonth($"2027-{i + 1:00}", m, m, m)).ToList());

    [Fact]
    public void Golden_case_A_matches_the_hand_calculation()
    {
        // docs/methods/planning.md, worked example A.
        var plan = PlanningService.Plan(Org, Sku(), Forecast(20, 100, 100, 100, 100));

        Assert.Equal(PlanStatus.OrderNow, plan.Status);
        Assert.Equal(46.52, plan.Result!.SafetyStock, 0.01);
        Assert.Equal(146.52, plan.Result.ReorderPoint, 0.01);
        Assert.Equal(246.52, plan.Result.OrderUpToLevel, 0.01);
        Assert.Equal(197, plan.OrderQuantity);
        Assert.Equal(15, plan.CoverDays!.Value, 6); // 50 units of a 100-a-month forecast
        Assert.Equal(2, plan.MonthsNeeded);
        Assert.False(plan.LeadTimeIsDefault);
    }

    [Fact]
    public void Stock_above_the_reorder_point_needs_no_order()
    {
        var plan = PlanningService.Plan(Org, Sku(onHand: 120, onOrder: 40), Forecast(20, 100, 100, 100, 100));

        Assert.Equal(PlanStatus.Ok, plan.Status);
        Assert.Equal(0, plan.OrderQuantity);
        Assert.Equal(48, plan.CoverDays!.Value, 6); // 160 units: one month, then 60 of the next 100
    }

    [Fact]
    public void Moq_and_pack_size_round_the_order_up()
    {
        var plan = PlanningService.Plan(Org, Sku(moq: 250, pack: 12), Forecast(20, 100, 100, 100, 100));

        Assert.Equal(252, plan.OrderQuantity); // 196.52 raised to 250, then 21 packs of 12
    }

    [Fact]
    public void A_sku_without_a_stock_count_is_not_ordered_but_shows_safety_stock()
    {
        var plan = PlanningService.Plan(Org, Sku(onHand: null), Forecast(20, 100, 100, 100, 100));

        Assert.Equal(PlanStatus.NoStockCount, plan.Status);
        Assert.Equal(46.52, plan.Result!.SafetyStock, 0.01);
        Assert.Equal(0, plan.OrderQuantity);
        Assert.Null(plan.CoverDays);
    }

    [Fact]
    public void Blank_lead_time_and_service_level_use_the_organisation_defaults()
    {
        var plan = PlanningService.Plan(Org, Sku(lead: null, level: null), Forecast(20, 100, 100, 100, 100));

        Assert.True(plan.LeadTimeIsDefault);
        Assert.True(plan.ServiceLevelIsDefault);
        Assert.Equal(7, plan.LeadTimeDays);
        Assert.Equal(0.95, plan.ServiceLevel);
        Assert.Equal(1.6449 * 20 * Math.Sqrt(37.0 / 30), plan.Result!.SafetyStock, 0.01);
    }

    [Fact]
    public void A_forecast_shorter_than_lead_time_plus_review_is_flagged_not_guessed()
    {
        // 45 days + 1 month review = 75 days, which needs 3 months.
        var plan = PlanningService.Plan(Org, Sku(lead: 45), Forecast(20, 100, 100));

        Assert.Equal(PlanStatus.ForecastTooShort, plan.Status);
        Assert.Equal(3, plan.MonthsNeeded);
        Assert.Null(plan.Result);
        Assert.Equal(0, plan.OrderQuantity);
    }

    [Fact]
    public void A_zero_forecast_orders_nothing_even_with_safety_stock()
    {
        // A discontinued SKU: forecast 0, but past errors still give a sigma.
        var plan = PlanningService.Plan(Org, Sku(onHand: 0), Forecast(12, 0, 0, 0, 0));

        Assert.Equal(PlanStatus.NoDemand, plan.Status);
        Assert.True(plan.Result!.SafetyStock > 0);
        Assert.Equal(0, plan.OrderQuantity);
    }

    [Theory]
    [InlineData(new double[] { 100, 100 }, 150, 45.0)]
    [InlineData(new double[] { 100, 100 }, 0, 0.0)]
    [InlineData(new double[] { 0, 100 }, 50, 45.0)]
    [InlineData(new double[] { 100, 100 }, 200, null)]
    [InlineData(new double[] { 0, 0 }, 10, null)]
    public void Cover_days_walk_through_the_forecast_months(double[] months, double stock, double? expected)
    {
        double? cover = PlanningService.CoverDays(months, stock);

        if (expected is null)
        {
            Assert.Null(cover);
        }
        else
        {
            Assert.Equal(expected.Value, cover!.Value, 6);
        }
    }

    [Fact]
    public void Demo_reorder_list_matches_the_planner_and_is_sorted_by_cover()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        new ForecastService(_t.Db).Run(org, 12, TestDatabase.Today);

        var snapshot = new PlanningService(_t.Db).Build(org);

        Assert.Equal(30, snapshot.Plans.Count);
        Assert.False(snapshot.DataChanged);
        Assert.NotEmpty(snapshot.ReorderList);
        Assert.All(snapshot.ReorderList, p =>
        {
            Assert.True(p.Result!.InventoryPosition <= p.Result.ReorderPoint);
            Assert.True(p.OrderQuantity > 0);
        });
        var covers = snapshot.ReorderList.Select(p => p.CoverDays ?? double.MaxValue).ToList();
        Assert.Equal(covers.OrderBy(c => c), covers);

        // Each plan is the planner's own answer for the SKU's current values.
        foreach (var p in snapshot.Plans.Where(p => p.Result is not null))
        {
            var direct = InventoryPlanner.Plan(new PlanningInput(
                p.Forecast.Months.Select(m => m.Forecast).ToArray(), p.Forecast.Sigma, p.LeadTimeDays, p.ServiceLevel,
                org.ReviewPeriodMonths, p.Sku.OnHand ?? 0, p.Sku.OnOrder ?? 0, p.Sku.Moq, p.Sku.PackSize));
            Assert.Equal(direct, p.Result);
        }
    }

    [Fact]
    public void Editing_on_hand_changes_the_plan_without_forecasting_again()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        new ForecastService(_t.Db).Run(org, 12, TestDatabase.Today);
        var service = new PlanningService(_t.Db);
        var due = service.Build(org).ReorderList.First();

        _t.Skus.UpdatePlanningFields(due.Sku with { OnHand = due.Result!.OrderUpToLevel * 2, OnOrder = 0 });

        var after = service.Build(org).Plans.Single(p => p.Sku.Id == due.Sku.Id);
        Assert.Equal(PlanStatus.Ok, after.Status);
        Assert.Equal(0, after.OrderQuantity);
        Assert.DoesNotContain(service.Build(org).ReorderList, p => p.Sku.Id == due.Sku.Id);
    }

    [Fact]
    public void Without_a_forecast_there_is_no_plan_and_no_export()
    {
        var org = _t.Orgs.Create("Empty Co");

        var snapshot = new PlanningService(_t.Db).Build(org);

        Assert.Null(snapshot.Run);
        Assert.Empty(snapshot.Plans);
        var ex = Assert.Throws<RetroPlannerException>(() => new ExportBuilder(_t.Db).Build(org));
        Assert.Contains("F5", ex.Message);
    }

    [Fact]
    public void Export_writes_five_sheets_that_read_back_from_excel()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        new ForecastService(_t.Db).Run(org, 12, TestDatabase.Today);
        var sheets = new ExportBuilder(_t.Db).Build(org);
        string path = Path.Combine(_t.Folder, "export.xlsx");

        var workbook = sheets.ToDictionary(s => s.Name, s => (object)s.Rows);
        MiniExcelV2.Exporters.GetOpenXmlExporter().Export(path, workbook, overwriteFile: true);

        var importer = MiniExcelV2.Importers.GetOpenXmlImporter();
        Assert.Equal(
            [ExportBuilder.SummarySheet, ExportBuilder.ForecastSheet, ExportBuilder.MonthSheet, ExportBuilder.ScoreSheet, ExportBuilder.ReorderSheet,
             ExportBuilder.NotesSheet, ExportBuilder.AiSheet],
            importer.GetSheetNames(path));

        var forecasts = importer.Query(path, hasHeaderRow: true, sheetName: ExportBuilder.ForecastSheet).Cast<IDictionary<string, object?>>().ToList();
        Assert.Equal(30, forecasts.Count);
        Assert.Contains("2026-12", forecasts[0].Keys);
        Assert.Contains("2027-11", forecasts[0].Keys);

        var months = importer.Query(path, hasHeaderRow: true, sheetName: ExportBuilder.MonthSheet).ToList();
        Assert.Equal(30 * 12, months.Count);

        var scores = importer.Query(path, hasHeaderRow: true, sheetName: ExportBuilder.ScoreSheet).Cast<IDictionary<string, object?>>().ToList();
        Assert.Equal(30, scores.Count(r => Equals(r["Used"], "Yes")));

        var reorder = importer.Query(path, hasHeaderRow: true, sheetName: ExportBuilder.ReorderSheet).Cast<IDictionary<string, object?>>().ToList();
        Assert.Equal(30, reorder.Count);
        int dueCount = new PlanningService(_t.Db).Build(org).ReorderList.Count;
        Assert.All(reorder.Take(dueCount), r => Assert.Equal("Order now", r["Status"]));
        Assert.All(reorder.Skip(dueCount), r => Assert.NotEqual("Order now", r["Status"]));
    }

    [Fact]
    public void Export_file_name_is_safe_for_windows()
    {
        var org = Org with { Name = "North/South: Stores" };

        Assert.Equal("RetroPlanner North_South_ Stores 2026-12-06.xlsx", ExportBuilder.DefaultFileName(org, TestDatabase.Today));
    }

    public void Dispose() => _t.Dispose();
}
