using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data.Import;

/// <summary>Lists past imports and their rejected rows, and undoes the latest import.</summary>
public sealed class ImportLog(Database db)
{
    /// <summary>Imports for an organisation, newest first, including undone ones.</summary>
    public IReadOnlyList<ImportBatch> List(long orgId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{Select} WHERE org_id = $org ORDER BY id DESC;";
        cmd.Parameters.AddWithValue("$org", orgId);
        return Read(cmd);
    }

    public ImportBatch Get(long batchId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"{Select} WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", batchId);
        return Read(cmd).SingleOrDefault() ?? throw new RetroPlannerException($"Import {batchId} no longer exists.");
    }

    public IReadOnlyList<RejectedRow> Rejects(long batchId)
    {
        using var c = db.Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT row_no, reason FROM import_reject WHERE batch_id = $id ORDER BY row_no;";
        cmd.Parameters.AddWithValue("$id", batchId);
        var list = new List<RejectedRow>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RejectedRow(r.GetInt32(0), r.GetString(1)));
        }

        return list;
    }

    /// <summary>The import that <see cref="Undo"/> would reverse, or null if there is none.</summary>
    public ImportBatch? LatestUndoable(long orgId) => List(orgId).FirstOrDefault(b => !b.IsUndone);

    /// <summary>
    /// Reverses an import: restores replaced values, removes added ones and deletes SKUs the
    /// import created. Only the latest import that is not already undone can be reversed, so
    /// later imports never sit on top of data that has gone.
    /// </summary>
    public void Undo(long orgId, long batchId)
    {
        using var c = db.Connect();
        using var tx = c.BeginTransaction();
        var latest = LatestUndoable(c, tx, orgId);
        if (latest is null || latest.Value.Id != batchId)
        {
            throw new RetroPlannerException(latest is null
                ? "There is no import to undo."
                : $"Only the latest import can be undone. Undo '{latest.Value.FileName}' first.");
        }

        if (latest.Value.Kind == ImportKind.Sales)
        {
            UndoSales(c, tx, orgId, batchId);
        }
        else
        {
            UndoSkus(c, tx, batchId);
        }

        Run(c, tx, "DELETE FROM sku WHERE created_batch_id = $batch;", batchId);
        using (var mark = c.CreateCommand())
        {
            mark.Transaction = tx;
            mark.CommandText = "UPDATE import_batch SET undone_at = $now WHERE id = $batch;";
            mark.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            mark.Parameters.AddWithValue("$batch", batchId);
            mark.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static void UndoSales(SqliteConnection c, SqliteTransaction tx, long orgId, long batchId)
    {
        // Months this import replaced get their old totals back; months it added are removed.
        using (var restore = c.CreateCommand())
        {
            restore.Transaction = tx;
            restore.CommandText = """
                UPDATE sales SET qty = h.old_qty, batch_id = h.old_batch_id
                FROM sales_history h
                WHERE h.batch_id = $batch AND sales.org_id = $org AND sales.sku_id = h.sku_id AND sales.period = h.period;
                """;
            restore.Parameters.AddWithValue("$batch", batchId);
            restore.Parameters.AddWithValue("$org", orgId);
            restore.ExecuteNonQuery();
        }

        Run(c, tx, "DELETE FROM sales WHERE batch_id = $batch;", batchId);
        Run(c, tx, "DELETE FROM sales_history WHERE batch_id = $batch;", batchId);
    }

    private static void UndoSkus(SqliteConnection c, SqliteTransaction tx, long batchId)
    {
        var restores = new List<(long SkuId, SkuSnapshot Old)>();
        using (var read = c.CreateCommand())
        {
            read.Transaction = tx;
            read.CommandText = "SELECT sku_id, old_values FROM sku_history WHERE batch_id = $batch;";
            read.Parameters.AddWithValue("$batch", batchId);
            using var r = read.ExecuteReader();
            while (r.Read())
            {
                restores.Add((r.GetInt64(0), JsonSerializer.Deserialize<SkuSnapshot>(r.GetString(1))!));
            }
        }

        using var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE sku SET description = $desc, uom = $uom, lead_time_days = $lt, service_level = $sl,
                           moq = $moq, pack_size = $pack, on_hand = $oh, on_order = $oo
            WHERE id = $id;
            """;
        foreach (var (skuId, old) in restores)
        {
            update.Parameters.Clear();
            update.Parameters.AddWithValue("$desc", (object?)old.Description ?? DBNull.Value);
            update.Parameters.AddWithValue("$uom", (object?)old.Uom ?? DBNull.Value);
            update.Parameters.AddWithValue("$lt", (object?)old.LeadTimeDays ?? DBNull.Value);
            update.Parameters.AddWithValue("$sl", (object?)old.ServiceLevel ?? DBNull.Value);
            update.Parameters.AddWithValue("$moq", (object?)old.Moq ?? DBNull.Value);
            update.Parameters.AddWithValue("$pack", (object?)old.PackSize ?? DBNull.Value);
            update.Parameters.AddWithValue("$oh", (object?)old.OnHand ?? DBNull.Value);
            update.Parameters.AddWithValue("$oo", (object?)old.OnOrder ?? DBNull.Value);
            update.Parameters.AddWithValue("$id", skuId);
            update.ExecuteNonQuery();
        }

        Run(c, tx, "DELETE FROM sku_history WHERE batch_id = $batch;", batchId);
    }

    private static (long Id, ImportKind Kind, string FileName)? LatestUndoable(SqliteConnection c, SqliteTransaction tx, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id, kind, file_name FROM import_batch WHERE org_id = $org AND undone_at IS NULL ORDER BY id DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$org", orgId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetString(1) == "sku" ? ImportKind.Sku : ImportKind.Sales, r.GetString(2)) : null;
    }

    private static void Run(SqliteConnection c, SqliteTransaction tx, string sql, long batchId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$batch", batchId);
        cmd.ExecuteNonQuery();
    }

    private const string Select = """
        SELECT id, org_id, kind, file_name, rows_in, inserted, updated, unchanged, rejected, created_at, undone_at
        FROM import_batch
        """;

    private static List<ImportBatch> Read(SqliteCommand cmd)
    {
        var list = new List<ImportBatch>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ImportBatch(
                r.GetInt64(0), r.GetInt64(1), r.GetString(2) == "sku" ? ImportKind.Sku : ImportKind.Sales, r.GetString(3),
                r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8),
                OrgRepository.ParseUtc(r.GetString(9)), r.IsDBNull(10) ? null : OrgRepository.ParseUtc(r.GetString(10))));
        }

        return list;
    }
}
