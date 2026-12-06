using System.Diagnostics;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Tests.Forecasting;

public class ForecastBehaviourTests
{
    private static readonly YearMonth Dec2026 = new(2026, 12);

    [Fact]
    public void Months_without_sales_become_zero_between_first_sale_and_last_closed_month()
    {
        // PRD acceptance: a SKU with sales only in Jan and Apr gets 0 for Feb and Mar.
        var s = SeriesPreparer.Prepare([(new YearMonth(2026, 1), 10), (new YearMonth(2026, 4), 7)], new YearMonth(2026, 6));
        Assert.Equal(new YearMonth(2026, 1), s.Start);
        Assert.Equal([10.0, 0, 0, 7, 0, 0], s.Values);
    }

    [Fact]
    public void Leading_empty_months_open_months_and_negative_totals_are_handled()
    {
        var s = SeriesPreparer.Prepare(
            [(new YearMonth(2026, 8), -3), (new YearMonth(2026, 9), 5), (new YearMonth(2026, 10), -2), (new YearMonth(2027, 1), 99)],
            Dec2026);
        Assert.Equal(new YearMonth(2026, 9), s.Start); // a return before the first sale does not start the series
        Assert.Equal([5.0, 0, 0, 0], s.Values);
        Assert.Equal(1, s.NegativeMonthsFloored);
        Assert.Empty(SeriesPreparer.Prepare([(new YearMonth(2026, 3), 0)], Dec2026).Values);
    }

    [Fact]
    public void Classification_follows_history_length_zero_share_and_variation()
    {
        Assert.Equal(DemandClass.Limited, Tournament.Classify([5, 6, 7, 8, 9]));
        Assert.Equal(DemandClass.Intermittent, Tournament.Classify([0, 4, 0, 5, 6, 0, 7, 8, 9, 3]));
        Assert.Equal(DemandClass.Stable, Tournament.Classify([100, 98, 102, 101, 99, 100]));
        Assert.Equal(DemandClass.Volatile, Tournament.Classify([1, 1, 1, 1, 1, 60]));
    }

    [Fact]
    public void Holt_winters_competes_only_with_24_training_months()
    {
        Assert.DoesNotContain(ForecastMethod.HoltWinters, Tournament.Candidates(DemandClass.Stable, 23));
        Assert.Contains(ForecastMethod.HoltWinters, Tournament.Candidates(DemandClass.Stable, 24));
        Assert.DoesNotContain(ForecastMethod.DampedHolt, Tournament.Candidates(DemandClass.Stable, 5));
        Assert.Equal([ForecastMethod.Naive, ForecastMethod.Ses, ForecastMethod.Croston, ForecastMethod.Sba],
            Tournament.Candidates(DemandClass.Intermittent, 30));
    }

    [Fact]
    public void Metric_switches_to_wape_or_mae_when_the_holdout_has_zero_months()
    {
        Assert.Equal(ScoreMetric.Mape, Tournament.MetricFor([1, 2, 3]));
        Assert.Equal(ScoreMetric.Wape, Tournament.MetricFor([1, 0, 3]));
        Assert.Equal(ScoreMetric.Mae, Tournament.MetricFor([0, 0, 0]));
        Assert.Equal(0.25, Tournament.Score(ScoreMetric.Mape, [100, 100], [75, 125]), 12);
        Assert.Equal(0.5, Tournament.Score(ScoreMetric.Wape, [10, 0], [5, 0]), 12);
    }

    [Fact]
    public void Every_result_names_the_method_metric_and_all_candidate_scores()
    {
        var y = Enumerable.Range(0, 30).Select(t => 50.0 + (2 * t) + (t % 3)).ToArray();
        var r = Tournament.Run(new ForecastRequest(y, 12));
        Assert.Equal(Tournament.Candidates(r.Class, 24).Count, r.Candidates.Count);
        Assert.Contains(Tournament.Name(r.Method) + " chosen", r.Explanation);
        foreach (var c in r.Candidates.Where(c => c.Method != r.Method))
        {
            Assert.Contains(Tournament.Name(c.Method), r.Explanation);
        }

        Assert.Contains("holdout 6 months", r.Explanation);
        Assert.Equal(12, r.Forecast.Count);
    }

    [Fact]
    public void Forecasts_are_never_negative()
    {
        var falling = Enumerable.Range(0, 20).Select(t => Math.Max(0, 100.0 - (6 * t))).ToArray();
        var r = Tournament.Run(new ForecastRequest(falling, 24, OverrideMethod: ForecastMethod.DampedHolt));
        Assert.All(r.Forecast, f => Assert.True(f >= 0));
        Assert.All(r.Candidates.SelectMany(c => c.HoldoutForecast), f => Assert.True(f >= 0));
    }

    [Fact]
    public void The_same_history_always_gives_the_same_forecast()
    {
        var y = Enumerable.Range(0, 36).Select(t => 80 + (40 * Math.Sin(t * Math.PI / 6)) + (t % 5)).ToArray();
        var a = Tournament.Run(new ForecastRequest(y, 12));
        var b = Tournament.Run(new ForecastRequest(y, 12));
        Assert.Equal(a.Forecast, b.Forecast);
        Assert.Equal(a.Method, b.Method);
    }

    [Fact]
    public void Limited_history_uses_ses_without_a_holdout_and_low_confidence()
    {
        var r = Tournament.Run(new ForecastRequest([4, 6, 5], 3));
        Assert.Equal(ForecastMethod.Ses, r.Method);
        Assert.Equal(ScoreMetric.None, r.Metric);
        Assert.Equal(Confidence.Low, r.Confidence);
        Assert.Empty(r.Candidates);
        Assert.Equal(4, Tournament.Run(new ForecastRequest([4], 2)).Forecast[0]);
    }

    [Fact]
    public void An_override_for_a_method_that_cannot_run_is_ignored()
    {
        var r = Tournament.Run(new ForecastRequest([10, 12, 11, 13, 12, 14, 13, 12], 3, OverrideMethod: ForecastMethod.HoltWinters));
        Assert.False(r.Overridden);
    }

    [Fact]
    public void Bad_input_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Tournament.Run(new ForecastRequest([], 3)));
        Assert.Throws<ArgumentException>(() => Tournament.Run(new ForecastRequest([1, -2, 3], 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Tournament.Run(new ForecastRequest([1, 2, 3], 0)));
    }

    [Fact]
    public void Five_hundred_skus_of_36_months_forecast_well_inside_30_seconds()
    {
        var rng = new Random(500);
        var portfolio = Enumerable.Range(0, 500)
            .Select(_ => Enumerable.Range(0, 36).Select(t => Math.Max(0, Math.Round(50 + (20 * Math.Sin(t * Math.PI / 6)) + (rng.NextDouble() * 30)))).ToArray())
            .ToList();
        var clock = Stopwatch.StartNew();
        foreach (var y in portfolio)
        {
            Tournament.Run(new ForecastRequest(y, 24));
        }

        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed.TotalSeconds:0.0} s");
    }
}
