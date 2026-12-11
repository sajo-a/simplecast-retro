namespace RetroPlanner.Engine.Planning;

/// <summary>Planning outputs for one SKU. Every value can be traced to a formula in docs/methods/planning.md.</summary>
/// <param name="Z">z for the service level.</param>
/// <param name="ProtectionDays">Lead time + review period, in days.</param>
/// <param name="SafetyStock">z × σ × √(protection days / 30).</param>
/// <param name="LeadTimeDemand">Forecast demand over the lead time.</param>
/// <param name="ReorderPoint">Lead-time demand + safety stock.</param>
/// <param name="OrderUpToLevel">Forecast demand over the protection period + safety stock.</param>
/// <param name="InventoryPosition">On hand + on order.</param>
/// <param name="AtOrBelowReorderPoint">True when inventory position ≤ reorder point, so an order is due.</param>
/// <param name="RawOrderQuantity">Order-up-to level − inventory position when an order is due, else 0; before rounding.</param>
/// <param name="SuggestedOrder">Raw quantity raised to the MOQ and rounded up to the pack size (or whole units).</param>
public sealed record PlanningResult(
    double Z,
    double ProtectionDays,
    double SafetyStock,
    double LeadTimeDemand,
    double ReorderPoint,
    double OrderUpToLevel,
    double InventoryPosition,
    bool AtOrBelowReorderPoint,
    double RawOrderQuantity,
    double SuggestedOrder)
{
    /// <summary>The same plan in whole units, for screens, the export and the AI request.</summary>
    public ReadableFigures Readable => ReadableFigures.From(this);
}

/// <summary>Planning range for one future month.</summary>
public readonly record struct PlanningRangePoint(int Month, double Forecast, double Low, double High);
