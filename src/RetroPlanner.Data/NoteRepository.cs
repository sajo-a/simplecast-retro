using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data;

/// <summary>A free-text note on a SKU (Period is empty) or on one of its sales months.</summary>
public sealed record Note(string SkuCode, string Period, string Text, DateTime UpdatedAtUtc)
{
    public bool IsSkuNote => Period.Length == 0;
}

/// <summary>
/// Notes on SKUs and sales months. They are stored by SKU code, apart from the SKU and
/// sales rows, so re-importing or undoing an import never deletes one.
/// </summary>
public sealed class NoteRepository(Database db)
{
    /// <summary>The period of a SKU's own note.</summary>
    public const string SkuLevel = "";

    public const int MaxLength = 4000;

    /// <summary>Every SKU note for the organisation, by SKU code.</summary>
    public IReadOnlyDictionary<string, string> SkuNotes(long orgId) =>
        List(orgId, skuLevel: true).ToDictionary(n => n.SkuCode, n => n.Text, StringComparer.Ordinal);

    /// <summary>Every sales-month note for the organisation, by SKU code and month.</summary>
    public IReadOnlyDictionary<(string SkuCode, string Period), string> SalesNotes(long orgId) =>
        List(orgId, skuLevel: false).ToDictionary(n => (n.SkuCode, n.Period), n => n.Text);

    /// <summary>A SKU's own note followed by its month notes, oldest month first.</summary>
    public IReadOnlyList<Note> ForSku(long orgId, string skuCode)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT sku_code, period, text, updated_at FROM note WHERE org_id = $org AND sku_code = $code ORDER BY period;";
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$code", skuCode);
        return Read(cmd);
    }

    public string? Get(long orgId, string skuCode, string period)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT text FROM note WHERE org_id = $org AND sku_code = $code AND period = $period;";
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$code", skuCode);
        cmd.Parameters.AddWithValue("$period", period);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>Saves a note; blank text deletes it.</summary>
    public void Set(long orgId, string skuCode, string period, string? text)
    {
        using var c = db.Connect();
        Set(c, null, orgId, skuCode, period, text);
    }

    internal static void Set(SqliteConnection c, SqliteTransaction? tx, long orgId, string skuCode, string period, string? text)
    {
        string clean = Clean(text);
        if (clean.Length > MaxLength)
        {
            throw new RetroPlannerException($"A note can be at most {MaxLength} characters; this one has {clean.Length}.");
        }

        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$code", skuCode);
        cmd.Parameters.AddWithValue("$period", period);
        if (clean.Length == 0)
        {
            cmd.CommandText = "DELETE FROM note WHERE org_id = $org AND sku_code = $code AND period = $period;";
        }
        else
        {
            cmd.CommandText = """
                INSERT INTO note (org_id, sku_code, period, text, updated_at) VALUES ($org, $code, $period, $text, $now)
                ON CONFLICT (org_id, sku_code, period) DO UPDATE SET text = excluded.text, updated_at = excluded.updated_at;
                """;
            cmd.Parameters.AddWithValue("$text", clean);
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        }

        cmd.ExecuteNonQuery();
    }

    internal static Dictionary<(string Code, string Period), string> All(SqliteConnection c, SqliteTransaction? tx, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT sku_code, period, text FROM note WHERE org_id = $org;";
        cmd.Parameters.AddWithValue("$org", orgId);
        var map = new Dictionary<(string, string), string>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[(r.GetString(0), r.GetString(1))] = r.GetString(2);
        }

        return map;
    }

    /// <summary>Line endings made uniform and outer blank space removed.</summary>
    public static string Clean(string? text) => (text ?? string.Empty).ReplaceLineEndings("\n").Trim();

    /// <summary>The first line, cut to fit a table cell, with "..." when there is more.</summary>
    public static string Preview(string? text, int width)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string first = text.Split('\n')[0].Trim();
        bool more = first.Length < text.Length;
        if (first.Length > width - (more ? 3 : 0))
        {
            return first[..Math.Max(0, width - 3)] + "...";
        }

        return more ? first + "..." : first;
    }

    private List<Note> List(long orgId, bool skuLevel)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT sku_code, period, text, updated_at FROM note WHERE org_id = $org AND period {(skuLevel ? "=" : "<>")} '' ORDER BY sku_code, period;";
        cmd.Parameters.AddWithValue("$org", orgId);
        return Read(cmd);
    }

    private static List<Note> Read(SqliteCommand cmd)
    {
        var list = new List<Note>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Note(r.GetString(0), r.GetString(1), r.GetString(2),
                DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
        }

        return list;
    }
}
