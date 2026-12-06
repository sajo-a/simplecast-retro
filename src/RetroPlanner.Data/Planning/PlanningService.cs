using RetroPlanner.Data.Forecasts;
using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Data.Planning;

/// <summary>Where a SKU stands against its reorder point.</summary>
public enum PlanStatus
{
    /// <summary>Inventory position is at or below the reorder point: order now.</summary>
    OrderNow,

    /// <summary>Inventory position is above the reorder point.</summary>
    Ok,

    /// <summary>No on-hand figure has been entered, so no order can be suggested.</summary>
    NoStockCount,

    /// <summary>The forecast does not reach the end of the lead time plus review period.</summary>
    ForecastTooShort,

    /// <summary>
    /// The forecast is 0 over the whole lead time plus review period, for example a discontinued
    /// SKU, so nothing is ordered: safety stock alone is no reason to buy.
    /// </summary>
    NoDemand,
}

/// <summary>
/// One SKU's plan: its latest forecast, the planning result from the current SKU master
/// values, and the days of demand its stock covers.
/// </summary>
/// <param name="Result">Safety stock, reorder point and order. Null when the forecast is too short.
/// For a SKU with no stock count it is worked out with on hand 0, so safety stock and reorder
/// point can still be shown; its order is not used.</param>
/// <param name="CoverDays">Days of forecast demand the inventory position covers; null when it
/// lasts past the end of the forecast, or there is no stock count.</param>
/// <param name="MonthsNeeded">Forecast months the lead time plus review period needs.</param>
public sealed record SkuPlan(
    Sku Sku,
    SkuForecast Forecast,
    PlanStatus Status,
    PlanningResult? Result,
    double? CoverDays,
    int MonthsNeeded,
    double LeadTimeDays,
    double ServiceLevel,
    bool LeadTimeIsDefault,
    bool ServiceLevelIsDefault)
{
    /// <summary>The order to place now: the suggested quantity when an order is due, otherwise 0.</summary>
    public double OrderQuantity => Status == PlanStatus.OrderNow ? Result!.SuggestedOrder : 0;
}

/// <summary>Plans for every forecast SKU of an organisation, from its latest forecast run.</summary>
/// <param name="Run">The latest forecast run, or null if the organisation has none.</param>
/// <param name="NotForecast">SKUs that are not in the run, for example because they have no sales.</param>
/// <param name="DataChanged">True when an import was committed or undone after the run.</param>
public sealed record PlanningSnapshot(
    ForecastRun? Run,
    IReadOnlyList<SkuPlan> Plans,
    IReadOnlyList<Sku> NotForecast,
    bool DataChanged)
{
    /// <summary>SKUs to order now, most urgent (fewest days of cover) first.</summary>
    public IReadOnlyList<SkuPlan> ReorderList => Plans
        .Where(p => p.Status == PlanStatus.OrderNow)
        .OrderBy(p => p.CoverDays ?? double.MaxValue)
        .ThenBy(p => p.Sku.Code, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public int Count(PlanStatus status) => Plans.Count(p => p.Status == status);
}

/// <summary>
/// Works out safety stock, reorder point and suggested order for each SKU. Plans are worked
/// out when asked, from the stored forecast and the SKU master as it is now, so an edit to on
/// hand, lead time or service level shows at once without forecasting again.
/// </summary>
public sealed class PlanningService(Database db)
{
    public PlanningSnapshot Build(Org org)
    {
        var forecasts = new ForecastRepository(db);
        var skus = new SkuRepository(db).List(org.Id);
        var run = forecasts.LatestRun(org.Id);
        if (run is null)
        {
            return new PlanningSnapshot(null, [], skus, false);
        }

        var results = forecasts.Results(run.Id).ToDictionary(f => f.SkuId);
        var plans = new List<SkuPlan>();
        var notForecast = new List<Sku>();
        foreach (var sku in skus)
        {
            if (results.TryGetValue(sku.Id, out var forecast))
            {
                plans.Add(Plan(org, sku, forecast));
            }
            else
            {
                notForecast.Add(sku);
            }
        }

        return new PlanningSnapshot(run, plans, notForecast, forecasts.DataChangedSince(run));
    }

    /// <summary>Plans one SKU from its forecast and its current master values.</summary>
    public static SkuPlan Plan(Org org, Sku sku, SkuForecast forecast)
    {
        double lead = sku.EffectiveLeadTimeDays(org);
        double level = sku.EffectiveServiceLevel(org);
        double protectionDays = lead + org.ReviewPeriodMonths * InventoryPlanner.DaysPerMonth;
        int needed = (int)Math.Ceiling(Math.Round(protectionDays / InventoryPlanner.DaysPerMonth, 9));
        var monthly = forecast.Months.Select(m => m.Forecast).ToArray();

        PlanStatus status;
        PlanningResult? result = null;
        double? cover = null;
        if (needed > monthly.Length)
        {
            status = PlanStatus.ForecastTooShort;
        }
        else
        {
            result = InventoryPlanner.Plan(new PlanningInput(
                monthly,
                forecast.Sigma,
                lead,
                level,
                org.ReviewPeriodMonths,
                sku.OnHand ?? 0,
                sku.OnOrder ?? 0,
                sku.Moq,
                sku.PackSize));
            if (result.OrderUpToLevel - result.SafetyStock <= 0)
            {
                status = PlanStatus.NoDemand;
            }
            else if (sku.OnHand is null)
            {
                status = PlanStatus.NoStockCount;
            }
            else
            {
                status = result.AtOrBelowReorderPoint ? PlanStatus.OrderNow : PlanStatus.Ok;
                cover = CoverDays(monthly, result.InventoryPosition);
            }
        }

        return new SkuPlan(sku, forecast, status, result, cover, needed, lead, level,
            sku.LeadTimeDays is null, sku.ServiceLevel is null);
    }

    /// <summary>
    /// Days until forecast demand uses up <paramref name="stock"/>, a month being 30 days and
    /// demand spread evenly through it. Null when the stock lasts past the last forecast month.
    /// </summary>
    public static double? CoverDays(IReadOnlyList<double> monthlyForecast, double stock)
    {
        double left = Math.Max(0, stock);
        double days = 0;
        foreach (double f in monthlyForecast)
        {
            if (f > 0 && left < f)
            {
                return days + InventoryPlanner.DaysPerMonth * left / f;
            }

            left -= f;
            days += InventoryPlanner.DaysPerMonth;
        }

        return null;
    }
}
