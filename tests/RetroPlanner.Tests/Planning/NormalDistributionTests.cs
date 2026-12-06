using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Tests.Planning;

public class NormalDistributionTests
{
    // Reference values from the exact inverse normal (Python statistics.NormalDist).
    [Theory]
    [InlineData(0.001, -3.0902323062)] // lower-tail branch
    [InlineData(0.01, -2.3263478740)]  // lower-tail branch
    [InlineData(0.5, 0.0)]
    [InlineData(0.9, 1.2815515655)]
    [InlineData(0.95, 1.6448536270)]
    [InlineData(0.975, 1.9599639845)]
    [InlineData(0.99, 2.3263478740)]   // upper-tail branch
    [InlineData(0.995, 2.5758293035)]  // upper-tail branch
    [InlineData(0.9999, 3.7190164855)] // upper-tail branch
    public void Inverse_cdf_matches_exact_values(double p, double expected)
    {
        Assert.Equal(expected, NormalDistribution.InverseCdf(p), 1e-6);
    }

    [Theory]
    [InlineData(0.02)]
    [InlineData(0.1)]
    [InlineData(0.3)]
    public void Inverse_cdf_is_symmetric(double p)
    {
        Assert.Equal(-NormalDistribution.InverseCdf(p), NormalDistribution.InverseCdf(1 - p), 1e-9);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    public void Inverse_cdf_rejects_values_outside_zero_to_one(double p)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NormalDistribution.InverseCdf(p));
    }
}
