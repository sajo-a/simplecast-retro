namespace RetroPlanner.Engine.Planning;

/// <summary>
/// Turns a forecast into safety stock, reorder point and a suggested order, using a
/// periodic-review policy: stock is reviewed every review period, and an order is
/// placed when the inventory position is at or below the reorder point.
/// See docs/methods/planning.md for the formulas and a worked example.
/// </summary>
public static class InventoryPlanner
{
    /// <summary>Days per month used to convert lead times. Matches the PRD.</summary>
    public const double DaysPerMonth = 30;

    public const double MinServiceLevel = 0.5;
    public const double MaxServiceLevel = 0.9999;

    public static PlanningResult Plan(PlanningInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);

        double z = NormalDistribution.InverseCdf(input.ServiceLevel);
        double reviewDays = input.ReviewPeriodMonths * DaysPerMonth;
        double protectionDays = input.LeadTimeDays + reviewDays;

        double safetyStock = z * input.Sigma * Math.Sqrt(protectionDays / DaysPerMonth);
        double leadTimeDemand = DemandOverDays(input.MonthlyForecast, input.LeadTimeDays);
        double protectionDemand = DemandOverDays(input.MonthlyForecast, protectionDays);

        double reorderPoint = leadTimeDemand + safetyStock;
        double orderUpTo = protectionDemand + safetyStock;
        double position = input.OnHand + input.OnOrder;
        bool due = position <= reorderPoint;

        double raw = due ? Math.Max(0, orderUpTo - position) : 0;
        double suggested = RoundOrder(raw, input.Moq, input.PackSize);

        return new PlanningResult(
            z, protectionDays, safetyStock, leadTimeDemand, reorderPoint, orderUpTo,
            position, due, raw, suggested);
    }

    /// <summary>
    /// Forecast demand over the next <paramref name="days"/> days: whole months are summed,
    /// and the last part-month is pro-rated (45 days = month 1 + half of month 2).
    /// </summary>
    public static double DemandOverDays(IReadOnlyList<double> monthlyForecast, double days)
    {
        ArgumentNullException.ThrowIfNull(monthlyForecast);
        ArgumentOutOfRangeException.ThrowIfNegative(days);

        double months = days / DaysPerMonth;
        int whole = (int)Math.Floor(months);
        double part = months - whole;
        int needed = part > 0 ? whole + 1 : whole;

        if (needed > monthlyForecast.Count)
        {
            throw new ArgumentException(
                $"Forecast covers {monthlyForecast.Count} months but {days:0.##} days needs {needed}.",
                nameof(monthlyForecast));
        }

        double total = 0;
        for (int i = 0; i < whole; i++)
        {
            total += monthlyForecast[i];
        }

        if (part > 0)
        {
            total += part * monthlyForecast[whole];
        }

        return total;
    }

    /// <summary>
    /// Raises a positive quantity to the MOQ, then rounds it up to a multiple of the pack size
    /// (or to whole units when there is no pack size). Zero stays zero: no order means no MOQ.
    /// </summary>
    public static double RoundOrder(double quantity, double? moq, double? packSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        if (quantity == 0)
        {
            return 0;
        }

        double q = Math.Max(quantity, moq ?? 0);
        double pack = packSize is > 0 ? packSize.Value : 1;

        // Guard against floating-point noise such as 120.00000000001 / 24 rounding up a whole pack.
        double packs = Math.Ceiling(Math.Round(q / pack, 9));
        return packs * pack;
    }

    /// <summary>
    /// Planning range for each forecast month h: forecast ± z × σ × √h, with the low end
    /// floored at 0. The range widens the further out the month is.
    /// </summary>
    public static IReadOnlyList<PlanningRangePoint> PlanningRange(
        IReadOnlyList<double> monthlyForecast, double sigma, double serviceLevel)
    {
        ArgumentNullException.ThrowIfNull(monthlyForecast);
        ArgumentOutOfRangeException.ThrowIfNegative(sigma);
        ValidateServiceLevel(serviceLevel);

        double z = NormalDistribution.InverseCdf(serviceLevel);
        var points = new PlanningRangePoint[monthlyForecast.Count];
        for (int i = 0; i < monthlyForecast.Count; i++)
        {
            int h = i + 1;
            double width = z * sigma * Math.Sqrt(h);
            double f = monthlyForecast[i];
            points[i] = new PlanningRangePoint(h, f, Math.Max(0, f - width), f + width);
        }

        return points;
    }

    private static void Validate(PlanningInput input)
    {
        ArgumentNullException.ThrowIfNull(input.MonthlyForecast);
        if (input.MonthlyForecast.Any(f => !double.IsFinite(f) || f < 0))
        {
            throw new ArgumentException("Forecast values must be finite and 0 or more.", nameof(input));
        }

        RequireNonNegative(input.Sigma, nameof(input.Sigma));
        RequireNonNegative(input.LeadTimeDays, nameof(input.LeadTimeDays));
        RequireNonNegative(input.OnHand, nameof(input.OnHand));
        RequireNonNegative(input.OnOrder, nameof(input.OnOrder));
        RequireNonNegative(input.Moq ?? 0, nameof(input.Moq));
        RequireNonNegative(input.PackSize ?? 0, nameof(input.PackSize));

        if (!(input.ReviewPeriodMonths > 0) || !double.IsFinite(input.ReviewPeriodMonths))
        {
            throw new ArgumentOutOfRangeException(nameof(input), input.ReviewPeriodMonths, "Review period must be more than 0 months.");
        }

        ValidateServiceLevel(input.ServiceLevel);
    }

    private static void ValidateServiceLevel(double serviceLevel)
    {
        if (!(serviceLevel >= MinServiceLevel && serviceLevel <= MaxServiceLevel))
        {
            throw new ArgumentOutOfRangeException(
                nameof(serviceLevel), serviceLevel,
                $"Service level must be between {MinServiceLevel:P0} and {MaxServiceLevel:P2}.");
        }
    }

    private static void RequireNonNegative(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be a finite number, 0 or more.");
        }
    }
}
