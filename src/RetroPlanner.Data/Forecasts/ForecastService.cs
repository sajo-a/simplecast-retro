using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using RetroPlanner.Engine.Forecasting;
using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Data.Forecasts;

/// <summary>A forecast run: when, how far ahead, and the last closed month it used.</summary>
public sealed record ForecastRun(long Id, long OrgId, int Horizon, string LastPeriod, DateTime CreatedAtUtc, int Skus, int Skipped, double Seconds);

/// <summary>One candidate's holdout score, as stored in all_scores.</summary>
public sealed record StoredScore(string Method, double Score, double[] Parameters);

/// <summary>One forecast month with its planning range.</summary>
public sealed record ForecastMonth(string Period, double Forecast, double Low, double High);

/// <summary>A SKU's forecast in a run.</summary>
public sealed record SkuForecast(
    long SkuId,
    string SkuCode,
    string? Description,
    DemandClass Class,
    ForecastMethod Method,
    double[] Parameters,
    ScoreMetric Metric,
    double? Score,
    IReadOnlyList<StoredScore> Scores,
    int HoldoutMonths,
    double Sigma,
    Confidence Confidence,
    bool KeptPrevious,
    bool Overridden,
    string Explanation,
    string HistoryStart,
    int HistoryMonths,
    IReadOnlyList<ForecastMonth> Months);

/// <summary>Runs the forecast tournament for every SKU of an organisation and stores the results.</summary>
public sealed class ForecastService(Database db)
{
    public const int DefaultHorizon = 12;
    public const int MaxHorizon = 24;

    /// <summary>
    /// Forecasts every SKU with sales, using months up to the last closed month before
    /// <paramref name="today"/>. Each SKU's previous method (stability rule) and override
    /// are applied. Returns the new run.
    /// </summary>
    public ForecastRun Run(Org org, int horizon = DefaultHorizon, DateOnly? today = null)
    {
        if (horizon is < 1 or > MaxHorizon)
        {
            throw new RetroPlannerException($"Forecast horizon must be 1 to {MaxHorizon} months.");
        }

        var clock = Stopwatch.StartNew();
        string lastClosed = Period.LastClosed(today ?? DateOnly.FromDateTime(DateTime.Today));
        var last = ToYearMonth(lastClosed);

        using var c = db.Connect();
        var skus = SkuRepository.List(c, null, org.Id);
        var sales = LoadSales(c, org.Id);
        var previous = PreviousMethods(c, org.Id);

        var jobs = skus.Select(s => (Sku: s, Series: SeriesPreparer.Prepare(sales.GetValueOrDefault(s.Id) ?? [], last)))
            .Where(j => j.Series.Values.Length > 0)
            .ToList();
        if (jobs.Count == 0)
        {
            throw new RetroPlannerException($"No SKU has sales up to {Period.Label(lastClosed)}. Import sales history first.");
        }

        var outcomes = new ForecastOutcome[jobs.Count];
        Parallel.For(0, jobs.Count, i =>
        {
            var (sku, series) = jobs[i];
            outcomes[i] = Tournament.Run(new ForecastRequest(
                series.Values,
                horizon,
                previous.TryGetValue(sku.Id, out var p) ? p : null,
                ParseMethod(sku.MethodOverride)));
        });

        using var tx = c.BeginTransaction();
        long runId = InsertRun(c, tx, org.Id, horizon, lastClosed, jobs.Count, skus.Count - jobs.Count, clock.Elapsed.TotalSeconds);
        WriteResults(c, tx, org, runId, lastClosed, jobs, outcomes);
        UpdateSeconds(c, tx, runId, clock.Elapsed.TotalSeconds);
        tx.Commit();
        return new ForecastRepository(db).GetRun(runId);
    }

    private static Dictionary<long, List<(YearMonth, double)>> LoadSales(SqliteConnection c, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sku_id, period, qty FROM sales WHERE org_id = $org;";
        cmd.Parameters.AddWithValue("$org", orgId);
        var map = new Dictionary<long, List<(YearMonth, double)>>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            long sku = r.GetInt64(0);
            if (!map.TryGetValue(sku, out var list))
            {
                map[sku] = list = [];
            }

            list.Add((ToYearMonth(r.GetString(1)), r.GetDouble(2)));
        }

        return map;
    }

    /// <summary>Each SKU's method in the organisation's latest run, for the stability rule.</summary>
    private static Dictionary<long, ForecastMethod> PreviousMethods(SqliteConnection c, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT sku_id, method FROM forecast_result
            WHERE run_id = (SELECT MAX(id) FROM forecast_run WHERE org_id = $org);
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        var map = new Dictionary<long, ForecastMethod>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (Enum.TryParse<ForecastMethod>(r.GetString(1), out var m))
            {
                map[r.GetInt64(0)] = m;
            }
        }

        return map;
    }

    private static long InsertRun(SqliteConnection c, SqliteTransaction tx, long orgId, int horizon, string lastPeriod, int skus, int skipped, double seconds)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO forecast_run (org_id, horizon, last_period, created_at, skus, skipped, seconds)
            VALUES ($org, $h, $last, $now, $skus, $skipped, $sec) RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$h", horizon);
        cmd.Parameters.AddWithValue("$last", lastPeriod);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$skus", skus);
        cmd.Parameters.AddWithValue("$skipped", skipped);
        cmd.Parameters.AddWithValue("$sec", seconds);
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void UpdateSeconds(SqliteConnection c, SqliteTransaction tx, long runId, double seconds)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE forecast_run SET seconds = $s WHERE id = $id;";
        cmd.Parameters.AddWithValue("$s", seconds);
        cmd.Parameters.AddWithValue("$id", runId);
        cmd.ExecuteNonQuery();
    }

    private static void WriteResults(SqliteConnection c, SqliteTransaction tx, Org org, long runId, string lastClosed,
        List<(Sku Sku, PreparedSeries Series)> jobs, ForecastOutcome[] outcomes)
    {
        using var result = c.CreateCommand();
        result.Transaction = tx;
        result.CommandText = """
            INSERT INTO forecast_result (run_id, sku_id, demand_class, method, params, metric, score, all_scores, holdout,
                                         sigma, confidence, kept_previous, overridden, explanation, history_start, history_months)
            VALUES ($run, $sku, $class, $method, $params, $metric, $score, $all, $holdout,
                    $sigma, $conf, $kept, $over, $text, $start, $months);
            """;
        var rp = new Dictionary<string, SqliteParameter>();
        foreach (string name in new[] { "$run", "$sku", "$class", "$method", "$params", "$metric", "$score", "$all", "$holdout", "$sigma", "$conf", "$kept", "$over", "$text", "$start", "$months" })
        {
            rp[name] = result.Parameters.Add(name, SqliteType.Text);
        }

        using var value = c.CreateCommand();
        value.Transaction = tx;
        value.CommandText = "INSERT INTO forecast_value (run_id, sku_id, period, forecast, range_low, range_high) VALUES ($run, $sku, $p, $f, $lo, $hi);";
        value.Parameters.AddWithValue("$run", runId);
        var vSku = value.Parameters.Add("$sku", SqliteType.Integer);
        var vPeriod = value.Parameters.Add("$p", SqliteType.Text);
        var vF = value.Parameters.Add("$f", SqliteType.Real);
        var vLo = value.Parameters.Add("$lo", SqliteType.Real);
        var vHi = value.Parameters.Add("$hi", SqliteType.Real);

        for (int i = 0; i < jobs.Count; i++)
        {
            var (sku, series) = jobs[i];
            var o = outcomes[i];
            rp["$run"].Value = runId;
            rp["$sku"].Value = sku.Id;
            rp["$class"].Value = o.Class.ToString();
            rp["$method"].Value = o.Method.ToString();
            rp["$params"].Value = JsonSerializer.Serialize(o.Parameters);
            rp["$metric"].Value = o.Metric.ToString();
            rp["$score"].Value = (object?)o.Score ?? DBNull.Value;
            rp["$all"].Value = JsonSerializer.Serialize(o.Candidates.Select(s => new StoredScore(s.Method.ToString(), s.Score, [.. s.Parameters])));
            rp["$holdout"].Value = o.HoldoutMonths;
            rp["$sigma"].Value = o.Sigma;
            rp["$conf"].Value = o.Confidence.ToString();
            rp["$kept"].Value = o.KeptPrevious ? 1 : 0;
            rp["$over"].Value = o.Overridden ? 1 : 0;
            rp["$text"].Value = o.Explanation;
            rp["$start"].Value = series.Start.ToString();
            rp["$months"].Value = series.Values.Length;
            result.ExecuteNonQuery();

            var range = InventoryPlanner.PlanningRange(o.Forecast, o.Sigma, sku.EffectiveServiceLevel(org));
            vSku.Value = sku.Id;
            for (int h = 0; h < range.Count; h++)
            {
                vPeriod.Value = Period.Add(lastClosed, h + 1);
                vF.Value = range[h].Forecast;
                vLo.Value = range[h].Low;
                vHi.Value = range[h].High;
                value.ExecuteNonQuery();
            }
        }
    }

    internal static YearMonth ToYearMonth(string period)
    {
        var d = Period.FirstDay(period);
        return new YearMonth(d.Year, d.Month);
    }

    internal static ForecastMethod? ParseMethod(string? name) =>
        name is not null && Enum.TryParse<ForecastMethod>(name, out var m) ? m : null;
}
