using System.Text.Json;
using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Tests.Planning;

/// <summary>
/// Golden cases from fixtures/planning/planning-cases.json: synthetic SKUs for a made-up
/// company, with expected values from an independent implementation of
/// docs/methods/planning.md. Every value must match to the fixture tolerance (0.01).
/// </summary>
public class PlanningGoldenTests
{
    private static readonly JsonDocument Fixture = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "planning", "planning-cases.json")));

    private static double Tolerance => Fixture.RootElement.GetProperty("tolerance").GetDouble();

    public static TheoryData<string> CaseIds()
    {
        var data = new TheoryData<string>();
        foreach (var c in Fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            data.Add(c.GetProperty("id").GetString()!);
        }

        return data;
    }

    public static TheoryData<string> RangeIds()
    {
        var data = new TheoryData<string>();
        foreach (var r in Fixture.RootElement.GetProperty("ranges").EnumerateArray())
        {
            data.Add(r.GetProperty("id").GetString()!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(CaseIds))]
    public void Planner_matches_golden_case(string id)
    {
        var c = Find("cases", id);
        var i = c.GetProperty("input");
        var e = c.GetProperty("expected");

        var result = InventoryPlanner.Plan(new PlanningInput(
            MonthlyForecast: i.GetProperty("forecast").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
            Sigma: i.GetProperty("sigma").GetDouble(),
            LeadTimeDays: i.GetProperty("leadTimeDays").GetDouble(),
            ServiceLevel: i.GetProperty("serviceLevel").GetDouble(),
            ReviewPeriodMonths: i.GetProperty("reviewPeriodMonths").GetDouble(),
            OnHand: i.GetProperty("onHand").GetDouble(),
            OnOrder: i.GetProperty("onOrder").GetDouble(),
            Moq: OptionalDouble(i, "moq"),
            PackSize: OptionalDouble(i, "packSize")));

        AssertClose(e, "z", result.Z);
        AssertClose(e, "protectionDays", result.ProtectionDays);
        AssertClose(e, "safetyStock", result.SafetyStock);
        AssertClose(e, "leadTimeDemand", result.LeadTimeDemand);
        AssertClose(e, "reorderPoint", result.ReorderPoint);
        AssertClose(e, "orderUpToLevel", result.OrderUpToLevel);
        AssertClose(e, "inventoryPosition", result.InventoryPosition);
        Assert.Equal(e.GetProperty("atOrBelowReorderPoint").GetBoolean(), result.AtOrBelowReorderPoint);
        AssertClose(e, "rawOrderQuantity", result.RawOrderQuantity);
        Assert.Equal(e.GetProperty("suggestedOrder").GetDouble(), result.SuggestedOrder);
    }

    [Theory]
    [MemberData(nameof(RangeIds))]
    public void Planning_range_matches_golden_case(string id)
    {
        var r = Find("ranges", id);
        var forecast = r.GetProperty("forecast").EnumerateArray().Select(x => x.GetDouble()).ToArray();

        var points = InventoryPlanner.PlanningRange(
            forecast, r.GetProperty("sigma").GetDouble(), r.GetProperty("serviceLevel").GetDouble());

        var expected = r.GetProperty("expected").EnumerateArray().ToList();
        Assert.Equal(expected.Count, points.Count);
        for (int k = 0; k < expected.Count; k++)
        {
            Assert.Equal(expected[k].GetProperty("month").GetInt32(), points[k].Month);
            AssertClose(expected[k], "low", points[k].Low, $"month {k + 1}");
            AssertClose(expected[k], "high", points[k].High, $"month {k + 1}");
        }
    }

    private static JsonElement Find(string section, string id) =>
        Fixture.RootElement.GetProperty(section).EnumerateArray()
            .Single(x => x.GetProperty("id").GetString() == id);

    private static double? OptionalDouble(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static void AssertClose(JsonElement expected, string name, double actual, string where = "")
    {
        double want = expected.GetProperty(name).GetDouble();
        Assert.True(
            Math.Abs(want - actual) <= Tolerance,
            $"{name}{(where.Length > 0 ? " (" + where + ")" : "")}: expected {want}, got {actual:0.######}");
    }
}
