namespace RetroPlanner.Data;

/// <summary>
/// One row of the Sales view: a SKU-month with its stored total and note. Qty is null for
/// a month that has a note but no sales, such as a future month or one whose sales were undone.
/// </summary>
public sealed record SalesMonth(string SkuCode, string? Description, string Period, double? Qty, string? Note);

/// <summary>Monthly sales totals with their notes, for the Sales view.</summary>
public sealed class SalesRepository(Database db)
{
    /// <summary>Every stored SKU-month and every month note, by SKU code then month.</summary>
    public IReadOnlyList<SalesMonth> List(long orgId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT k.sku_code, k.description, s.period, s.qty, n.text
            FROM sales s
            JOIN sku k ON k.id = s.sku_id
            LEFT JOIN note n ON n.org_id = s.org_id AND n.sku_code = k.sku_code AND n.period = s.period
            WHERE s.org_id = $org
            UNION ALL
            SELECT n.sku_code, k.description, n.period, NULL, n.text
            FROM note n
            LEFT JOIN sku k ON k.org_id = n.org_id AND k.sku_code = n.sku_code
            WHERE n.org_id = $org AND n.period <> ''
              AND NOT EXISTS (SELECT 1 FROM sales s WHERE s.org_id = n.org_id AND s.sku_id = k.id AND s.period = n.period)
            ORDER BY 1 COLLATE NOCASE, 3;
            """;
        cmd.Parameters.AddWithValue("$org", orgId);
        var list = new List<SalesMonth>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new SalesMonth(
                r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetDouble(3), r.IsDBNull(4) ? null : r.GetString(4)));
        }

        return list;
    }

    /// <summary>Reads a month typed as 2026-12, 12/2026, Dec 2026 or December 2026.</summary>
    public static bool TryParseMonth(string? text, out string period)
    {
        period = string.Empty;
        string t = (text ?? string.Empty).Trim();
        string[] formats = ["yyyy-MM", "yyyy-M", "MM/yyyy", "M/yyyy", "MMM yyyy", "MMMM yyyy", "MMM-yyyy", "MMM-yy", "MMM yy"];
        if (DateTime.TryParseExact(t, formats, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var d) && d.Year is >= 1900 and <= 2200)
        {
            period = Period.Of(d.Year, d.Month);
            return true;
        }

        return false;
    }
}
