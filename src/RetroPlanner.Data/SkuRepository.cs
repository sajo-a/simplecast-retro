using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data;

/// <summary>Reads SKUs and saves edits made on the SKU master screen.</summary>
public sealed class SkuRepository(Database db)
{
    public IReadOnlyList<Sku> List(long orgId)
    {
        using var c = db.Connect();
        return List(c, null, orgId);
    }

    internal static List<Sku> List(SqliteConnection c, SqliteTransaction? tx, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT id, org_id, sku_code, description, uom, lead_time_days, service_level,
                   moq, pack_size, on_hand, on_order, method_override
            FROM sku WHERE org_id = $org ORDER BY sku_code COLLATE NOCASE;
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        var list = new List<Sku>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Sku(
                r.GetInt64(0), r.GetInt64(1), r.GetString(2),
                NullableString(r, 3), NullableString(r, 4),
                NullableDouble(r, 5), NullableDouble(r, 6), NullableDouble(r, 7),
                NullableDouble(r, 8), NullableDouble(r, 9), NullableDouble(r, 10), NullableString(r, 11)));
        }

        return list;
    }

    /// <summary>
    /// Saves edited planning fields. A null value clears the field, so it falls back
    /// to the organisation default (lead time, service level) or to none.
    /// </summary>
    public void UpdatePlanningFields(Sku sku)
    {
        SkuValidation.ThrowIfInvalid(sku);
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE sku SET description = $desc, uom = $uom, lead_time_days = $lt, service_level = $sl,
                           moq = $moq, pack_size = $pack, on_hand = $oh, on_order = $oo
            WHERE id = $id AND org_id = $org;
            """;
        cmd.Parameters.AddWithValue("$desc", (object?)sku.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uom", (object?)sku.Uom ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lt", (object?)sku.LeadTimeDays ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sl", (object?)sku.ServiceLevel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$moq", (object?)sku.Moq ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pack", (object?)sku.PackSize ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$oh", (object?)sku.OnHand ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$oo", (object?)sku.OnOrder ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", sku.Id);
        cmd.Parameters.AddWithValue("$org", sku.OrgId);
        if (cmd.ExecuteNonQuery() == 0)
        {
            throw new RetroPlannerException($"SKU {sku.Code} no longer exists.");
        }
    }

    /// <summary>Forces a forecasting method for a SKU (an engine method name), or null to choose automatically.</summary>
    public void SetMethodOverride(long orgId, long skuId, string? method)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE sku SET method_override = $m WHERE id = $id AND org_id = $org;";
        cmd.Parameters.AddWithValue("$m", (object?)method ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", skuId);
        cmd.Parameters.AddWithValue("$org", orgId);
        if (cmd.ExecuteNonQuery() == 0)
        {
            throw new RetroPlannerException("That SKU no longer exists.");
        }
    }

    /// <summary>Monthly sales for one SKU, oldest first, as stored (returns netted, may be negative).</summary>
    public IReadOnlyList<(string Period, double Qty)> Sales(long orgId, long skuId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT period, qty FROM sales WHERE org_id = $org AND sku_id = $sku ORDER BY period;";
        cmd.Parameters.AddWithValue("$org", orgId);
        cmd.Parameters.AddWithValue("$sku", skuId);
        var list = new List<(string, double)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), r.GetDouble(1)));
        }

        return list;
    }

    private static string? NullableString(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static double? NullableDouble(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
}

/// <summary>Limits shared by the SKU import and the SKU edit screen.</summary>
public static class SkuValidation
{
    public const int MaxCodeLength = 64;
    public const int MaxTextLength = 200;
    public const double MaxLeadTimeDays = 730;

    public static void ThrowIfInvalid(Sku sku)
    {
        var problems = Problems(sku).ToList();
        if (problems.Count > 0)
        {
            throw new RetroPlannerException(string.Join("; ", problems));
        }
    }

    public static IEnumerable<string> Problems(Sku sku)
    {
        if (string.IsNullOrWhiteSpace(sku.Code))
        {
            yield return "SKU code is blank";
        }
        else if (sku.Code.Length > MaxCodeLength)
        {
            yield return $"SKU code is longer than {MaxCodeLength} characters";
        }

        if (sku.Description?.Length > MaxTextLength)
        {
            yield return $"description is longer than {MaxTextLength} characters";
        }

        if (sku.LeadTimeDays is < 0 or > MaxLeadTimeDays)
        {
            yield return $"lead time must be 0 to {MaxLeadTimeDays} days";
        }

        if (sku.ServiceLevel is < 0.5 or > 0.9999)
        {
            yield return "service level must be 50% to 99.99%";
        }

        if (sku.Moq is < 0)
        {
            yield return "MOQ cannot be negative";
        }

        if (sku.PackSize is < 0)
        {
            yield return "pack size cannot be negative";
        }

        if (sku.OnHand is < 0)
        {
            yield return "on hand cannot be negative";
        }

        if (sku.OnOrder is < 0)
        {
            yield return "on order cannot be negative";
        }
    }
}
