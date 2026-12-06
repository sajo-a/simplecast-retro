namespace RetroPlanner.Engine.Planning;

/// <summary>Standard normal distribution helpers.</summary>
public static class NormalDistribution
{
    // Peter J. Acklam's rational approximation of the inverse normal CDF.
    // Relative error below 1.15e-9 across (0, 1). Coefficients are from the
    // published algorithm (also used by the SimpleCast web tool).
    private static readonly double[] A =
        [-39.69683028665376, 220.9460984245205, -275.9285104469687, 138.357751867269, -30.66479806614716, 2.506628277459239];
    private static readonly double[] B =
        [-54.47609879822406, 161.5858368580409, -155.6989798598866, 66.80131188771972, -13.28068155288572];
    private static readonly double[] C =
        [-0.007784894002430293, -0.3223964580411365, -2.400758277161838, -2.549732539343734, 4.374664141464968, 2.938163982698783];
    private static readonly double[] D =
        [0.007784695709041462, 0.3224671290700398, 2.445134137142996, 3.754408661907416];

    private const double PLow = 0.02425;
    private const double PHigh = 1 - PLow;

    /// <summary>
    /// Returns z such that P(Z ≤ z) = <paramref name="p"/> for a standard normal Z.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">p is not strictly between 0 and 1.</exception>
    public static double InverseCdf(double p)
    {
        // The web tool returned 0 here, which silently turned a 100% service level
        // into zero safety stock. Fail loudly instead.
        if (!(p > 0 && p < 1))
        {
            throw new ArgumentOutOfRangeException(nameof(p), p, "Probability must be strictly between 0 and 1.");
        }

        if (p < PLow)
        {
            double q = Math.Sqrt(-2 * Math.Log(p));
            return (((((C[0] * q + C[1]) * q + C[2]) * q + C[3]) * q + C[4]) * q + C[5]) /
                   ((((D[0] * q + D[1]) * q + D[2]) * q + D[3]) * q + 1);
        }

        if (p > PHigh)
        {
            double q = Math.Sqrt(-2 * Math.Log(1 - p));
            return -(((((C[0] * q + C[1]) * q + C[2]) * q + C[3]) * q + C[4]) * q + C[5]) /
                   ((((D[0] * q + D[1]) * q + D[2]) * q + D[3]) * q + 1);
        }

        double r0 = p - 0.5;
        double r = r0 * r0;
        return (((((A[0] * r + A[1]) * r + A[2]) * r + A[3]) * r + A[4]) * r + A[5]) * r0 /
               (((((B[0] * r + B[1]) * r + B[2]) * r + B[3]) * r + B[4]) * r + 1);
    }
}
