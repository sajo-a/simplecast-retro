namespace RetroPlanner.Engine.Forecasting;

public enum ForecastMethod
{
    Naive,
    Ses,
    DampedHolt,
    HoltWinters,
    Croston,
    Sba,
}

/// <summary>
/// The fitted result of one method with fixed parameters: the one-step-ahead forecast
/// for each month (NaN where the method has no forecast yet) and the forecasts beyond
/// the last month.
/// </summary>
internal sealed record ModelFit(double[] OneStep, double[] Ahead);

/// <summary>
/// Textbook smoothing methods, written as plain loops so an independent implementation
/// (fixtures/forecast/generate_forecast_cases.py) can follow them step by step.
/// See docs/methods/forecasting.md.
/// </summary>
internal static class Models
{
    public const int SeasonLength = 12;

    public static ModelFit Fit(ForecastMethod method, double[] y, IReadOnlyList<double> p, int horizon) => method switch
    {
        ForecastMethod.Naive => Naive(y, horizon),
        ForecastMethod.Ses => Ses(y, p[0], horizon),
        ForecastMethod.DampedHolt => DampedHolt(y, p[0], p[1], p[2], horizon),
        ForecastMethod.HoltWinters => HoltWinters(y, p[0], p[1], p[2], horizon),
        ForecastMethod.Croston => Croston(y, p[0], horizon, sba: false),
        ForecastMethod.Sba => Croston(y, p[0], horizon, sba: true),
        _ => throw new ArgumentOutOfRangeException(nameof(method)),
    };

    private static double[] Empty(int n)
    {
        var a = new double[n];
        Array.Fill(a, double.NaN);
        return a;
    }

    private static double[] Repeat(double value, int horizon)
    {
        var a = new double[horizon];
        Array.Fill(a, value);
        return a;
    }

    /// <summary>Next month = this month.</summary>
    public static ModelFit Naive(double[] y, int horizon)
    {
        var f = Empty(y.Length);
        for (int t = 1; t < y.Length; t++)
        {
            f[t] = y[t - 1];
        }

        return new ModelFit(f, Repeat(y[^1], horizon));
    }

    /// <summary>Simple exponential smoothing. Level starts at the first month.</summary>
    public static ModelFit Ses(double[] y, double alpha, int horizon)
    {
        var f = Empty(y.Length);
        double level = y[0];
        for (int t = 1; t < y.Length; t++)
        {
            f[t] = level;
            level = level + (alpha * (y[t] - level));
        }

        return new ModelFit(f, Repeat(level, horizon));
    }

    /// <summary>
    /// Holt's linear trend with a damped trend. The starting level and trend come from a
    /// least-squares line through the first four months (fewer if the series is shorter),
    /// not from the first two points.
    /// </summary>
    public static ModelFit DampedHolt(double[] y, double alpha, double beta, double phi, int horizon)
    {
        int k = Math.Min(4, y.Length);
        (double intercept, double slope) = Line(y, k);
        double level = intercept;
        double trend = slope;

        var f = Empty(y.Length);
        for (int t = 1; t < y.Length; t++)
        {
            f[t] = level + (phi * trend);
            double newLevel = (alpha * y[t]) + ((1 - alpha) * (level + (phi * trend)));
            trend = (beta * (newLevel - level)) + ((1 - beta) * phi * trend);
            level = newLevel;
        }

        var ahead = new double[horizon];
        double damp = 0;
        double power = 1;
        for (int h = 1; h <= horizon; h++)
        {
            power *= phi;
            damp += power;
            ahead[h - 1] = level + (damp * trend);
        }

        return new ModelFit(f, ahead);
    }

    /// <summary>
    /// Additive Holt-Winters with a 12-month season. Needs at least 24 months. The level
    /// starts at the first year's mean moved to its last month, the trend at the change
    /// in yearly means divided by 12, and each month's seasonal at its first-year value
    /// minus the first year's mean.
    /// </summary>
    public static ModelFit HoltWinters(double[] y, double alpha, double beta, double gamma, int horizon)
    {
        const int m = SeasonLength;
        if (y.Length < 2 * m)
        {
            throw new ArgumentException("Holt-Winters needs at least 24 months.", nameof(y));
        }

        double mean1 = 0;
        double mean2 = 0;
        for (int i = 0; i < m; i++)
        {
            mean1 += y[i];
            mean2 += y[m + i];
        }

        mean1 /= m;
        mean2 /= m;
        double trend = (mean2 - mean1) / m;
        double level = mean1 + (5.5 * trend);
        var season = new double[y.Length];
        for (int i = 0; i < m; i++)
        {
            season[i] = y[i] - mean1;
        }

        var f = Empty(y.Length);
        for (int t = m; t < y.Length; t++)
        {
            f[t] = level + trend + season[t - m];
            double newLevel = (alpha * (y[t] - season[t - m])) + ((1 - alpha) * (level + trend));
            trend = (beta * (newLevel - level)) + ((1 - beta) * trend);
            season[t] = (gamma * (y[t] - newLevel)) + ((1 - gamma) * season[t - m]);
            level = newLevel;
        }

        int n = y.Length;
        var ahead = new double[horizon];
        for (int h = 1; h <= horizon; h++)
        {
            ahead[h - 1] = level + (h * trend) + season[n - m + ((h - 1) % m)];
        }

        return new ModelFit(f, ahead);
    }

    /// <summary>
    /// Croston's method for intermittent demand: separate smoothing of the size of
    /// non-zero demands and of the interval between them. SBA multiplies the forecast
    /// by (1 - alpha / 2) to remove Croston's known upward bias.
    /// </summary>
    public static ModelFit Croston(double[] y, double alpha, int horizon, bool sba)
    {
        var f = Empty(y.Length);
        int first = Array.FindIndex(y, v => v > 0);
        if (first < 0)
        {
            for (int t = 1; t < y.Length; t++)
            {
                f[t] = 0;
            }

            return new ModelFit(f, Repeat(0, horizon));
        }

        double factor = sba ? 1 - (alpha / 2) : 1;
        double size = y[first];
        double interval = first + 1;
        int last = first;
        for (int t = first + 1; t < y.Length; t++)
        {
            f[t] = factor * size / interval;
            if (y[t] > 0)
            {
                size = size + (alpha * (y[t] - size));
                interval = interval + (alpha * ((t - last) - interval));
                last = t;
            }
        }

        return new ModelFit(f, Repeat(factor * size / interval, horizon));
    }

    /// <summary>Least-squares line through the first <paramref name="k"/> points, x = 0..k-1.</summary>
    private static (double Intercept, double Slope) Line(double[] y, int k)
    {
        if (k < 2)
        {
            return (y[0], 0);
        }

        double xMean = (k - 1) / 2.0;
        double yMean = 0;
        for (int i = 0; i < k; i++)
        {
            yMean += y[i];
        }

        yMean /= k;
        double sxy = 0;
        double sxx = 0;
        for (int i = 0; i < k; i++)
        {
            sxy += (i - xMean) * (y[i] - yMean);
            sxx += (i - xMean) * (i - xMean);
        }

        double slope = sxy / sxx;
        return (yMean - (slope * xMean), slope);
    }
}
