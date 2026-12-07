using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data;

/// <summary>The request format an AI service speaks.</summary>
public enum AiFormat
{
    /// <summary>Chat Completions: OpenAI, Azure OpenAI, Gemini, xAI, OpenRouter, Ollama, LM Studio and others.</summary>
    OpenAiCompatible,

    /// <summary>Anthropic Messages API.</summary>
    AnthropicMessages,
}

/// <summary>
/// One of the user's own AI services. The key is not part of it: it is kept in Windows
/// Credential Manager and read only when a request is sent.
/// </summary>
public sealed record AiConnection(
    long Id,
    string Name,
    AiFormat Format,
    string Endpoint,
    string Model,
    bool AllowLocalHttp,
    int TimeoutSeconds,
    string ApiVersion = "")
{
    public const int MinTimeoutSeconds = 60;
    public const int MaxTimeoutSeconds = 900;
    public const int DefaultTimeoutSeconds = 180;

    /// <summary>
    /// The anthropic-version RetroPlanner's request is built for. A connection may name
    /// another date in <see cref="ApiVersion"/>; blank means this one.
    /// </summary>
    public const string DefaultAnthropicVersion = "2026-10-21";

    /// <summary>The anthropic-version header to send: the connection's own, or the built-in one.</summary>
    public string EffectiveApiVersion => string.IsNullOrWhiteSpace(ApiVersion) ? DefaultAnthropicVersion : ApiVersion.Trim();

    public string FormatLabel => Format == AiFormat.AnthropicMessages ? "Anthropic Messages" : "OpenAI-compatible";

    /// <summary>Problems that stop the connection being saved or used, in plain words.</summary>
    public IEnumerable<string> Problems()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            yield return "Give the connection a name.";
        }
        else if (Name.Length > 60)
        {
            yield return "The name can be at most 60 characters.";
        }

        if (string.IsNullOrWhiteSpace(Model))
        {
            yield return "Enter the model name the service expects.";
        }

        if (!string.IsNullOrWhiteSpace(ApiVersion))
        {
            if (Format != AiFormat.AnthropicMessages)
            {
                yield return "API version is only for the Anthropic Messages format. For Azure, put api-version in the endpoint address.";
            }
            else if (!DateOnly.TryParseExact(ApiVersion.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                yield return $"API version must be a date such as {DefaultAnthropicVersion}, or blank for the built-in one.";
            }
        }

        if (TimeoutSeconds is < MinTimeoutSeconds or > MaxTimeoutSeconds)
        {
            yield return $"The time limit must be {MinTimeoutSeconds} to {MaxTimeoutSeconds} seconds.";
        }

        if (!Uri.TryCreate(Endpoint?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            yield return "The endpoint must be a full web address, such as https://api.openai.com/v1/chat/completions.";
        }
        else if (uri.Scheme == Uri.UriSchemeHttp)
        {
            if (!uri.IsLoopback)
            {
                yield return "The endpoint must use https. Plain http is allowed only for a service on this computer (localhost).";
            }
            else if (!AllowLocalHttp)
            {
                yield return "This is a plain http address on this computer. Tick 'Allow http on this computer' to use it.";
            }
        }
    }

    /// <summary>True for a service on this computer, which may need no key.</summary>
    public bool IsLocal => Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) && uri.IsLoopback;
}

/// <summary>One SKU's part of an AI answer. Advisory: never applied to any figure.</summary>
public sealed record AiSkuInsight(
    string SkuCode,
    string Advice,
    double? SuggestedOrder,
    double? ExtraSafetyStock,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> NotesUsed,
    IReadOnlyList<string> Assumptions);

/// <summary>A saved AI request: what was sent, what came back, and the advice per SKU.</summary>
public sealed record AiInsight(
    long Id,
    long OrgId,
    long? RunId,
    string ConnectionName,
    string Model,
    DateTime CreatedAtUtc,
    double Seconds,
    string Payload,
    string Response,
    string Summary,
    IReadOnlyList<AiSkuInsight> Skus);

/// <summary>Stores AI connections (without keys) and AI insights.</summary>
public sealed class AiStore(Database db)
{
    // ------------------------------------------------------------ connections

    public IReadOnlyList<AiConnection> Connections()
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, format, endpoint, model, allow_local_http, timeout_seconds, api_version FROM ai_connection ORDER BY name COLLATE NOCASE;";
        var list = new List<AiConnection>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AiConnection(r.GetInt64(0), r.GetString(1),
                r.GetString(2) == "anthropic" ? AiFormat.AnthropicMessages : AiFormat.OpenAiCompatible,
                r.GetString(3), r.GetString(4), r.GetInt64(5) != 0, r.GetInt32(6), r.GetString(7)));
        }

        return list;
    }

    /// <summary>Adds (Id 0) or updates a connection and returns it with its id.</summary>
    public AiConnection Save(AiConnection connection)
    {
        var clean = connection with
        {
            Name = connection.Name.Trim(),
            Endpoint = connection.Endpoint.Trim(),
            Model = connection.Model.Trim(),
            ApiVersion = (connection.ApiVersion ?? string.Empty).Trim(),
        };
        var problems = clean.Problems().ToList();
        if (problems.Count > 0)
        {
            throw new RetroPlannerException(string.Join(" ", problems));
        }

        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.Parameters.AddWithValue("$name", clean.Name);
        cmd.Parameters.AddWithValue("$format", clean.Format == AiFormat.AnthropicMessages ? "anthropic" : "openai");
        cmd.Parameters.AddWithValue("$endpoint", clean.Endpoint);
        cmd.Parameters.AddWithValue("$model", clean.Model);
        cmd.Parameters.AddWithValue("$http", clean.AllowLocalHttp ? 1 : 0);
        cmd.Parameters.AddWithValue("$timeout", clean.TimeoutSeconds);
        cmd.Parameters.AddWithValue("$version", clean.ApiVersion);
        try
        {
            if (clean.Id == 0)
            {
                cmd.CommandText = """
                    INSERT INTO ai_connection (name, format, endpoint, model, allow_local_http, timeout_seconds, api_version, created_at)
                    VALUES ($name, $format, $endpoint, $model, $http, $timeout, $version, $now) RETURNING id;
                    """;
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                return clean with { Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) };
            }

            cmd.CommandText = """
                UPDATE ai_connection SET name = $name, format = $format, endpoint = $endpoint, model = $model,
                       allow_local_http = $http, timeout_seconds = $timeout, api_version = $version
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", clean.Id);
            if (cmd.ExecuteNonQuery() == 0)
            {
                throw new RetroPlannerException("That AI connection no longer exists.");
            }

            return clean;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new RetroPlannerException($"There is already an AI connection named '{clean.Name}'.");
        }
    }

    public void Delete(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM ai_connection WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // ------------------------------------------------------------ insights

    public long SaveInsight(AiInsight insight)
    {
        using var c = db.Connect();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ai_insight (org_id, run_id, connection_name, model, created_at, seconds, payload, response, summary)
            VALUES ($org, $run, $conn, $model, $at, $secs, $payload, $response, $summary) RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$org", insight.OrgId);
        cmd.Parameters.AddWithValue("$run", (object?)insight.RunId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$conn", insight.ConnectionName);
        cmd.Parameters.AddWithValue("$model", insight.Model);
        cmd.Parameters.AddWithValue("$at", insight.CreatedAtUtc.ToString("o", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$secs", insight.Seconds);
        cmd.Parameters.AddWithValue("$payload", insight.Payload);
        cmd.Parameters.AddWithValue("$response", insight.Response);
        cmd.Parameters.AddWithValue("$summary", insight.Summary);
        long id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);

        using var sku = c.CreateCommand();
        sku.Transaction = tx;
        sku.CommandText = """
            INSERT INTO ai_insight_sku (insight_id, sku_code, advice, suggested_order, extra_safety_stock, reasons, notes_used, assumptions)
            VALUES ($id, $code, $advice, $order, $extra, $reasons, $notes, $assumptions);
            """;
        foreach (var s in insight.Skus)
        {
            sku.Parameters.Clear();
            sku.Parameters.AddWithValue("$id", id);
            sku.Parameters.AddWithValue("$code", s.SkuCode);
            sku.Parameters.AddWithValue("$advice", s.Advice);
            sku.Parameters.AddWithValue("$order", (object?)s.SuggestedOrder ?? DBNull.Value);
            sku.Parameters.AddWithValue("$extra", (object?)s.ExtraSafetyStock ?? DBNull.Value);
            sku.Parameters.AddWithValue("$reasons", Join(s.Reasons));
            sku.Parameters.AddWithValue("$notes", Join(s.NotesUsed));
            sku.Parameters.AddWithValue("$assumptions", Join(s.Assumptions));
            sku.ExecuteNonQuery();
        }

        tx.Commit();
        return id;
    }

    /// <summary>The organisation's insights, newest first, without per-SKU rows.</summary>
    public IReadOnlyList<AiInsight> Insights(long orgId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, org_id, run_id, connection_name, model, created_at, seconds, payload, response, summary
            FROM ai_insight WHERE org_id = $org ORDER BY id DESC;
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        var list = new List<AiInsight>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadInsight(r, []));
        }

        return list;
    }

    public AiInsight GetInsight(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, org_id, run_id, connection_name, model, created_at, seconds, payload, response, summary
            FROM ai_insight WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            throw new RetroPlannerException("That AI insight no longer exists.");
        }

        return ReadInsight(r, SkuRows(c, id));
    }

    /// <summary>The newest AI advice for each SKU code, with when and from which connection it came.</summary>
    public IReadOnlyDictionary<string, (AiSkuInsight Insight, DateTime AtUtc, string Connection)> LatestBySku(long orgId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT s.sku_code, s.advice, s.suggested_order, s.extra_safety_stock, s.reasons, s.notes_used, s.assumptions,
                   i.created_at, i.connection_name
            FROM ai_insight_sku s JOIN ai_insight i ON i.id = s.insight_id
            WHERE i.org_id = $org
            ORDER BY i.id DESC;
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        var map = new Dictionary<string, (AiSkuInsight, DateTime, string)>(StringComparer.Ordinal);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            string code = r.GetString(0);
            if (!map.ContainsKey(code))
            {
                map[code] = (ReadSku(r), Time(r.GetString(7)), r.GetString(8));
            }
        }

        return map;
    }

    public void DeleteInsight(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM ai_insight WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    private static List<AiSkuInsight> SkuRows(SqliteConnection c, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT sku_code, advice, suggested_order, extra_safety_stock, reasons, notes_used, assumptions
            FROM ai_insight_sku WHERE insight_id = $id ORDER BY sku_code;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        var list = new List<AiSkuInsight>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadSku(r));
        }

        return list;
    }

    private static AiSkuInsight ReadSku(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1),
        r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3),
        Split(r.GetString(4)), Split(r.GetString(5)), Split(r.GetString(6)));

    private static AiInsight ReadInsight(SqliteDataReader r, IReadOnlyList<AiSkuInsight> skus) => new(
        r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetString(3), r.GetString(4),
        Time(r.GetString(5)), r.GetDouble(6), r.GetString(7), r.GetString(8), r.GetString(9), skus);

    private static DateTime Time(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    // Lists are stored one item per line; items never contain a line break (the parser flattens them).
    private static string Join(IReadOnlyList<string> items) => string.Join("\n", items);

    private static List<string> Split(string text) =>
        text.Length == 0 ? [] : [.. text.Split('\n')];
}
