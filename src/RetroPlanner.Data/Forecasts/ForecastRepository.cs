using System.Text.Json;
using Microsoft.Data.Sqlite;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Data.Forecasts;

/// <summary>Reads stored forecast runs.</summary>
public sealed class ForecastRepository(Database db)
{
    public ForecastRun? LatestRun(long orgId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{RunSelect} WHERE org_id = $org ORDER BY id DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$org", orgId);
        return ReadRuns(cmd).SingleOrDefault();
    }

    public ForecastRun GetRun(long runId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{RunSelect} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", runId);
        return ReadRuns(cmd).SingleOrDefault() ?? throw new RetroPlannerException($"Forecast run {runId} no longer exists.");
    }

    /// <summary>
    /// A SKU's monthly sales as the forecast saw them: from its first sale to
    /// <paramref name="lastPeriod"/>, months without sales as 0 and negative months as 0.
    /// Read from the sales as they are now, so an import after the run shows here.
    /// </summary>
    public IReadOnlyList<(string Period, double Qty)> SalesHistory(long orgId, long skuId, string lastPeriod)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT period, qty FROM sales WHERE org_id = $org AND sku_id = $sku;";
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$sku", skuId);
        var months = new List<(YearMonth, double)>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                months.Add((ForecastService.ToYearMonth(r.GetString(0)), r.GetDouble(1)));
            }
        }

        var series = SeriesPreparer.Prepare(months, ForecastService.ToYearMonth(lastPeriod));
        return series.Values.Select((q, i) => (series.Start.AddMonths(i).ToString(), q)).ToList();
    }

    /// <summary>True when an import was committed or undone after the run, so its forecasts may be out of date.</summary>
    public bool DataChangedSince(ForecastRun run)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (SELECT 1 FROM import_batch
                           WHERE org_id = $org AND (created_at > $at OR undone_at > $at));
            """;
        cmd.Parameters.AddWithValue("$org", run.OrgId);
        cmd.Parameters.AddWithValue("$at", run.CreatedAtUtc.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar()) == 1;
    }

    /// <summary>Every SKU's forecast in a run, ordered by SKU code.</summary>
    public IReadOnlyList<SkuForecast> Results(long runId)
    {
        using var c = db.Connect();
        var months = new Dictionary<long, List<ForecastMonth>>();
        using (var v = c.CreateCommand())
        {
            v.CommandText = "SELECT sku_id, period, forecast, range_low, range_high FROM forecast_value WHERE run_id = $run ORDER BY sku_id, period;";
            v.Parameters.AddWithValue("$run", runId);
            using var r = v.ExecuteReader();
            while (r.Read())
            {
                long sku = r.GetInt64(0);
                if (!months.TryGetValue(sku, out var list))
                {
                    months[sku] = list = [];
                }

                list.Add(new ForecastMonth(r.GetString(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4)));
            }
        }

        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT f.sku_id, s.sku_code, s.description, f.demand_class, f.method, f.params, f.metric, f.score, f.all_scores,
                   f.holdout, f.sigma, f.confidence, f.kept_previous, f.overridden, f.explanation, f.history_start, f.history_months
            FROM forecast_result f JOIN sku s ON s.id = f.sku_id
            WHERE f.run_id = $run ORDER BY s.sku_code COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$run", runId);
        var list2 = new List<SkuForecast>();
        using var rr = cmd.ExecuteReader();
        while (rr.Read())
        {
            long skuId = rr.GetInt64(0);
            list2.Add(new SkuForecast(
                skuId,
                rr.GetString(1),
                rr.IsDBNull(2) ? null : rr.GetString(2),
                Enum.Parse<DemandClass>(rr.GetString(3)),
                Enum.Parse<ForecastMethod>(rr.GetString(4)),
                JsonSerializer.Deserialize<double[]>(rr.GetString(5))!,
                Enum.Parse<ScoreMetric>(rr.GetString(6)),
                rr.IsDBNull(7) ? null : rr.GetDouble(7),
                JsonSerializer.Deserialize<List<StoredScore>>(rr.GetString(8))!,
                rr.GetInt32(9),
                rr.GetDouble(10),
                Enum.Parse<Confidence>(rr.GetString(11)),
                rr.GetInt32(12) == 1,
                rr.GetInt32(13) == 1,
                rr.GetString(14),
                rr.GetString(15),
                rr.GetInt32(16),
                months.GetValueOrDefault(skuId) ?? []));
        }

        return list2;
    }

    private const string RunSelect = "SELECT id, org_id, horizon, last_period, created_at, skus, skipped, seconds FROM forecast_run";

    private static List<ForecastRun> ReadRuns(SqliteCommand cmd)
    {
        var list = new List<ForecastRun>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ForecastRun(r.GetInt64(0), r.GetInt64(1), r.GetInt32(2), r.GetString(3),
                OrgRepository.ParseUtc(r.GetString(4)), r.GetInt32(5), r.GetInt32(6), r.GetDouble(7)));
        }

        return list;
    }
}
