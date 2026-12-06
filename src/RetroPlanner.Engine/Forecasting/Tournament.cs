using System.Globalization;

namespace RetroPlanner.Engine.Forecasting;

public enum DemandClass
{
    /// <summary>Fewer than 6 months of history: SES only, low confidence.</summary>
    Limited,

    /// <summary>30% or more of months are zero.</summary>
    Intermittent,

    /// <summary>Coefficient of variation below 0.5.</summary>
    Stable,

    /// <summary>Coefficient of variation 0.5 to 1.0.</summary>
    Variable,

    /// <summary>Coefficient of variation above 1.0.</summary>
    Volatile,
}

public enum ScoreMetric
{
    /// <summary>No holdout (limited data).</summary>
    None,

    /// <summary>Mean absolute percentage error.</summary>
    Mape,

    /// <summary>Weighted absolute percentage error: total absolute error / total actual. Used when a holdout month is 0.</summary>
    Wape,

    /// <summary>Mean absolute error. Used when every holdout month is 0.</summary>
    Mae,
}

public enum Confidence
{
    High,
    Medium,
    Low,
}

/// <summary>One candidate's result on the holdout.</summary>
public sealed record CandidateScore(ForecastMethod Method, IReadOnlyList<double> Parameters, double Score, IReadOnlyList<double> HoldoutForecast);

public sealed record ForecastRequest(
    IReadOnlyList<double> History,
    int Horizon,
    ForecastMethod? PreviousMethod = null,
    ForecastMethod? OverrideMethod = null);

public sealed record ForecastOutcome(
    DemandClass Class,
    ForecastMethod Method,
    IReadOnlyList<double> Parameters,
    ScoreMetric Metric,
    double? Score,
    IReadOnlyList<CandidateScore> Candidates,
    int HoldoutMonths,
    IReadOnlyList<double> Forecast,
    double Sigma,
    Confidence Confidence,
    bool KeptPrevious,
    bool Overridden,
    string Explanation);

/// <summary>
/// Chooses a forecasting method per SKU by holdout error and forecasts with it.
/// Parameters are tuned on the training months by one-step-ahead squared error; the
/// methods then compete on the held-out months; the winner is re-tuned on the whole
/// history and forecasts the horizon. See docs/methods/forecasting.md.
/// </summary>
public static class Tournament
{
    public const int MinimumMonths = 6;
    public const double IntermittentZeroShare = 0.3;
    public const double StabilityMargin = 0.10;
    public const int SigmaWindow = 12;

    public static readonly double[] AlphaGrid = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9];
    public static readonly double[] BetaGrid = [0.05, 0.1, 0.2, 0.3];
    public static readonly double[] GammaGrid = [0.05, 0.1, 0.2, 0.3];
    public static readonly double[] PhiGrid = [0.8, 0.9, 0.98];
    public static readonly double[] CrostonAlphaGrid = [0.05, 0.1, 0.15, 0.2, 0.3];

    private const double RelativeTolerance = 1e-9;

    public static string Name(ForecastMethod method) => method switch
    {
        ForecastMethod.Naive => "Naive",
        ForecastMethod.Ses => "SES",
        ForecastMethod.DampedHolt => "Holt",
        ForecastMethod.HoltWinters => "Holt-Winters",
        ForecastMethod.Croston => "Croston",
        ForecastMethod.Sba => "SBA",
        _ => method.ToString(),
    };

    public static int HoldoutLength(int months) => months >= 24 ? 6 : 3;

    public static DemandClass Classify(IReadOnlyList<double> y)
    {
        if (y.Count < MinimumMonths)
        {
            return DemandClass.Limited;
        }

        int zeros = y.Count(v => v == 0);
        if (zeros >= IntermittentZeroShare * y.Count)
        {
            return DemandClass.Intermittent;
        }

        double mean = 0;
        foreach (double v in y)
        {
            mean += v;
        }

        mean /= y.Count;
        double ss = 0;
        foreach (double v in y)
        {
            ss += (v - mean) * (v - mean);
        }

        double cv = Math.Sqrt(ss / y.Count) / mean;
        return cv < 0.5 ? DemandClass.Stable : cv <= 1.0 ? DemandClass.Variable : DemandClass.Volatile;
    }

    /// <summary>Methods that compete for a series of this class and training length, in tie-break order (simplest first).</summary>
    public static IReadOnlyList<ForecastMethod> Candidates(DemandClass cls, int trainingMonths)
    {
        if (cls == DemandClass.Limited)
        {
            return [ForecastMethod.Ses];
        }

        if (cls == DemandClass.Intermittent)
        {
            return [ForecastMethod.Naive, ForecastMethod.Ses, ForecastMethod.Croston, ForecastMethod.Sba];
        }

        var list = new List<ForecastMethod> { ForecastMethod.Naive, ForecastMethod.Ses };
        if (trainingMonths >= MinimumMonths)
        {
            list.Add(ForecastMethod.DampedHolt);
        }

        if (trainingMonths >= 2 * Models.SeasonLength)
        {
            list.Add(ForecastMethod.HoltWinters);
        }

        return list;
    }

    public static ForecastOutcome Run(ForecastRequest request)
    {
        double[] y = [.. request.History];
        if (y.Length == 0)
        {
            throw new ArgumentException("History is empty.", nameof(request));
        }

        if (request.Horizon < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Horizon must be at least 1 month.");
        }

        if (y.Any(v => v < 0 || !double.IsFinite(v)))
        {
            throw new ArgumentException("History must be finite and not negative; prepare it with SeriesPreparer.", nameof(request));
        }

        var cls = Classify(y);
        if (cls == DemandClass.Limited)
        {
            return Limited(y, request.Horizon);
        }

        int holdout = HoldoutLength(y.Length);
        double[] train = y[..^holdout];
        double[] actual = y[^holdout..];
        var methods = Candidates(cls, train.Length);
        var metric = MetricFor(actual);

        var scores = new List<CandidateScore>();
        foreach (var method in methods)
        {
            var p = Tune(method, train);
            var fc = Floor(Models.Fit(method, train, p, holdout).Ahead);
            scores.Add(new CandidateScore(method, p, Score(metric, actual, fc), fc));
        }

        var winner = scores[0];
        foreach (var s in scores.Skip(1))
        {
            if (Less(s.Score, winner.Score))
            {
                winner = s;
            }
        }

        var chosen = winner;
        bool kept = false;
        bool overridden = false;
        if (request.OverrideMethod is ForecastMethod forced && scores.FirstOrDefault(s => s.Method == forced) is CandidateScore o)
        {
            chosen = o;
            overridden = true;
        }
        else if (request.PreviousMethod is ForecastMethod prev && prev != winner.Method
                 && scores.FirstOrDefault(s => s.Method == prev) is CandidateScore previous
                 && !Less(winner.Score, previous.Score * (1 - StabilityMargin)))
        {
            chosen = previous;
            kept = true;
        }

        var final = Tune(chosen.Method, y);
        var fit = Models.Fit(chosen.Method, y, final, request.Horizon);
        double sigma = Sigma(y, fit.OneStep);
        var confidence = ConfidenceFor(metric, chosen.Score, cls);
        string explanation = Explain(chosen, scores, metric, holdout, kept, overridden, winner);

        return new ForecastOutcome(cls, chosen.Method, final, metric, chosen.Score, scores, holdout,
            Floor(fit.Ahead), sigma, confidence, kept, overridden, explanation);
    }

    private static ForecastOutcome Limited(double[] y, int horizon)
    {
        var p = Tune(ForecastMethod.Ses, y);
        var fit = Models.Fit(ForecastMethod.Ses, y, p, horizon);
        double sigma = Sigma(y, fit.OneStep);
        string text = $"SES chosen; only {y.Length} month(s) of history, so no holdout test. Low confidence.";
        return new ForecastOutcome(DemandClass.Limited, ForecastMethod.Ses, p, ScoreMetric.None, null, [], 0,
            Floor(fit.Ahead), sigma, Confidence.Low, false, false, text);
    }

    /// <summary>The grid point with the lowest mean squared one-step error on <paramref name="y"/>; the first point wins ties.</summary>
    internal static IReadOnlyList<double> Tune(ForecastMethod method, double[] y)
    {
        IEnumerable<double[]> grid = method switch
        {
            ForecastMethod.Naive => [[]],
            ForecastMethod.Ses => AlphaGrid.Select(a => new[] { a }),
            ForecastMethod.DampedHolt => from a in AlphaGrid from b in BetaGrid from f in PhiGrid select new[] { a, b, f },
            ForecastMethod.HoltWinters => from a in AlphaGrid from b in BetaGrid from g in GammaGrid select new[] { a, b, g },
            ForecastMethod.Croston or ForecastMethod.Sba => CrostonAlphaGrid.Select(a => new[] { a }),
            _ => throw new ArgumentOutOfRangeException(nameof(method)),
        };

        double[]? best = null;
        double bestMse = double.PositiveInfinity;
        foreach (var p in grid)
        {
            double mse = Mse(y, Models.Fit(method, y, p, 1).OneStep);
            if (best is null || Less(mse, bestMse))
            {
                best = p;
                bestMse = mse;
            }
        }

        return best!;
    }

    private static double Mse(double[] y, double[] oneStep)
    {
        double sum = 0;
        int n = 0;
        for (int t = 0; t < y.Length; t++)
        {
            if (!double.IsNaN(oneStep[t]))
            {
                double e = y[t] - oneStep[t];
                sum += e * e;
                n++;
            }
        }

        return n == 0 ? 0 : sum / n;
    }

    /// <summary>RMSE of the one-step errors over the last 12 months that have one. If there are none, the series mean.</summary>
    internal static double Sigma(double[] y, double[] oneStep)
    {
        double sum = 0;
        int n = 0;
        for (int t = y.Length - 1; t >= 0 && n < SigmaWindow; t--)
        {
            if (!double.IsNaN(oneStep[t]))
            {
                double e = y[t] - oneStep[t];
                sum += e * e;
                n++;
            }
        }

        if (n == 0)
        {
            double mean = 0;
            foreach (double v in y)
            {
                mean += v;
            }

            return mean / y.Length;
        }

        return Math.Sqrt(sum / n);
    }

    public static ScoreMetric MetricFor(IReadOnlyList<double> actual) =>
        actual.All(a => a == 0) ? ScoreMetric.Mae : actual.Any(a => a == 0) ? ScoreMetric.Wape : ScoreMetric.Mape;

    public static double Score(ScoreMetric metric, IReadOnlyList<double> actual, IReadOnlyList<double> forecast)
    {
        double absError = 0;
        double ape = 0;
        double total = 0;
        for (int i = 0; i < actual.Count; i++)
        {
            double e = Math.Abs(actual[i] - forecast[i]);
            absError += e;
            total += actual[i];
            if (metric == ScoreMetric.Mape)
            {
                ape += e / actual[i];
            }
        }

        return metric switch
        {
            ScoreMetric.Mape => ape / actual.Count,
            ScoreMetric.Wape => absError / total,
            ScoreMetric.Mae => absError / actual.Count,
            _ => throw new ArgumentOutOfRangeException(nameof(metric)),
        };
    }

    private static Confidence ConfidenceFor(ScoreMetric metric, double score, DemandClass cls)
    {
        if (metric == ScoreMetric.Mae)
        {
            return Confidence.Low;
        }

        var c = score < 0.2 ? Confidence.High : score <= 0.5 ? Confidence.Medium : Confidence.Low;
        if (cls == DemandClass.Volatile && c == Confidence.High)
        {
            c = Confidence.Medium;
        }

        return c;
    }

    public static string FormatScore(ScoreMetric metric, double score) => metric == ScoreMetric.Mae
        ? score.ToString("0.##", CultureInfo.InvariantCulture)
        : (score * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public static string MetricName(ScoreMetric metric) => metric switch
    {
        ScoreMetric.Mape => "MAPE",
        ScoreMetric.Wape => "WAPE",
        ScoreMetric.Mae => "MAE",
        _ => "none",
    };

    private static string Explain(CandidateScore chosen, List<CandidateScore> scores, ScoreMetric metric, int holdout,
        bool kept, bool overridden, CandidateScore winner)
    {
        string m = MetricName(metric);
        var others = scores.Where(s => s != chosen).OrderBy(s => s.Score)
            .Select(s => $"{Name(s.Method)} {FormatScore(metric, s.Score)}");
        string text = $"{Name(chosen.Method)} chosen; {m} {FormatScore(metric, chosen.Score)}"
                      + (scores.Count > 1 ? " vs " + string.Join(" vs ", others) : string.Empty)
                      + $"; holdout {holdout} months";
        if (kept)
        {
            text += $"; kept from the last run because {Name(winner.Method)} was not more than {StabilityMargin:P0} better";
        }

        if (overridden)
        {
            text += $"; set by override (best was {Name(winner.Method)})";
        }

        if (metric == ScoreMetric.Wape)
        {
            text += "; WAPE used because a holdout month was 0";
        }

        return text + ".";
    }

    private static bool Less(double a, double b) => a < b - (RelativeTolerance * Math.Max(1, Math.Abs(b)));

    private static double[] Floor(double[] values) => values.Select(v => Math.Max(0, v)).ToArray();
}
