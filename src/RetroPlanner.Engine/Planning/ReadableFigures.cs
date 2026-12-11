namespace RetroPlanner.Engine.Planning;

/// <summary>
/// The plan in whole units, as people read it on screen, in the export and in the AI request.
/// The calculation keeps full precision (see <see cref="InventoryPlanner"/>); only these shown
/// figures are rounded, so no order or status ever changes because of them. See ADR 002.
/// </summary>
/// <param name="SafetyStock">Safety stock rounded up: never show less protection than the maths asks for.</param>
/// <param name="LeadTimeDemand">Average demand over the lead time, rounded to the nearest unit.</param>
/// <param name="ReorderPoint">
/// The highest whole stock position that still triggers an order. The rule is "order when
/// position ≤ reorder point", so for whole-unit stock a point of 31.35 means "order at 31 or below".
/// </param>
/// <param name="OrderUpToLevel">Order-up-to level rounded up, so an order to it never falls short.</param>
public sealed record ReadableFigures(double SafetyStock, double LeadTimeDemand, double ReorderPoint, double OrderUpToLevel)
{
    public static ReadableFigures From(PlanningResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new ReadableFigures(
            Up(result.SafetyStock),
            Nearest(result.LeadTimeDemand),
            Trigger(result.ReorderPoint),
            Up(result.OrderUpToLevel));
    }

    /// <summary>Rounds up to a whole unit, ignoring floating-point noise such as 12.000000001.</summary>
    public static double Up(double value) => Math.Ceiling(Math.Round(value, 9));

    /// <summary>Rounds to the nearest whole unit, halves away from zero.</summary>
    public static double Nearest(double value) => Math.Round(value, MidpointRounding.AwayFromZero);

    /// <summary>The highest whole stock position at or below <paramref name="reorderPoint"/>.</summary>
    public static double Trigger(double reorderPoint) => Math.Floor(Math.Round(reorderPoint, 9));
}
