using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Tests.Planning;

/// <summary>
/// The plan is shown in whole units (ADR 002). The shown figures must never change a decision:
/// for whole-unit stock they give the same trigger and the same order as the exact maths.
/// </summary>
public class ReadableFiguresTests
{
    [Fact]
    public void Safety_and_order_up_to_round_up_lead_time_demand_rounds_and_the_reorder_point_is_the_trigger()
    {
        var r = new PlanningResult(1.645, 44, 17.2, 13.5, 31.35, 134.19, 268, false, 0, 0);
        var w = r.Readable;

        Assert.Equal(18, w.SafetyStock);
        Assert.Equal(14, w.LeadTimeDemand);
        Assert.Equal(31, w.ReorderPoint);
        Assert.Equal(135, w.OrderUpToLevel);
    }

    [Theory]
    [InlineData(12.000000000001, 12)]
    [InlineData(11.999999999999, 12)]
    [InlineData(12.0001, 13)]
    [InlineData(0, 0)]
    public void Rounding_up_ignores_floating_point_noise(double value, double expected) =>
        Assert.Equal(expected, ReadableFigures.Up(value));

    [Theory]
    [InlineData(31.0, 31)]
    [InlineData(30.999999999999, 31)]
    [InlineData(31.99, 31)]
    [InlineData(0.4, 0)]
    public void The_shown_reorder_point_is_the_highest_whole_position_that_orders(double reorderPoint, double expected) =>
        Assert.Equal(expected, ReadableFigures.Trigger(reorderPoint));

    [Fact]
    public void For_whole_unit_stock_the_shown_figures_give_the_same_trigger_and_order_as_the_exact_maths()
    {
        double[] reorderPoints = [0, 0.4, 7.5, 31.35, 31.999, 99.01, 120];
        double[] orderUpTo = [10.2, 50, 134.19, 200.5];
        for (int position = 0; position <= 250; position++)
        {
            foreach (double rop in reorderPoints)
            {
                Assert.Equal(position <= rop, position <= ReadableFigures.Trigger(rop));
            }

            foreach (double s in orderUpTo.Where(s => s >= position))
            {
                double exact = InventoryPlanner.RoundOrder(s - position, null, null);
                Assert.Equal(exact, ReadableFigures.Up(s) - position);
            }
        }
    }
}
