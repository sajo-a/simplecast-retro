using Microsoft.Data.Sqlite;
using RetroPlanner.Data;
using RetroPlanner.Data.Demo;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Import;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Tests.Data;

public sealed class ForecastServiceTests : IDisposable
{
    private readonly TestDatabase _t = new();
    private readonly ForecastService _service;
    private readonly ForecastRepository _repo;

    public ForecastServiceTests()
    {
        _service = new ForecastService(_t.Db);
        _repo = new ForecastRepository(_t.Db);
    }

    [Fact]
    public void The_demo_company_forecasts_every_sku_with_sales()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        var run = _service.Run(org, 12, TestDatabase.Today);

        Assert.Equal("2026-11", run.LastPeriod);
        Assert.Equal(30, run.Skus);
        var results = _repo.Results(run.Id);
        Assert.Equal(30, results.Count);
        Assert.All(results, r =>
        {
            Assert.Equal(12, r.Months.Count);
            Assert.Equal("2026-12", r.Months[0].Period);
            Assert.All(r.Months, m => Assert.True(m.Low >= 0 && m.Low <= m.Forecast && m.Forecast <= m.High));
            Assert.False(string.IsNullOrWhiteSpace(r.Explanation));
        });

        // The seasonal and intermittent demo SKUs get the matching treatment.
        Assert.Equal(DemandClass.Intermittent, results.Single(r => r.SkuCode == "DHC-1016").Class);
        Assert.Contains(results.Where(r => r.SkuCode is "DHC-1007" or "DHC-1010" or "DHC-1011"), r => r.Method == ForecastMethod.HoltWinters);
        var newProduct = results.Single(r => r.SkuCode == "DHC-1020"); // launched 8 months ago
        Assert.Equal(8, newProduct.HistoryMonths);
        Assert.Equal(3, newProduct.HoldoutMonths);
    }

    [Fact]
    public void A_second_run_keeps_methods_unless_a_rival_is_more_than_10_percent_better()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        var first = _repo.Results(_service.Run(org, 12, TestDatabase.Today).Id);
        var second = _repo.Results(_service.Run(org, 12, TestDatabase.Today).Id);

        // Same data: the winners are unchanged and nothing needed the stability rule.
        Assert.Equal(first.Select(r => r.Method), second.Select(r => r.Method));
        Assert.DoesNotContain(second, r => r.KeptPrevious);
    }

    [Fact]
    public void A_method_override_is_used_and_recorded()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        var sku = _t.Skus.List(org.Id).Single(s => s.Code == "DHC-1001");
        _t.Skus.SetMethodOverride(org.Id, sku.Id, nameof(ForecastMethod.Naive));

        var r = _repo.Results(_service.Run(org, 6, TestDatabase.Today).Id).Single(x => x.SkuCode == "DHC-1001");
        Assert.Equal(ForecastMethod.Naive, r.Method);
        Assert.True(r.Overridden);
        Assert.Contains("override", r.Explanation);
        Assert.Equal(6, r.Months.Count);
    }

    [Fact]
    public void Gaps_are_zero_filled_and_skus_without_sales_are_skipped()
    {
        var org = _t.Orgs.Create("Gaps");
        _t.Import(org, ImportKind.Sku, TestDatabase.Table(["SKU"], ["JA"], ["NONE"]));
        _t.Import(org, ImportKind.Sales, TestDatabase.Table(["Date", "SKU", "Qty"], ["2026-01-10", "JA", 10], ["2026-04-10", "JA", 7]));

        var run = _service.Run(org, 3, TestDatabase.Today);
        Assert.Equal((1, 1), (run.Skus, run.Skipped));
        var r = _repo.Results(run.Id).Single();
        Assert.Equal("2026-01", r.HistoryStart);
        Assert.Equal(11, r.HistoryMonths); // Jan to Nov 2026, with Feb, Mar and May-Nov as 0
        Assert.Equal(DemandClass.Intermittent, r.Class);
    }

    [Fact]
    public void An_import_after_a_run_marks_the_forecast_as_out_of_date()
    {
        var org = DemoCompany.Load(_t.Db, TestDatabase.Today);
        var run = _service.Run(org, 12, TestDatabase.Today);
        Assert.False(_repo.DataChangedSince(run));
        _t.Import(org, ImportKind.Sales, TestDatabase.Table(["Date", "SKU", "Qty"], ["2026-11-03", "DHC-1001", 999]));
        Assert.True(_repo.DataChangedSince(run));
    }

    [Fact]
    public void Running_without_sales_or_with_a_bad_horizon_gives_a_plain_message()
    {
        var org = _t.Orgs.Create("Empty");
        Assert.Contains("Import sales", Assert.Throws<RetroPlannerException>(() => _service.Run(org, 12, TestDatabase.Today)).Message);
        Assert.Throws<RetroPlannerException>(() => _service.Run(org, 25, TestDatabase.Today));
    }

    [Fact]
    public void A_version_1_database_is_upgraded_in_place()
    {
        string path = Path.Combine(_t.Folder, "old.db");
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = Schema.V1 + "PRAGMA user_version = 1; INSERT INTO org (name, created_at) VALUES ('Kept', '2026-01-01T00:00:00.0000000Z');";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var db = Database.Open(path);
        Assert.Equal("Kept", new OrgRepository(db).List().Single().Name);
        Assert.Null(new ForecastRepository(db).LatestRun(1));
        using var check = db.Connect();
        Assert.Equal((long)Database.SchemaVersion, Database.Scalar(check, "PRAGMA user_version;"));
    }

    public void Dispose() => _t.Dispose();
}
