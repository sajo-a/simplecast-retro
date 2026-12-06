using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Tests.Planning;

/// <summary>Rules the planner must follow for any input, checked on synthetic data.</summary>
public class PlanningBehaviourTests
{
    private static readonly double[] Flat = Enumerable.Repeat(100.0, 12).ToArray();

    private static PlanningInput Basic(
        double serviceLevel = 0.95, double leadTimeDays = 30, double sigma = 20,
        double onHand = 0, double? moq = null, double? pack = null) =>
        new(Flat, sigma, leadTimeDays, serviceLevel, OnHand: onHand, Moq: moq, PackSize: pack);

    [Fact]
    public void Safety_stock_rises_with_service_level()
    {
        double[] levels = [0.5, 0.8, 0.9, 0.95, 0.98, 0.99, 0.995, 0.9999];
        var stocks = levels.Select(sl => InventoryPlanner.Plan(Basic(serviceLevel: sl)).SafetyStock).ToList();

        Assert.Equal(0, stocks[0], 1e-9); // 50% service needs no safety stock
        for (int k = 1; k < stocks.Count; k++)
        {
            Assert.True(stocks[k] > stocks[k - 1], $"SS at {levels[k]:P2} should exceed SS at {levels[k - 1]:P2}");
        }
    }

    [Fact]
    public void Safety_stock_grows_with_the_square_root_of_protection_time()
    {
        // Protection = lead time + 30-day review. 30 days lead -> 60 days; 90 days lead -> 120 days.
        double ss60 = InventoryPlanner.Plan(Basic(leadTimeDays: 30)).SafetyStock;
        double ss120 = InventoryPlanner.Plan(Basic(leadTimeDays: 90)).SafetyStock;

        Assert.Equal(Math.Sqrt(2), ss120 / ss60, 1e-9);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(15, 50)]   // half a month
    [InlineData(30, 100)]
    [InlineData(45, 150)]  // month 1 + half of month 2
    [InlineData(330, 1100)] // 11 months; 365 days would need a 13th month of forecast
    [InlineData(359.4, 1198)] // 11 months + 98% of month 12
    public void Demand_over_days_pro_rates_part_months(double days, double expected)
    {
        Assert.Equal(expected, InventoryPlanner.DemandOverDays(Flat, days), 3);
    }

    [Fact]
    public void Demand_over_days_uses_each_months_own_forecast()
    {
        double[] rising = [10, 20, 30];
        Assert.Equal(10 + 20 + 0.5 * 30, InventoryPlanner.DemandOverDays(rising, 75), 9);
    }

    [Fact]
    public void No_order_when_stock_is_above_the_reorder_point()
    {
        var result = InventoryPlanner.Plan(Basic(onHand: 1000, moq: 50));

        Assert.False(result.AtOrBelowReorderPoint);
        Assert.Equal(0, result.SuggestedOrder);
    }

    [Theory]
    [InlineData(0.0, null, null, 0)]      // nothing needed: no MOQ applied
    [InlineData(0.2, null, null, 1)]      // whole units
    [InlineData(37.0, 100.0, null, 100)]  // MOQ
    [InlineData(37.0, null, 12.0, 48)]    // pack
    [InlineData(110.0, 100.0, 24.0, 120)] // MOQ then pack
    [InlineData(76.5, 100.0, 24.0, 120)]  // MOQ 100 rounds up to 5 packs
    [InlineData(120.0, null, 24.0, 120)]  // exact multiple stays put
    [InlineData(120.0000000001, null, 24.0, 120)] // floating-point noise does not add a pack
    public void Orders_round_to_moq_and_pack(double raw, double? moq, double? pack, double expected)
    {
        Assert.Equal(expected, InventoryPlanner.RoundOrder(raw, moq, pack));
    }

    [Fact]
    public void Planning_range_widens_with_horizon_and_never_goes_below_zero()
    {
        var points = InventoryPlanner.PlanningRange(Enumerable.Repeat(5.0, 12).ToArray(), 4, 0.95);

        for (int k = 1; k < points.Count; k++)
        {
            Assert.True(points[k].High - points[k].Forecast > points[k - 1].High - points[k - 1].Forecast);
        }

        Assert.All(points, p => Assert.True(p.Low >= 0));
        Assert.Equal(0, points[^1].Low); // 5 − 1.645·4·√12 is negative, so floored
    }

    [Fact]
    public void Rejects_forecast_shorter_than_the_protection_period()
    {
        // 45-day lead time + 30-day review = 75 days = 3 months of forecast needed.
        var input = new PlanningInput([100, 100], 10, 45, 0.95);
        var ex = Assert.Throws<ArgumentException>(() => InventoryPlanner.Plan(input));
        Assert.Contains("needs 3", ex.Message);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.49)]
    [InlineData(95)] // a percentage typed where a fraction was expected
    public void Rejects_service_levels_outside_50_to_99_99_percent(double serviceLevel)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryPlanner.Plan(Basic(serviceLevel: serviceLevel)));
    }

    [Fact]
    public void Rejects_negative_or_invalid_inputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryPlanner.Plan(Basic(sigma: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryPlanner.Plan(Basic(leadTimeDays: -5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryPlanner.Plan(Basic(onHand: double.NaN)));
        Assert.Throws<ArgumentOutOfRangeException>(() => InventoryPlanner.Plan(Basic() with { ReviewPeriodMonths = 0 }));
        Assert.Throws<ArgumentException>(() => InventoryPlanner.Plan(Basic() with { MonthlyForecast = [100, -1, 100] }));
    }

    /// <summary>
    /// 500 synthetic SKUs with random but plausible inputs (fixed seed, so the run is
    /// repeatable). Checks the invariants every plan must satisfy.
    /// </summary>
    [Fact]
    public void Synthetic_portfolio_satisfies_planning_invariants()
    {
        var rng = new Random(20261206);
        double[] serviceLevels = [0.8, 0.9, 0.95, 0.975, 0.99, 0.995];
        double[] packs = [0, 1, 6, 12, 24, 50];
        int orders = 0;

        for (int n = 0; n < 500; n++)
        {
            double baseDemand = Math.Round(rng.NextDouble() * 500, 1);
            double trend = (rng.NextDouble() - 0.5) * 0.1;
            var forecast = Enumerable.Range(0, 12)
                .Select(m => Math.Max(0, baseDemand * (1 + trend * m) * (1 + 0.3 * Math.Sin(m * Math.PI / 6))))
                .ToArray();

            var input = new PlanningInput(
                MonthlyForecast: forecast,
                Sigma: baseDemand * rng.NextDouble() * 0.6,
                LeadTimeDays: rng.Next(0, 181),
                ServiceLevel: serviceLevels[rng.Next(serviceLevels.Length)],
                ReviewPeriodMonths: rng.Next(1, 4),
                OnHand: Math.Round(rng.NextDouble() * baseDemand * 4),
                OnOrder: rng.NextDouble() < 0.3 ? Math.Round(rng.NextDouble() * baseDemand) : 0,
                Moq: rng.NextDouble() < 0.4 ? rng.Next(1, 20) * 25 : null,
                PackSize: packs[rng.Next(packs.Length)]);

            var r = InventoryPlanner.Plan(input);
            string sku = $"SYN-{n:000}";

            Assert.True(r.SafetyStock >= 0, sku);
            Assert.True(r.ReorderPoint >= r.LeadTimeDemand - 1e-9, $"{sku}: ROP below lead-time demand");
            Assert.True(r.OrderUpToLevel >= r.ReorderPoint - 1e-9, $"{sku}: order-up-to below ROP");
            Assert.Equal(r.InventoryPosition <= r.ReorderPoint, r.AtOrBelowReorderPoint);

            if (!r.AtOrBelowReorderPoint)
            {
                Assert.Equal(0, r.SuggestedOrder);
                continue;
            }

            if (r.SuggestedOrder == 0)
            {
                Assert.Equal(0, r.RawOrderQuantity, 1e-9);
                continue;
            }

            orders++;
            double pack = input.PackSize is > 0 ? input.PackSize.Value : 1;
            Assert.True(r.SuggestedOrder >= r.RawOrderQuantity - 1e-9, $"{sku}: rounded below need");
            Assert.True(r.SuggestedOrder >= (input.Moq ?? 0), $"{sku}: below MOQ");
            Assert.Equal(0, r.SuggestedOrder % pack, 1e-6);
            Assert.True(r.SuggestedOrder - Math.Max(r.RawOrderQuantity, input.Moq ?? 0) < pack, $"{sku}: rounded up by a whole extra pack");
            Assert.True(r.InventoryPosition + r.SuggestedOrder >= r.OrderUpToLevel - 1e-9, $"{sku}: order does not reach the order-up-to level");
        }

        Assert.True(orders > 50, $"synthetic data should trigger plenty of orders; got {orders}");
    }
}
