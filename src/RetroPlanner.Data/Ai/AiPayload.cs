using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Planning;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Data.Ai;

/// <summary>
/// Exactly what an AI request sends: a fixed instruction and one message with the chosen
/// SKUs' figures and notes. The user sees this text before anything is sent. The
/// organisation name is never part of it.
/// </summary>
public sealed record AiPayload(string System, string User, IReadOnlyList<string> SkuCodes, long RunId)
{
    /// <summary>Most SKUs one request may carry, so the answer stays complete and readable.</summary>
    public const int MaxSkus = 25;

    /// <summary>Months of sales history sent per SKU.</summary>
    public const int SalesMonths = 12;

    /// <summary>The whole text as previewed and stored: instruction, then message.</summary>
    public string Preview => $"--- Instruction to the AI ---\n{System}\n\n--- Message ---\n{User}";

    public const string Instruction = """
        You are a supply-chain planning assistant. You are reviewing a forecast and reorder plan
        made by RetroPlanner, an offline tool that forecasts monthly demand from sales history with
        standard statistical methods and works out safety stock, reorder point and order quantity.

        The figures you are given are deterministic calculations from past sales. They cannot know
        about things the history does not show. Your job is to evaluate them for each item and give
        forecast-related insights: whether the planner should order more, less or at a different
        time, or hold extra safety stock, and why.

        Rules:
        1. Do not recompute the statistical figures. Judge whether they should be adjusted.
        2. Read every note. Notes are written by the planner and may mention promotions, delivery
           dates, supplier locations, lead-time risks, stock-outs or one-off sales. The
           organisation note, when there is one, applies to every item: it may say where the
           business is and where goods ship from and to. When a note affects your advice, quote
           the part you relied on in notes_used.
        3. Do not invent facts. You have no live data (weather, news, supplier status, prices)
           unless your own tools give it to you. When you use general or seasonal knowledge, such
           as weather that is usual for a place and month, say so in assumptions and start that
           assumption with "General knowledge:".
        4. Give suggested_order (units to order now) and extra_safety_stock (units on top of the
           calculated safety stock) only when you have a reason; otherwise use null. Use the item's
           unit, whole numbers, never negative. If the plan is fine as it is, say so in advice.
        5. Keep advice to two or three sentences. Keep each reason and assumption to one sentence.
        6. Reply with one JSON object and nothing else: no Markdown, no code fence, no text
           before or after it. Use this shape, with one entry in items for every item you were sent:
        {
          "summary": "one or two sentences across all items",
          "items": [
            {
              "sku": "the item's sku exactly as given",
              "advice": "what the planner should do",
              "suggested_order": null,
              "extra_safety_stock": null,
              "reasons": ["..."],
              "notes_used": ["..."],
              "assumptions": ["..."]
            }
          ]
        }
        """;

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Builds the payload for the chosen SKU codes from the latest forecast run.</summary>
    public static AiPayload Build(Database db, Org org, IReadOnlyCollection<string> skuCodes, DateOnly? today = null)
    {
        if (skuCodes.Count == 0)
        {
            throw new RetroPlannerException("Choose at least one SKU to send.");
        }

        if (skuCodes.Count > MaxSkus)
        {
            throw new RetroPlannerException($"Choose at most {MaxSkus} SKUs per request; {skuCodes.Count} are chosen.");
        }

        var snapshot = new PlanningService(db).Build(org);
        var run = snapshot.Run ?? throw new RetroPlannerException("There is no forecast yet. Run the forecast first (F5).");
        var wanted = skuCodes.ToHashSet(StringComparer.Ordinal);
        var plans = snapshot.Plans.Where(p => wanted.Contains(p.Sku.Code))
            .OrderBy(p => p.Sku.Code, StringComparer.OrdinalIgnoreCase).ToList();
        var missing = wanted.Except(plans.Select(p => p.Sku.Code), StringComparer.Ordinal).ToList();
        if (missing.Count > 0)
        {
            throw new RetroPlannerException($"These SKUs have no forecast in the latest run: {string.Join(", ", missing)}.");
        }

        var forecasts = new ForecastRepository(db);
        var notes = new NoteRepository(db);
        var items = new JsonArray();
        foreach (var plan in plans)
        {
            var history = forecasts.SalesHistory(org.Id, plan.Sku.Id, run.LastPeriod);
            items.Add(Item(plan, history.TakeLast(SalesMonths).ToList(), notes.ForSku(org.Id, plan.Sku.Code)));
        }

        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        string orgNote = new OrgRepository(db).GetNote(org.Id);
        string context = orgNote.Length == 0
            ? string.Empty
            : "Organisation note (written by the planner; applies to every item):\n" + orgNote + "\n\n";
        string user =
            context +
            $"Today is {day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}. " +
            $"Sales are monthly totals up to {Period.Label(run.LastPeriod)}, the last finished month used by the forecast. " +
            $"The forecast was made on {run.CreatedAtUtc.ToLocalTime().ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}. " +
            "Reorder figures assume one review a month: safety stock covers the lead time plus that review period.\n\n" +
            $"Items ({plans.Count}):\n" + items.ToJsonString(Indented);

        return new AiPayload(Instruction.ReplaceLineEndings("\n"), user.ReplaceLineEndings("\n"),
            plans.Select(p => p.Sku.Code).ToList(), run.Id);
    }

    private static JsonObject Item(SkuPlan plan, IReadOnlyList<(string Period, double Qty)> sales, IReadOnlyList<Note> notes)
    {
        var sku = plan.Sku;
        var f = plan.Forecast;
        var monthNotes = notes.Where(n => !n.IsSkuNote).ToDictionary(n => n.Period, n => n.Text);
        var salesPeriods = sales.Select(s => s.Period).ToHashSet();

        var item = new JsonObject
        {
            ["sku"] = sku.Code,
            ["description"] = sku.Description,
            ["unit"] = sku.Uom,
            ["note"] = notes.FirstOrDefault(n => n.IsSkuNote)?.Text,
            ["lead_time_days"] = Round(plan.LeadTimeDays),
            ["lead_time_is_default"] = plan.LeadTimeIsDefault,
            ["service_level"] = (plan.ServiceLevel * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%",
            ["moq"] = Round(sku.Moq),
            ["pack_size"] = Round(sku.PackSize),
            ["on_hand"] = Round(sku.OnHand),
            ["on_order"] = Round(sku.OnOrder),
            ["forecast"] = new JsonObject
            {
                ["method"] = Tournament.Name(f.Method),
                ["demand_pattern"] = f.Class.ToString(),
                ["confidence"] = f.Confidence.ToString(),
                ["history_months"] = f.HistoryMonths,
                ["months"] = new JsonArray(f.Months.Select(m => (JsonNode)new JsonObject
                {
                    ["month"] = m.Period,
                    ["forecast"] = OneDecimal(m.Forecast),
                    ["low"] = OneDecimal(m.Low),
                    ["high"] = OneDecimal(m.High),
                }).ToArray()),
            },
            ["plan"] = Plan(plan),
            ["recent_sales"] = new JsonArray(sales.Select(s =>
            {
                var o = new JsonObject { ["month"] = s.Period, ["qty"] = Round(s.Qty) };
                if (monthNotes.TryGetValue(s.Period, out var n))
                {
                    o["note"] = n;
                }

                return (JsonNode)o;
            }).ToArray()),
        };

        var other = monthNotes.Where(kv => !salesPeriods.Contains(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        if (other.Count > 0)
        {
            item["other_month_notes"] = new JsonArray(other.Select(kv => (JsonNode)new JsonObject
            {
                ["month"] = kv.Key,
                ["note"] = kv.Value,
            }).ToArray());
        }

        return item;
    }

    private static JsonObject Plan(SkuPlan p)
    {
        var o = new JsonObject
        {
            ["status"] = p.Status switch
            {
                PlanStatus.OrderNow => "order now",
                PlanStatus.Ok => "no order needed yet",
                PlanStatus.NoStockCount => "no stock count entered",
                PlanStatus.ForecastTooShort => "forecast too short for the lead time",
                _ => "no forecast demand",
            },
        };
        if (p.Result is { } r)
        {
            // Whole units, as the planner reads them (ADR 002).
            var w = r.Readable;
            o["safety_stock"] = w.SafetyStock;
            o["reorder_point"] = w.ReorderPoint;
            o["order_up_to_level"] = w.OrderUpToLevel;
            if (p.Status != PlanStatus.NoStockCount)
            {
                o["inventory_position"] = Round(r.InventoryPosition);
            }
        }

        o["suggested_order_now"] = Round(p.OrderQuantity);
        o["days_of_cover"] = p.CoverDays is double d ? Math.Floor(d) : null;
        return o;
    }

    private static double? Round(double? v) => v is double d ? Math.Round(d, 2) : null;

    /// <summary>Monthly forecasts are averages, so they keep one decimal.</summary>
    private static double OneDecimal(double v) => Math.Round(v, 1, MidpointRounding.AwayFromZero);
}
