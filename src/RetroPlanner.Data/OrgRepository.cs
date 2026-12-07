using System.Globalization;
using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data;

/// <summary>Create, rename, list and delete organisations.</summary>
public sealed class OrgRepository(Database db)
{
    public const int MaxNameLength = 60;

    public IReadOnlyList<Org> List()
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{Select} ORDER BY name COLLATE NOCASE;";
        return Read(cmd);
    }

    public Org Get(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{Select} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return Read(cmd).SingleOrDefault() ?? throw new RetroPlannerException($"Organisation {id} no longer exists.");
    }

    public Org Create(string name)
    {
        string clean = CleanName(name);
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO org (name, created_at) VALUES ($name, $now) RETURNING id;";
        cmd.Parameters.AddWithValue("$name", clean);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        try
        {
            return Get(Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new RetroPlannerException($"An organisation called '{clean}' already exists.");
        }
    }

    public void Rename(long id, string name)
    {
        string clean = CleanName(name);
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE org SET name = $name WHERE id = $id;";
        cmd.Parameters.AddWithValue("$name", clean);
        cmd.Parameters.AddWithValue("$id", id);
        try
        {
            if (cmd.ExecuteNonQuery() == 0)
            {
                throw new RetroPlannerException($"Organisation {id} no longer exists.");
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            throw new RetroPlannerException($"An organisation called '{clean}' already exists.");
        }
    }

    /// <summary>Deletes the organisation and all of its SKUs, sales, import batches and history.</summary>
    public void Delete(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM org WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void UpdateSettings(long id, DateOrder dateOrder, double defaultLeadTimeDays, double defaultServiceLevel, double reviewPeriodMonths)
    {
        if (defaultLeadTimeDays is < 0 or > 730)
        {
            throw new RetroPlannerException("Default lead time must be between 0 and 730 days.");
        }

        if (defaultServiceLevel is < 0.5 or > 0.9999)
        {
            throw new RetroPlannerException("Default service level must be between 50% and 99.99%.");
        }

        if (reviewPeriodMonths is <= 0 or > 12)
        {
            throw new RetroPlannerException("Review period must be more than 0 and at most 12 months.");
        }

        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE org SET date_order = $order, default_lead_time_days = $lt,
                           default_service_level = $sl, review_period_months = $rp
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$order", dateOrder == DateOrder.DayFirst ? "DMY" : "MDY");
        cmd.Parameters.AddWithValue("$lt", defaultLeadTimeDays);
        cmd.Parameters.AddWithValue("$sl", defaultServiceLevel);
        cmd.Parameters.AddWithValue("$rp", reviewPeriodMonths);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>The organisation's own note, or an empty string when there is none.</summary>
    public string GetNote(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT note FROM org WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as string ?? throw new RetroPlannerException($"Organisation {id} no longer exists.");
    }

    /// <summary>
    /// Saves the organisation's note, for example its address and where goods ship from and
    /// to. Blank text clears it. It is sent to an AI service only with an AI request.
    /// </summary>
    public void SetNote(long id, string? text)
    {
        string clean = NoteRepository.Clean(text);
        if (clean.Length > NoteRepository.MaxLength)
        {
            throw new RetroPlannerException($"A note can be at most {NoteRepository.MaxLength} characters; this one has {clean.Length}.");
        }

        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE org SET note = $note WHERE id = $id;";
        cmd.Parameters.AddWithValue("$note", clean);
        cmd.Parameters.AddWithValue("$id", id);
        if (cmd.ExecuteNonQuery() == 0)
        {
            throw new RetroPlannerException($"Organisation {id} no longer exists.");
        }
    }

    public OrgStats Stats(long id)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              (SELECT COUNT(*) FROM sku WHERE org_id = $id),
              (SELECT COUNT(*) FROM sales WHERE org_id = $id),
              (SELECT MIN(period) FROM sales WHERE org_id = $id),
              (SELECT MAX(period) FROM sales WHERE org_id = $id),
              (SELECT COUNT(*) FROM import_batch WHERE org_id = $id AND undone_at IS NULL),
              (SELECT MAX(created_at) FROM import_batch WHERE org_id = $id AND undone_at IS NULL);
            """;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        r.Read();
        return new OrgStats(
            r.GetInt32(0),
            r.GetInt32(1),
            r.IsDBNull(2) ? null : r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3),
            r.GetInt32(4),
            r.IsDBNull(5) ? null : ParseUtc(r.GetString(5)));
    }

    internal static DateTime ParseUtc(string text) =>
        DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static string CleanName(string name)
    {
        string clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0)
        {
            throw new RetroPlannerException("Please enter a name.");
        }

        if (clean.Length > MaxNameLength)
        {
            throw new RetroPlannerException($"Names can be up to {MaxNameLength} characters.");
        }

        return clean;
    }

    private const string Select = """
        SELECT id, name, created_at, date_order, default_lead_time_days, default_service_level, review_period_months
        FROM org
        """;

    private static List<Org> Read(SqliteCommand cmd)
    {
        var list = new List<Org>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new Org(
                r.GetInt64(0),
                r.GetString(1),
                ParseUtc(r.GetString(2)),
                r.GetString(3) == "MDY" ? DateOrder.MonthFirst : DateOrder.DayFirst,
                r.GetDouble(4),
                r.GetDouble(5),
                r.GetDouble(6)));
        }

        return list;
    }
}
