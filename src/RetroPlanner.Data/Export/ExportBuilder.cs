using System.Globalization;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Planning;
using RetroPlanner.Engine;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Data.Export;

/// <summary>One worksheet: a name and its rows, each row a column name → value map in column order.</summary>
public sealed record ExportSheet(string Name, IReadOnlyList<Dictionary<string, object?>> Rows);

/// <summary>
/// Builds the Excel export of one organisation: the latest forecasts, every method's holdout
/// score, the forecast months with their range, and the reorder plan. It only shapes the rows;
/// the app writes them to a workbook, so this library stays free of file-format code.
/// </summary>
public sealed class ExportBuilder(Database db)
{
    public const string SummarySheet = "About";
    public const string ForecastSheet = "Forecasts";
    public const string MonthSheet = "Forecast months";
    public const string ScoreSheet = "Method scores";
    public const string ReorderSheet = "Reorder plan";
    public const string NotesSheet = "Notes";
    public const string AiSheet = "AI advice";

    public IReadOnlyList<ExportSheet> Build(Org org, DateTime? nowUtc = null)
    {
        var snapshot = new PlanningService(db).Build(org);
        if (snapshot.Run is null)
        {
            throw new RetroPlannerException("There is no forecast to export yet. Run the forecast first (F5).");
        }

        var run = snapshot.Run;
        var plans = snapshot.Plans;
        return
        [
            new(SummarySheet, Summary(org, snapshot, nowUtc ?? DateTime.UtcNow)),
            new(ForecastSheet, plans.Select(p => ForecastRow(p, run)).ToList()),
            new(MonthSheet, plans.SelectMany(MonthRows).ToList()),
            new(ScoreSheet, plans.SelectMany(ScoreRows).ToList()),
            new(ReorderSheet, ReorderRows(snapshot)),
            new(NotesSheet, NoteRows(org)),
            new(AiSheet, AiRows(org)),
        ];
    }

    private List<Dictionary<string, object?>> NoteRows(Org org)
    {
        var skus = new SkuRepository(db).List(org.Id).ToDictionary(s => s.Code, s => s.Description, StringComparer.Ordinal);
        string orgNote = new OrgRepository(db).GetNote(org.Id);
        var orgRow = orgNote.Length == 0
            ? []
            : new[] { (Code: string.Empty, Period: "Organisation note", Text: orgNote) };
        var rows = orgRow.Concat(new NoteRepository(db).SkuNotes(org.Id).Select(kv => (Code: kv.Key, Period: string.Empty, Text: kv.Value))
            .Concat(new NoteRepository(db).SalesNotes(org.Id).Select(kv => (Code: kv.Key.SkuCode, Period: kv.Key.Period, Text: kv.Value)))
            .OrderBy(n => n.Code, StringComparer.OrdinalIgnoreCase).ThenBy(n => n.Period, StringComparer.Ordinal))
            .Select(n => new Dictionary<string, object?>
            {
                ["SKU"] = n.Code.Length == 0 ? null : n.Code,
                ["Description"] = n.Code.Length == 0 ? null : skus.GetValueOrDefault(n.Code),
                ["Month"] = n.Period.Length == 0 ? "SKU note" : n.Period,
                ["Note"] = n.Text,
            }).ToList();
        return rows.Count > 0 ? rows : [new() { ["SKU"] = null, ["Description"] = null, ["Month"] = null, ["Note"] = "No notes." }];
    }

    /// <summary>The latest AI advice per SKU. Advisory: none of it is used in the other sheets.</summary>
    private List<Dictionary<string, object?>> AiRows(Org org)
    {
        var rows = new AiStore(db).LatestBySku(org.Id)
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new Dictionary<string, object?>
            {
                ["SKU"] = kv.Key,
                ["Asked"] = kv.Value.AtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture),
                ["Connection"] = kv.Value.Connection,
                ["AI suggested order"] = kv.Value.Insight.SuggestedOrder,
                ["AI extra safety stock"] = kv.Value.Insight.ExtraSafetyStock,
                ["Advice"] = kv.Value.Insight.Advice,
                ["Reasons"] = string.Join("; ", kv.Value.Insight.Reasons),
                ["Notes used"] = string.Join("; ", kv.Value.Insight.NotesUsed),
                ["Assumptions"] = string.Join("; ", kv.Value.Insight.Assumptions),
            }).ToList();
        return rows.Count > 0
            ? rows
            : [new() { ["SKU"] = null, ["Advice"] = "No AI advice yet. It is optional: press F12 in RetroPlanner to ask your own AI service." }];
    }

    /// <summary>A file name for the export, safe for Windows: "RetroPlanner Demo Co 2026-12-06.xlsx".</summary>
    public static string DefaultFileName(Org org, DateOnly today)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string name = new(org.Name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return $"RetroPlanner {name.Trim()} {today:yyyy-MM-dd}.xlsx";
    }

    private static List<Dictionary<string, object?>> Summary(Org org, PlanningSnapshot s, DateTime nowUtc)
    {
        var run = s.Run!;
        var lines = new (string Item, object? Value)[]
        {
            ("Organisation", org.Name),
            ("Exported", nowUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)),
            ("Forecast run", run.CreatedAtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)),
            ("Sales used up to", Period.Label(run.LastPeriod)),
            ("Months forecast", run.Horizon),
            ("SKUs forecast", run.Skus),
            ("SKUs to order now", s.Count(PlanStatus.OrderNow)),
            ("SKUs without a stock count", s.Count(PlanStatus.NoStockCount)),
            ("SKUs whose forecast is too short for the lead time", s.Count(PlanStatus.ForecastTooShort)),
            ("SKUs with no forecast demand (not ordered)", s.Count(PlanStatus.NoDemand)),
            ("SKUs not forecast (no sales)", s.NotForecast.Count),
            ("Review period (months)", org.ReviewPeriodMonths),
            ("Default lead time (days)", org.DefaultLeadTimeDays),
            ("Default service level", org.DefaultServiceLevel),
            ("Data changed since the run", s.DataChanged ? "Yes: forecast again before ordering" : "No"),
            ("Engine version", EngineInfo.Version),
            ("Methods", "docs/methods/forecasting.md and docs/methods/planning.md in the project repository"),
        };
        return lines.Select(l => new Dictionary<string, object?> { ["Item"] = l.Item, ["Value"] = l.Value }).ToList();
    }

    private static Dictionary<string, object?> ForecastRow(SkuPlan p, ForecastRun run)
    {
        var f = p.Forecast;
        var row = new Dictionary<string, object?>
        {
            ["SKU"] = f.SkuCode,
            ["Description"] = f.Description,
            ["Demand class"] = f.Class.ToString(),
            ["Method"] = Tournament.Name(f.Method),
            ["Set by override"] = f.Overridden ? "Yes" : "No",
            ["Kept from last run"] = f.KeptPrevious ? "Yes" : "No",
            ["Metric"] = Tournament.MetricName(f.Metric),
            ["Score"] = f.Score is double sc ? Round(f.Metric == ScoreMetric.Mae ? sc : sc * 100, 2) : null,
            ["Score unit"] = f.Metric == ScoreMetric.Mae ? "units" : "%",
            ["Confidence"] = f.Confidence.ToString(),
            ["History months"] = f.HistoryMonths,
            ["Holdout months"] = f.HoldoutMonths,
            ["Sigma"] = Round(f.Sigma, 2),
            ["Explanation"] = f.Explanation,
        };
        for (int i = 0; i < f.Months.Count && i < run.Horizon; i++)
        {
            row[f.Months[i].Period] = Round(f.Months[i].Forecast, 2);
        }

        row["Total"] = Round(f.Months.Sum(m => m.Forecast), 2);
        return row;
    }

    private static IEnumerable<Dictionary<string, object?>> MonthRows(SkuPlan p) =>
        p.Forecast.Months.Select((m, i) => new Dictionary<string, object?>
        {
            ["SKU"] = p.Forecast.SkuCode,
            ["Month"] = m.Period,
            ["Months ahead"] = i + 1,
            ["Forecast"] = Round(m.Forecast, 2),
            ["Range low"] = Round(m.Low, 2),
            ["Range high"] = Round(m.High, 2),
        });

    private static IEnumerable<Dictionary<string, object?>> ScoreRows(SkuPlan p)
    {
        var f = p.Forecast;
        return f.Scores.OrderBy(s => s.Score).Select((s, i) =>
        {
            var m = Enum.Parse<ForecastMethod>(s.Method);
            return new Dictionary<string, object?>
            {
                ["SKU"] = f.SkuCode,
                ["Rank"] = i + 1,
                ["Method"] = Tournament.Name(m),
                ["Metric"] = Tournament.MetricName(f.Metric),
                ["Score"] = Round(f.Metric == ScoreMetric.Mae ? s.Score : s.Score * 100, 4),
                ["Score unit"] = f.Metric == ScoreMetric.Mae ? "units" : "%",
                ["Parameters"] = ForecastText.Parameters(m, s.Parameters, string.Empty),
                ["Used"] = m == f.Method ? "Yes" : "No",
            };
        });
    }

    private static List<Dictionary<string, object?>> ReorderRows(PlanningSnapshot s)
    {
        // Order-now SKUs first, most urgent first, then the rest by SKU code.
        var ordered = s.ReorderList.Concat(s.Plans.Where(p => p.Status != PlanStatus.OrderNow));
        return ordered.Select(p =>
        {
            var r = p.Result;
            bool counted = p.Status is PlanStatus.OrderNow or PlanStatus.Ok;
            return new Dictionary<string, object?>
            {
                ["SKU"] = p.Sku.Code,
                ["Description"] = p.Sku.Description,
                ["Status"] = StatusText(p),
                ["On hand"] = p.Sku.OnHand,
                ["On order"] = p.Sku.OnOrder ?? 0,
                ["Lead time (days)"] = p.LeadTimeDays,
                ["Lead time source"] = p.LeadTimeIsDefault ? "default" : "SKU",
                ["Service level"] = p.ServiceLevel,
                ["Service level source"] = p.ServiceLevelIsDefault ? "default" : "SKU",
                ["Sigma"] = Round(p.Forecast.Sigma, 2),
                ["Safety stock"] = r is null ? null : Round(r.SafetyStock, 2),
                ["Lead-time demand"] = r is null ? null : Round(r.LeadTimeDemand, 2),
                ["Reorder point"] = r is null ? null : Round(r.ReorderPoint, 2),
                ["Order-up-to level"] = r is null ? null : Round(r.OrderUpToLevel, 2),
                ["Days of cover"] = p.CoverDays is double d ? Round(d, 1) : null,
                ["MOQ"] = p.Sku.Moq,
                ["Pack size"] = p.Sku.PackSize,
                ["Order before rounding"] = counted && r is not null ? Round(r.RawOrderQuantity, 2) : null,
                ["Suggested order"] = counted ? p.OrderQuantity : null,
            };
        }).ToList();
    }

    /// <summary>Short status words used on screen and in the export.</summary>
    public static string StatusText(SkuPlan p) => p.Status switch
    {
        PlanStatus.OrderNow => "Order now",
        PlanStatus.Ok => "OK",
        PlanStatus.NoStockCount => "No stock count",
        PlanStatus.NoDemand => "No forecast demand",
        _ => $"Needs {p.MonthsNeeded}-month forecast",
    };

    private static double Round(double v, int digits) => Math.Round(v, digits, MidpointRounding.AwayFromZero);
}
