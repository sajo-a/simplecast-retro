using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Compare;

/// <summary>One SKU's true monthly demand, every calendar month from the first month of data.</summary>
/// <param name="Group">How the SKU is grouped in the report, for example its demand pattern.</param>
public sealed record SkuSeries(string Name, string Group, double[] Demand);

/// <summary>Absolute error, signed error and actual demand added up over forecast points.</summary>
public sealed class ErrorTotals
{
    public double AbsoluteError { get; private set; }

    public double SignedError { get; private set; }

    public double Actual { get; private set; }

    public int Points { get; private set; }

    /// <summary>Weighted absolute percentage error: total absolute error over total demand.</summary>
    public double Wape => Actual > 0 ? AbsoluteError / Actual : double.NaN;

    /// <summary>Total forecast minus total demand, as a share of total demand.</summary>
    public double Bias => Actual > 0 ? SignedError / Actual : double.NaN;

    public void Add(double forecast, double actual)
    {
        AbsoluteError += Math.Abs(forecast - actual);
        SignedError += forecast - actual;
        Actual += actual;
        Points++;
    }

    public void Add(ErrorTotals other)
    {
        AbsoluteError += other.AbsoluteError;
        SignedError += other.SignedError;
        Actual += other.Actual;
        Points += other.Points;
    }
}

/// <summary>Both methods' errors for one SKU.</summary>
public sealed record SkuResult(SkuSeries Sku, ErrorTotals RetroPlanner, ErrorTotals WebTool);

/// <summary>
/// Rolling-origin backtest. At each of the last <see cref="Origins"/> cut-off months, both
/// methods see only the months up to the cut-off and forecast the next <see cref="Horizon"/>
/// months, which are then compared with what happened.
/// <para>RetroPlanner sees the history as its own import does: months without sales between
/// the first sale and the cut-off are 0. The web tool sees it as its own import did: one value
/// per month that has a sales record, so months without sales are left out, and its forecasts
/// are dated from the last month with a record.</para>
/// </summary>
public static class Backtest
{
    /// <summary>Months ahead scored at each cut-off: the web tool's default horizon.</summary>
    public const int Horizon = 3;

    /// <summary>Cut-off months, one month apart, ending <see cref="Horizon"/> months before the data ends.</summary>
    public const int Origins = 6;

    public static IReadOnlyList<SkuResult> Run(IReadOnlyList<SkuSeries> skus, double webAlpha = WebToolMethod.DefaultAlpha)
    {
        var results = new SkuResult[skus.Count];
        Parallel.For(0, skus.Count, i => results[i] = RunSku(skus[i], webAlpha));
        return results;
    }

    /// <summary>The web tool only, for checking other alpha settings without re-running RetroPlanner.</summary>
    public static ErrorTotals RunWebTool(IReadOnlyList<SkuSeries> skus, double alpha, bool fillGaps = false)
    {
        var total = new ErrorTotals();
        foreach (var sku in skus)
        {
            foreach (int cutoff in Cutoffs(sku.Demand.Length))
            {
                var web = WebToolForecast(sku.Demand, cutoff, alpha, fillGaps);
                for (int h = 1; h <= Horizon; h++)
                {
                    total.Add(web[h - 1], sku.Demand[cutoff + h]);
                }
            }
        }

        return total;
    }

    public static IEnumerable<int> Cutoffs(int months)
    {
        for (int o = Origins - 1; o >= 0; o--)
        {
            int cutoff = months - 1 - Horizon - o;
            if (cutoff >= 0)
            {
                yield return cutoff;
            }
        }
    }

    /// <summary>RetroPlanner's forecast of months cutoff+1 to cutoff+Horizon; 0 when there is no sale yet.</summary>
    public static double[] RetroPlannerForecast(double[] demand, int cutoff)
    {
        int first = Array.FindIndex(demand, 0, cutoff + 1, v => v > 0);
        if (first < 0)
        {
            return new double[Horizon];
        }

        var history = demand[first..(cutoff + 1)];
        return Tournament.Run(new ForecastRequest(history, Horizon)).Forecast.ToArray();
    }

    /// <summary>
    /// The web tool's forecast of months cutoff+1 to cutoff+Horizon, dated from its last month
    /// with a record. With <paramref name="fillGaps"/> it is given RetroPlanner's history instead
    /// (every month from the first sale, 0 where there was none), to separate the effect of the
    /// data preparation from the effect of the method.
    /// </summary>
    public static double[] WebToolForecast(double[] demand, int cutoff, double alpha, bool fillGaps = false)
    {
        int firstSale = Array.FindIndex(demand, 0, cutoff + 1, v => v > 0);
        var months = Enumerable.Range(0, cutoff + 1)
            .Where(t => fillGaps ? firstSale >= 0 && t >= firstSale : demand[t] != 0)
            .ToList();
        if (months.Count == 0)
        {
            return new double[Horizon];
        }

        int last = months[^1];
        int ahead = cutoff + Horizon - last;
        var future = WebToolMethod.Forecast(months.Select(t => demand[t]).ToList(), ahead, alpha);
        return Enumerable.Range(1, Horizon).Select(h => future[cutoff + h - last - 1]).ToArray();
    }

    private static SkuResult RunSku(SkuSeries sku, double webAlpha)
    {
        var retro = new ErrorTotals();
        var web = new ErrorTotals();
        foreach (int cutoff in Cutoffs(sku.Demand.Length))
        {
            var r = RetroPlannerForecast(sku.Demand, cutoff);
            var w = WebToolForecast(sku.Demand, cutoff, webAlpha);
            for (int h = 1; h <= Horizon; h++)
            {
                double actual = sku.Demand[cutoff + h];
                retro.Add(r[h - 1], actual);
                web.Add(w[h - 1], actual);
            }
        }

        return new SkuResult(sku, retro, web);
    }
}
