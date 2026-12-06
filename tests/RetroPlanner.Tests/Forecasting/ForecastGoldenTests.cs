using System.Text.Json;
using RetroPlanner.Engine.Forecasting;

namespace RetroPlanner.Tests.Forecasting;

/// <summary>
/// Golden cases from fixtures/forecast/forecast-cases.json: synthetic series with the
/// tournament result from an independent Python implementation of
/// docs/methods/forecasting.md. Methods, parameters and flags must match exactly;
/// scores, forecasts and sigma to 1e-6 (well inside the PRD's 0.01).
/// </summary>
public class ForecastGoldenTests
{
    private const double Tolerance = 1e-6;

    private static readonly JsonDocument Fixture = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "forecast", "forecast-cases.json")));

    public static TheoryData<string> CaseIds()
    {
        var data = new TheoryData<string>();
        foreach (var c in Fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            data.Add(c.GetProperty("id").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Tournament_matches_golden_case(string id)
    {
        var c = Fixture.RootElement.GetProperty("cases").EnumerateArray().Single(x => x.GetProperty("id").GetString() == id);
        var e = c.GetProperty("expected");
        int horizon = Fixture.RootElement.GetProperty("horizon").GetInt32();

        var outcome = Tournament.Run(new ForecastRequest(
            Doubles(c.GetProperty("history")),
            horizon,
            MethodOrNull(c, "previous"),
            MethodOrNull(c, "override")));

        Assert.Equal(e.GetProperty("class").GetString(), outcome.Class.ToString());
        Assert.Equal(e.GetProperty("method").GetString(), outcome.Method.ToString());
        Assert.Equal(e.GetProperty("metric").GetString(), outcome.Metric.ToString());
        Assert.Equal(e.GetProperty("holdout").GetInt32(), outcome.HoldoutMonths);
        Assert.Equal(e.GetProperty("keptPrevious").GetBoolean(), outcome.KeptPrevious);
        Assert.Equal(e.GetProperty("overridden").GetBoolean(), outcome.Overridden);
        Assert.Equal(Doubles(e.GetProperty("parameters")), outcome.Parameters);
        Close(e.GetProperty("sigma").GetDouble(), outcome.Sigma, "sigma");

        if (e.GetProperty("score").ValueKind == JsonValueKind.Null)
        {
            Assert.Null(outcome.Score);
        }
        else
        {
            Close(e.GetProperty("score").GetDouble(), outcome.Score!.Value, "score");
        }

        var forecast = Doubles(e.GetProperty("forecast"));
        Assert.Equal(forecast.Length, outcome.Forecast.Count);
        for (int i = 0; i < forecast.Length; i++)
        {
            Close(forecast[i], outcome.Forecast[i], $"forecast[{i}]");
        }

        var candidates = e.GetProperty("candidates").EnumerateArray().ToList();
        Assert.Equal(candidates.Select(x => x.GetProperty("method").GetString()), outcome.Candidates.Select(x => x.Method.ToString()));
        for (int i = 0; i < candidates.Count; i++)
        {
            var name = outcome.Candidates[i].Method;
            Assert.Equal(Doubles(candidates[i].GetProperty("parameters")), outcome.Candidates[i].Parameters);
            Close(candidates[i].GetProperty("score").GetDouble(), outcome.Candidates[i].Score, $"{name} score");
            var hf = Doubles(candidates[i].GetProperty("holdoutForecast"));
            for (int j = 0; j < hf.Length; j++)
            {
                Close(hf[j], outcome.Candidates[i].HoldoutForecast[j], $"{name} holdout[{j}]");
            }
        }
    }

    private static double[] Doubles(JsonElement e) => e.EnumerateArray().Select(x => x.GetDouble()).ToArray();

    private static ForecastMethod? MethodOrNull(JsonElement c, string name) =>
        c.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Enum.Parse<ForecastMethod>(v.GetString()!) : null;

    private static void Close(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= Tolerance * Math.Max(1, Math.Abs(expected)),
            $"{what}: expected {expected}, got {actual}");
}
