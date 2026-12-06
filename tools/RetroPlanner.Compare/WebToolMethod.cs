namespace RetroPlanner.Compare;

/// <summary>The models the web tool can pick.</summary>
public enum WebModel
{
    Ses,
    Holt,
    MovingAverage,
}

/// <summary>
/// A line-for-line port of the forecasting in the earlier browser tool
/// (simplecast/forecast_tool.js: getStats, detectTrend, recalculateAll and runModel), so
/// RetroPlanner can be compared with it on the same data. JavaScript quirks are kept on
/// purpose, for example a moving average of exactly 0 falling back to the last month.
/// </summary>
public static class WebToolMethod
{
    /// <summary>The web tool's alpha slider starts at 0.5 (range 0.1 to 0.9).</summary>
    public const double DefaultAlpha = 0.5;

    /// <summary>The fixed trend smoothing in the web tool's Holt model.</summary>
    public const double HoltBeta = 0.1;

    /// <summary>The web tool's model choice: limited history and anything not trending → SES,
    /// coefficient of variation above 1 → 3-month moving average, stable and trending → Holt.</summary>
    public static WebModel Choose(IReadOnlyList<double> y)
    {
        int n = y.Count;
        double mean = n == 0 ? 0 : y.Average();
        double cv = 0;
        if (mean != 0)
        {
            double variance = y.Sum(v => (v - mean) * (v - mean)) / n;
            cv = Math.Sqrt(variance) / mean;
        }

        bool trending = n >= 6 && Trending(y);
        if (n < 6 || mean == 0)
        {
            return WebModel.Ses;
        }

        if (cv > 1.0)
        {
            return WebModel.MovingAverage;
        }

        return cv < 0.5 && trending ? WebModel.Holt : WebModel.Ses;
    }

    /// <summary>Least-squares slope above 5% of the mean per month counts as a trend.</summary>
    public static bool Trending(IReadOnlyList<double> y)
    {
        int n = y.Count;
        double sumX = 0, sumY = 0, sumXy = 0, sumXx = 0;
        for (int i = 0; i < n; i++)
        {
            sumX += i;
            sumY += y[i];
            sumXy += i * y[i];
            sumXx += (double)i * i;
        }

        double slope = ((n * sumXy) - (sumX * sumY)) / ((n * sumXx) - (sumX * sumX));
        return Math.Abs(slope) > 0.05 * (sumY / n);
    }

    /// <summary>The web tool's forecast for the next <paramref name="horizon"/> values of <paramref name="y"/>.</summary>
    public static double[] Forecast(IReadOnlyList<double> y, int horizon, double alpha = DefaultAlpha) =>
        Run(Choose(y), y, alpha, horizon);

    /// <summary>runModel from the web tool, future values only.</summary>
    public static double[] Run(WebModel model, IReadOnlyList<double> y, double alpha, int horizon)
    {
        int n = y.Count;
        var future = new double[horizon];
        if (n == 0)
        {
            return future;
        }

        switch (model)
        {
            case WebModel.MovingAverage:
            {
                const int window = 3;
                double? lastFitted = null;
                if (n - 1 >= window)
                {
                    lastFitted = (y[n - 2] + y[n - 3] + y[n - 4]) / window;
                }

                // JavaScript: fittedValues[n-1] || data[n-1], so null or 0 falls back to the last month.
                double last = lastFitted is double f && f != 0 ? f : y[n - 1];
                Array.Fill(future, last);
                break;
            }

            case WebModel.Holt:
            {
                double level = y[0];
                double trend = n > 1 ? y[1] - y[0] : 0;
                for (int i = 1; i < n; i++)
                {
                    double previous = level;
                    level = (alpha * y[i]) + ((1 - alpha) * (previous + trend));
                    trend = (HoltBeta * (level - previous)) + ((1 - HoltBeta) * trend);
                }

                for (int k = 1; k <= horizon; k++)
                {
                    future[k - 1] = level + (k * trend);
                }

                break;
            }

            default:
            {
                double level = y[0];
                for (int i = 1; i < n; i++)
                {
                    level = (alpha * y[i]) + ((1 - alpha) * level);
                }

                Array.Fill(future, level);
                break;
            }
        }

        return future;
    }
}
