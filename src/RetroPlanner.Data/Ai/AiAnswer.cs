using System.Globalization;
using System.Text.Json;
using RetroPlanner.Engine.Planning;

namespace RetroPlanner.Data.Ai;

/// <summary>An AI reply read into advice per SKU, with anything that had to be set aside.</summary>
public sealed record AiAnswer(string Summary, IReadOnlyList<AiSkuInsight> Skus, IReadOnlyList<string> Problems);

/// <summary>
/// Reads the JSON object the instruction asks for. Tolerates a code fence or text around the
/// object; drops entries for SKUs that were not sent, and negative or non-numeric quantities.
/// </summary>
public static class AiAnswerParser
{
    public const int MaxTextLength = 2000;

    /// <summary>Parses the reply, or returns null with a reason when no usable JSON object is in it.</summary>
    public static AiAnswer? TryParse(string reply, IReadOnlyCollection<string> sentSkus, out string? failure)
    {
        failure = null;
        string? json = ExtractObject(reply);
        if (json is null)
        {
            failure = "The reply has no JSON object in it.";
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException ex)
        {
            failure = $"The reply's JSON could not be read ({ex.Message}).";
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                failure = "The reply has no \"items\" list.";
                return null;
            }

            var sent = new HashSet<string>(sentSkus, StringComparer.Ordinal);
            var byUpper = sentSkus.GroupBy(s => s.ToUpperInvariant()).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
            var problems = new List<string>();
            var result = new Dictionary<string, AiSkuInsight>(StringComparer.Ordinal);
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string code = Text(item, "sku");
                if (!sent.Contains(code) && byUpper.TryGetValue(code.ToUpperInvariant(), out var match))
                {
                    code = match;
                }

                if (!sent.Contains(code))
                {
                    problems.Add(code.Length == 0 ? "An entry without a SKU was ignored." : $"Advice for '{Cut(code, 64)}', which was not sent, was ignored.");
                    continue;
                }

                if (result.ContainsKey(code))
                {
                    problems.Add($"A second entry for {code} was ignored.");
                    continue;
                }

                result[code] = new AiSkuInsight(
                    code,
                    Text(item, "advice"),
                    Quantity(item, "suggested_order", code, problems),
                    Quantity(item, "extra_safety_stock", code, problems),
                    List(item, "reasons"),
                    List(item, "notes_used"),
                    List(item, "assumptions"));
            }

            foreach (string code in sentSkus.Where(c => !result.ContainsKey(c)))
            {
                problems.Add($"The reply has no advice for {code}.");
            }

            if (result.Count == 0)
            {
                failure = "The reply has no advice for any SKU that was sent.";
                return null;
            }

            var ordered = sentSkus.Where(result.ContainsKey).Select(c => result[c]).ToList();
            return new AiAnswer(Text(root, "summary"), ordered, problems);
        }
    }

    /// <summary>The outermost {...} in the reply, skipping a Markdown code fence or text around it.</summary>
    internal static string? ExtractObject(string reply)
    {
        int start = reply.IndexOf('{');
        int end = reply.LastIndexOf('}');
        return start >= 0 && end > start ? reply[start..(end + 1)] : null;
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Flatten(v.GetString()) : string.Empty;

    private static List<string> List(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v))
        {
            return [];
        }

        if (v.ValueKind == JsonValueKind.String)
        {
            string one = Flatten(v.GetString());
            return one.Length == 0 ? [] : [one];
        }

        return v.ValueKind != JsonValueKind.Array
            ? []
            : v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                .Select(x => Flatten(x.GetString())).Where(s => s.Length > 0).Take(20).ToList();
    }

    private static double? Quantity(JsonElement e, string name, string code, List<string> problems)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        double value;
        if (v.ValueKind == JsonValueKind.Number)
        {
            value = v.GetDouble();
        }
        else if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            value = parsed;
        }
        else
        {
            problems.Add($"{code}: {name} was not a number and was ignored.");
            return null;
        }

        if (value < 0 || double.IsNaN(value) || double.IsInfinity(value))
        {
            problems.Add($"{code}: a negative or invalid {name} was ignored.");
            return null;
        }

        // Nobody buys half a unit: the AI's quantities are rounded up to whole units (ADR 002).
        return ReadableFigures.Up(value);
    }

    /// <summary>One line, trimmed and capped, so stored lists stay one item per line.</summary>
    private static string Flatten(string? s) =>
        Cut(string.Join(' ', (s ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim())).Trim(), MaxTextLength);

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}
