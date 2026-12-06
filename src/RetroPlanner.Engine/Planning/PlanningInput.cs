namespace RetroPlanner.Engine.Planning;

/// <summary>Everything the planner needs for one SKU.</summary>
/// <param name="MonthlyForecast">
/// Forecast demand per future month, starting with the first month after the last closed
/// month. Must cover at least lead time + review period.
/// </param>
/// <param name="Sigma">Monthly forecast error σ (one-step-ahead RMSE), in units.</param>
/// <param name="LeadTimeDays">Supplier lead time in days (0 or more).</param>
/// <param name="ServiceLevel">Target cycle service level, 0.50 to 0.9999 (e.g. 0.95).</param>
/// <param name="ReviewPeriodMonths">How often orders are placed, in months (default 1).</param>
/// <param name="OnHand">Stock on hand, in units.</param>
/// <param name="OnOrder">Stock already ordered and not yet received, in units.</param>
/// <param name="Moq">Minimum order quantity; null or 0 means none.</param>
/// <param name="PackSize">Order in multiples of this; null or 0 means whole units.</param>
public sealed record PlanningInput(
    IReadOnlyList<double> MonthlyForecast,
    double Sigma,
    double LeadTimeDays,
    double ServiceLevel,
    double ReviewPeriodMonths = 1,
    double OnHand = 0,
    double OnOrder = 0,
    double? Moq = null,
    double? PackSize = null);
