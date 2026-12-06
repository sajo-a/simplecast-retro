using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using RetroPlanner.Data;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

/// <summary>
/// The PRD's v1 acceptance criteria that can be checked by a test. The others are covered
/// elsewhere: re-import gives 0 inserts and 0 updates and a corrected month is 1 update
/// (ImportTests), Jan and Apr sales give 0 for Feb and Mar (ForecastServiceTests), and the
/// golden cases match to 0.01 (ForecastGoldenTests, PlanningGoldenTests).
/// </summary>
public sealed class AcceptanceTests : IDisposable
{
    private readonly TestDatabase _t = new();

    [Fact]
    public void A_500_sku_36_month_file_imports_in_under_10_seconds_and_forecasts_in_under_30()
    {
        const int skus = 500;
        const int months = 36;
        var sb = new StringBuilder("Invoice date,Item code,Qty\n");
        var rng = new Random(36);
        for (int s = 0; s < skus; s++)
        {
            double level = 5 + rng.Next(300);
            for (int m = 0; m < months; m++)
            {
                var start = new DateOnly(2023, 11, 1).AddMonths(m);
                double season = 1 + (0.4 * Math.Sin((m + s) * Math.PI / 6));
                for (int line = 0; line < 3; line++)
                {
                    int qty = Math.Max(1, (int)Math.Round(level * season * (0.2 + (rng.NextDouble() * 0.27))));
                    sb.Append(start.AddDays(rng.Next(28)).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
                      .Append(",SKU-").Append(s.ToString("000", CultureInfo.InvariantCulture))
                      .Append(',').Append(qty).Append('\n');
                }
            }
        }

        Directory.CreateDirectory(_t.Folder);
        string path = Path.Combine(_t.Folder, "five-hundred.csv");
        File.WriteAllText(path, sb.ToString());
        var org = _t.Orgs.Create("Acceptance");

        var importClock = Stopwatch.StartNew();
        var preview = _t.Preview(org, ImportKind.Sales, TabularFileReader.Read(path), createUnknown: true);
        var batch = _t.Imports.Commit(preview, TestDatabase.Today);
        importClock.Stop();

        var forecastClock = Stopwatch.StartNew();
        var run = new ForecastService(_t.Db).Run(org, 12, TestDatabase.Today);
        forecastClock.Stop();

        Assert.Equal(skus * months, batch.Inserted);
        Assert.Equal(skus, run.Skus);
        Assert.True(importClock.Elapsed < TimeSpan.FromSeconds(10), $"Import took {importClock.Elapsed.TotalSeconds:0.0} s");
        Assert.True(forecastClock.Elapsed < TimeSpan.FromSeconds(30), $"Forecast took {forecastClock.Elapsed.TotalSeconds:0.0} s");

        // Every result names the winning method, metric and score, with every candidate's score.
        Assert.All(new ForecastRepository(_t.Db).Results(run.Id), r =>
        {
            Assert.NotNull(r.Score);
            Assert.True(r.Scores.Count >= 2, $"{r.SkuCode} has {r.Scores.Count} candidate scores");
            Assert.Contains(r.Scores, c => c.Method == r.Method.ToString() || r.KeptPrevious || r.Overridden);
        });
    }

    [Fact]
    public void The_engine_and_data_layers_reference_no_network_library()
    {
        foreach (var assembly in new[] { typeof(RetroPlanner.Engine.Forecasting.Tournament).Assembly, typeof(Database).Assembly })
        {
            var network = assembly.GetReferencedAssemblies()
                .Select(a => a.Name ?? string.Empty)
                .Where(n => n.StartsWith("System.Net", StringComparison.Ordinal))
                .ToList();
            Assert.True(network.Count == 0, $"{assembly.GetName().Name} references {string.Join(", ", network)}");
        }
    }

    public void Dispose() => _t.Dispose();
}
