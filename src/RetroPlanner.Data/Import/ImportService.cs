using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace RetroPlanner.Data.Import;

/// <summary>What to import: a file already read, how its columns map, and the import options.</summary>
public sealed record ImportRequest(
    Org Org,
    ImportKind Kind,
    RawTable Table,
    ColumnMapping Mapping,
    bool CreateUnknownSkus = false);

/// <summary>
/// What an import would do, worked out without changing anything. Commit it with
/// <see cref="ImportService.Commit"/>; if another import or undo happened in between,
/// the commit is refused and the preview must be run again.
/// </summary>
public sealed class ImportPreview
{
    internal ImportPreview(ImportRequest request, string stateToken, Plan plan)
    {
        Request = request;
        StateToken = stateToken;
        RowsIn = plan.RowsIn;
        Inserted = plan.Inserted;
        Updated = plan.Updated;
        Unchanged = plan.Unchanged;
        NewSkus = plan.NewSkuCodes.Count;
        HeldBackMonths = plan.HeldBackMonths;
        NotesSaved = plan.NoteChanges.Count;
        Rejected = plan.Rejects;
        Warnings = plan.Warnings;
        Notes = [.. request.Table.Notes, .. plan.Notes];
    }

    public ImportRequest Request { get; }

    public ImportKind Kind => Request.Kind;

    public string FileName => Request.Table.FileName;

    /// <summary>Data rows in the file (the header row is not counted).</summary>
    public int RowsIn { get; }

    /// <summary>SKUs (SKU import) or SKU-months (sales import) that would be added.</summary>
    public int Inserted { get; }

    /// <summary>SKUs or SKU-months whose stored values would be replaced.</summary>
    public int Updated { get; }

    public int Unchanged { get; }

    /// <summary>SKUs a sales import would create because "create unknown SKUs" is on.</summary>
    public int NewSkus { get; }

    /// <summary>SKU-months not imported because one of their rows was rejected.</summary>
    public int HeldBackMonths { get; }

    public IReadOnlyList<RejectedRow> Rejected { get; }

    public IReadOnlyList<string> Warnings { get; }

    /// <summary>How the file was read: separator, worksheet, date order.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Notes from the file's Notes column that would be added or replaced. Undo keeps them.</summary>
    public int NotesSaved { get; }

    public bool HasChanges => Inserted + Updated + NewSkus + NotesSaved > 0;

    internal string StateToken { get; }
}

/// <summary>Everything one import would change. Built the same way for the preview and the commit.</summary>
internal sealed class Plan
{
    public int RowsIn;
    public int Inserted;
    public int Updated;
    public int Unchanged;
    public int HeldBackMonths;
    public List<RejectedRow> Rejects = [];
    public List<string> Warnings = [];
    public List<string> Notes = [];
    public List<string> NewSkuCodes = [];

    // Notes column: period '' for a SKU note.
    public List<NoteChange> NoteChanges = [];

    // SKU import
    public List<Sku> SkuInserts = [];
    public List<(Sku Old, Sku New)> SkuUpdates = [];

    // Sales import: SkuId is null for a SKU this import creates (looked up by code).
    public List<SalesChange> SalesChanges = [];
}

internal sealed record NoteChange(string Code, string Period, string Text);

internal sealed record SalesChange(long? SkuId, string Code, string Period, double Qty, double? OldQty, long? OldBatchId);

/// <summary>Previews and commits SKU master and sales imports, all in one transaction per import.</summary>
public sealed class ImportService(Database db)
{
    private const double Tolerance = 1e-9;

    public ImportPreview Preview(ImportRequest request, DateOnly? today = null)
    {
        using var c = db.Connect();
        using var tx = c.BeginTransaction(deferred: true);
        var plan = BuildPlan(c, tx, request, today ?? DateOnly.FromDateTime(DateTime.Today));
        string token = StateToken(c, tx, request.Org.Id);
        tx.Rollback();
        return new ImportPreview(request, token, plan);
    }

    /// <summary>Applies a preview. Returns the import batch, which can be undone from the import log.</summary>
    public ImportBatch Commit(ImportPreview preview, DateOnly? today = null)
    {
        var request = preview.Request;
        using var c = db.Connect();
        using var tx = c.BeginTransaction();
        if (StateToken(c, tx, request.Org.Id) != preview.StateToken)
        {
            throw new RetroPlannerException(
                "The data changed after this preview was made (another import or undo). Run the preview again.");
        }

        var plan = BuildPlan(c, tx, request, today ?? DateOnly.FromDateTime(DateTime.Today));
        if (plan.Inserted + plan.Updated + plan.NewSkuCodes.Count + plan.NoteChanges.Count == 0)
        {
            throw new RetroPlannerException("Nothing to import: every row is unchanged or rejected.");
        }

        long batchId = InsertBatch(c, tx, request, plan);
        if (request.Kind == ImportKind.Sku)
        {
            WriteSkus(c, tx, batchId, plan);
        }
        else
        {
            WriteSales(c, tx, request.Org.Id, batchId, plan);
        }

        foreach (var note in plan.NoteChanges)
        {
            NoteRepository.Set(c, tx, request.Org.Id, note.Code, note.Period, note.Text);
        }

        WriteRejects(c, tx, batchId, plan.Rejects);
        tx.Commit();
        return new ImportLog(db).Get(batchId);
    }

    /// <summary>Changes whenever an import is committed or undone for the organisation.</summary>
    private static string StateToken(SqliteConnection c, SqliteTransaction tx, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COALESCE(MAX(id), 0) || ':' || COUNT(undone_at) FROM import_batch WHERE org_id = $org;";
        cmd.Parameters.AddWithValue("$org", orgId);
        return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static Plan BuildPlan(SqliteConnection c, SqliteTransaction tx, ImportRequest request, DateOnly today)
    {
        var fields = ImportFields.For(request.Kind);
        var problems = ColumnMapper.Validate(request.Mapping, fields, request.Table.ColumnCount);
        if (problems.Count > 0)
        {
            throw new RetroPlannerException(string.Join(" ", problems));
        }

        var rows = request.Table.Rows.Skip(request.Mapping.FirstRowIsHeader ? 1 : 0).ToList();
        if (rows.Count == 0)
        {
            throw new RetroPlannerException($"{request.Table.FileName} has no data rows.");
        }

        var existing = SkuRepository.List(c, tx, request.Org.Id).ToDictionary(s => s.Code, StringComparer.Ordinal);
        var plan = new Plan { RowsIn = rows.Count };
        var notes = request.Mapping.ColumnOf(ImportFields.Notes) is null ? null : NoteRepository.All(c, tx, request.Org.Id);
        if (request.Kind == ImportKind.Sku)
        {
            PlanSkus(request, rows, existing, notes, plan);
        }
        else
        {
            PlanSales(c, tx, request, rows, existing, notes, plan, today);
        }

        if (plan.NoteChanges.Count > 0)
        {
            plan.Warnings.Add($"{plan.NoteChanges.Count} note(s) from the Notes column will be saved. A note in the file replaces the stored one; a blank cell keeps it. Undoing this import keeps the notes.");
        }

        return plan;
    }

    // ---------------------------------------------------------------- SKU master

    private static void PlanSkus(
        ImportRequest request, List<RawRow> rows, Dictionary<string, Sku> existing,
        Dictionary<(string Code, string Period), string>? notes, Plan plan)
    {
        var map = request.Mapping;
        int codeCol = map.ColumnOf(ImportFields.SkuCode)!.Value;

        var rowsByCode = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            string code = NumberParser.Text(row.Cell(codeCol));
            if (code.Length > 0)
            {
                if (!rowsByCode.TryGetValue(code, out var list))
                {
                    rowsByCode[code] = list = [];
                }

                list.Add(row.Number);
            }
        }

        foreach (var row in rows)
        {
            string code = NumberParser.Text(row.Cell(codeCol));
            if (code.Length == 0)
            {
                plan.Rejects.Add(new(row.Number, "SKU is blank"));
                continue;
            }

            if (code.Length > SkuValidation.MaxCodeLength)
            {
                plan.Rejects.Add(new(row.Number, $"SKU code is longer than {SkuValidation.MaxCodeLength} characters"));
                continue;
            }

            if (rowsByCode[code].Count > 1)
            {
                plan.Rejects.Add(new(row.Number, $"SKU {code} appears more than once (rows {string.Join(", ", rowsByCode[code])}); keep one row"));
                continue;
            }

            existing.TryGetValue(code, out var old);
            var current = old ?? new Sku(0, request.Org.Id, code, null, null, null, null, null, null, null, null);
            var reasons = new List<string>();
            var merged = current with
            {
                Description = Text(row, map, ImportFields.Description, current.Description, reasons),
                Uom = Text(row, map, ImportFields.Uom, current.Uom, reasons),
                LeadTimeDays = Number(row, map, ImportFields.LeadTime, current.LeadTimeDays, "lead time", 0, SkuValidation.MaxLeadTimeDays, reasons),
                ServiceLevel = ServiceLevel(row, map, current.ServiceLevel, reasons),
                Moq = Number(row, map, ImportFields.Moq, current.Moq, "MOQ", 0, double.MaxValue, reasons),
                PackSize = Number(row, map, ImportFields.PackSize, current.PackSize, "pack size", 0, double.MaxValue, reasons),
                OnHand = Number(row, map, ImportFields.OnHand, current.OnHand, "on hand", 0, double.MaxValue, reasons),
                OnOrder = Number(row, map, ImportFields.OnOrder, current.OnOrder, "on order", 0, double.MaxValue, reasons),
            };
            string? note = NoteText(row, map, reasons);

            if (reasons.Count > 0)
            {
                plan.Rejects.Add(new(row.Number, string.Join("; ", reasons)));
                continue;
            }

            if (note is not null)
            {
                AddNote(plan, notes!, code, NoteRepository.SkuLevel, note);
            }

            if (old is null)
            {
                plan.SkuInserts.Add(merged);
                plan.Inserted++;
            }
            else if (merged == old)
            {
                plan.Unchanged++;
            }
            else
            {
                plan.SkuUpdates.Add((old, merged));
                plan.Updated++;
            }
        }

        if (plan.Updated > 0)
        {
            plan.Warnings.Add($"{plan.Updated} existing SKU(s) will have their values replaced by this file. Blank cells keep the stored value.");
        }
    }

    private static string? Text(RawRow row, ColumnMapping map, string key, string? current, List<string> reasons)
    {
        if (map.ColumnOf(key) is not int col || NumberParser.IsBlank(row.Cell(col)))
        {
            return current;
        }

        string text = NumberParser.Text(row.Cell(col));
        if (text.Length > SkuValidation.MaxTextLength)
        {
            reasons.Add($"{key} is longer than {SkuValidation.MaxTextLength} characters");
            return current;
        }

        return text;
    }

    /// <summary>The row's note, or null when there is no Notes column or the cell is blank.</summary>
    private static string? NoteText(RawRow row, ColumnMapping map, List<string> reasons)
    {
        if (map.ColumnOf(ImportFields.Notes) is not int col || NumberParser.IsBlank(row.Cell(col)))
        {
            return null;
        }

        string text = NoteRepository.Clean(NumberParser.Text(row.Cell(col)));
        if (text.Length > NoteRepository.MaxLength)
        {
            reasons.Add($"note is longer than {NoteRepository.MaxLength} characters");
            return null;
        }

        return text.Length == 0 ? null : text;
    }

    private static void AddNote(Plan plan, Dictionary<(string Code, string Period), string> stored, string code, string period, string text)
    {
        if (!stored.TryGetValue((code, period), out var old) || !string.Equals(old, text, StringComparison.Ordinal))
        {
            plan.NoteChanges.Add(new(code, period, text));
        }
    }

    private static double? Number(RawRow row, ColumnMapping map, string key, double? current, string label, double min, double max, List<string> reasons)
    {
        if (map.ColumnOf(key) is not int col || NumberParser.IsBlank(row.Cell(col)))
        {
            return current;
        }

        if (!NumberParser.TryParse(row.Cell(col), out double value))
        {
            reasons.Add($"{label} '{NumberParser.Text(row.Cell(col))}' is not a number");
            return current;
        }

        if (value < min || value > max)
        {
            reasons.Add(max == double.MaxValue
                ? $"{label} cannot be negative"
                : $"{label} must be {min:0} to {max:0}");
            return current;
        }

        return value;
    }

    private static double? ServiceLevel(RawRow row, ColumnMapping map, double? current, List<string> reasons)
    {
        if (map.ColumnOf(ImportFields.ServiceLevel) is not int col || NumberParser.IsBlank(row.Cell(col)))
        {
            return current;
        }

        if (!ServiceLevelParser.TryParse(row.Cell(col), out double value, out string? problem))
        {
            reasons.Add(problem!);
            return current;
        }

        return value;
    }

    private static void WriteSkus(SqliteConnection c, SqliteTransaction tx, long batchId, Plan plan)
    {
        using var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO sku (org_id, sku_code, description, uom, lead_time_days, service_level, moq, pack_size, on_hand, on_order, created_batch_id)
            VALUES ($org, $code, $desc, $uom, $lt, $sl, $moq, $pack, $oh, $oo, $batch);
            """;
        var p = AddSkuParameters(insert);
        insert.Parameters.AddWithValue("$batch", batchId);
        foreach (var s in plan.SkuInserts)
        {
            SetSku(p, s);
            insert.ExecuteNonQuery();
        }

        using var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE sku SET description = $desc, uom = $uom, lead_time_days = $lt, service_level = $sl,
                           moq = $moq, pack_size = $pack, on_hand = $oh, on_order = $oo
            WHERE org_id = $org AND sku_code = $code;
            """;
        var u = AddSkuParameters(update);

        using var history = c.CreateCommand();
        history.Transaction = tx;
        history.CommandText = "INSERT INTO sku_history (batch_id, sku_id, old_values) VALUES ($batch, $sku, $old);";
        var hBatch = history.Parameters.AddWithValue("$batch", batchId);
        var hSku = history.Parameters.Add("$sku", SqliteType.Integer);
        var hOld = history.Parameters.Add("$old", SqliteType.Text);

        foreach (var (old, @new) in plan.SkuUpdates)
        {
            hSku.Value = old.Id;
            hOld.Value = JsonSerializer.Serialize(SkuSnapshot.Of(old));
            history.ExecuteNonQuery();
            SetSku(u, @new);
            update.ExecuteNonQuery();
        }
    }

    private static Dictionary<string, SqliteParameter> AddSkuParameters(SqliteCommand cmd)
    {
        var p = new Dictionary<string, SqliteParameter>();
        foreach (string name in new[] { "$org", "$code", "$desc", "$uom", "$lt", "$sl", "$moq", "$pack", "$oh", "$oo" })
        {
            p[name] = cmd.Parameters.Add(name, SqliteType.Text);
        }

        return p;
    }

    private static void SetSku(Dictionary<string, SqliteParameter> p, Sku s)
    {
        p["$org"].Value = s.OrgId;
        p["$code"].Value = s.Code;
        p["$desc"].Value = (object?)s.Description ?? DBNull.Value;
        p["$uom"].Value = (object?)s.Uom ?? DBNull.Value;
        p["$lt"].Value = (object?)s.LeadTimeDays ?? DBNull.Value;
        p["$sl"].Value = (object?)s.ServiceLevel ?? DBNull.Value;
        p["$moq"].Value = (object?)s.Moq ?? DBNull.Value;
        p["$pack"].Value = (object?)s.PackSize ?? DBNull.Value;
        p["$oh"].Value = (object?)s.OnHand ?? DBNull.Value;
        p["$oo"].Value = (object?)s.OnOrder ?? DBNull.Value;
    }

    // ---------------------------------------------------------------- Sales

    private static void PlanSales(
        SqliteConnection c, SqliteTransaction tx, ImportRequest request, List<RawRow> rows,
        Dictionary<string, Sku> existing, Dictionary<(string Code, string Period), string>? notes, Plan plan, DateOnly today)
    {
        var map = request.Mapping;
        int codeCol = map.ColumnOf(ImportFields.SkuCode)!.Value;
        int dateCol = map.ColumnOf(ImportFields.Date)!.Value;
        int qtyCol = map.ColumnOf(ImportFields.Quantity)!.Value;

        var decision = DateParser.DecideOrder(rows.Select(r => r.Cell(dateCol)), request.Org.DateOrder);
        plan.Notes.Add(decision.Explanation);
        if (decision.Conflict)
        {
            plan.Warnings.Add(decision.Explanation);
        }

        var totals = new Dictionary<(string Code, string Period), double>();
        var monthNotes = new Dictionary<(string Code, string Period), List<string>>();
        var heldBack = new HashSet<(string, string)>();
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        DateOnly? firstDate = null;
        DateOnly? lastDate = null;
        bool anyFullDate = false;

        foreach (var row in rows)
        {
            string code = NumberParser.Text(row.Cell(codeCol));
            object? dateCell = row.Cell(dateCol);
            object? qtyCell = row.Cell(qtyCol);
            var reasons = new List<string>();

            if (code.Length == 0)
            {
                reasons.Add("SKU is blank");
            }
            else if (code.Length > SkuValidation.MaxCodeLength)
            {
                reasons.Add($"SKU code is longer than {SkuValidation.MaxCodeLength} characters");
            }

            bool dateOk = DateParser.TryParse(dateCell, decision.Order, out DateOnly date);
            if (!dateOk)
            {
                reasons.Add(NumberParser.IsBlank(dateCell)
                    ? "date is blank"
                    : $"date '{NumberParser.Text(dateCell)}' is not a recognised date (years {DateParser.MinYear}-{DateParser.MaxYear})");
            }

            double qty = 0;
            if (NumberParser.IsBlank(qtyCell))
            {
                reasons.Add("quantity is blank");
            }
            else if (!NumberParser.TryParse(qtyCell, out qty))
            {
                reasons.Add($"quantity '{NumberParser.Text(qtyCell)}' is not a number");
            }

            string? note = NoteText(row, map, reasons);
            if (reasons.Count == 0 && !existing.ContainsKey(code) && !request.CreateUnknownSkus)
            {
                unknown.Add(code);
                reasons.Add($"SKU {code} is not in the SKU master");
            }

            if (reasons.Count > 0)
            {
                plan.Rejects.Add(new(row.Number, string.Join("; ", reasons)));
                if (dateOk && code.Length > 0)
                {
                    heldBack.Add((code, Period.Of(date)));
                }

                continue;
            }

            var key = (code, Period.Of(date));
            totals[key] = totals.GetValueOrDefault(key) + qty;
            if (note is not null)
            {
                if (!monthNotes.TryGetValue(key, out var texts))
                {
                    monthNotes[key] = texts = [];
                }

                if (!texts.Contains(note, StringComparer.Ordinal))
                {
                    texts.Add(note);
                }
            }
            if (!DateParser.IsPeriodOnly(dateCell))
            {
                anyFullDate = true;
                firstDate = firstDate is null || date < firstDate ? date : firstDate;
                lastDate = lastDate is null || date > lastDate ? date : lastDate;
            }
        }

        foreach (var key in heldBack.Where(totals.ContainsKey))
        {
            totals.Remove(key);
            plan.HeldBackMonths++;
        }

        plan.NewSkuCodes = totals.Keys.Select(k => k.Code).Where(code => !existing.ContainsKey(code))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        var stored = StoredSales(c, tx, request.Org.Id);
        int negative = 0;
        foreach (var ((code, period), qty) in totals.OrderBy(kv => kv.Key.Code, StringComparer.Ordinal).ThenBy(kv => kv.Key.Period, StringComparer.Ordinal))
        {
            if (qty < 0)
            {
                negative++;
            }

            long? skuId = existing.TryGetValue(code, out var sku) ? sku.Id : null;
            if (skuId is long id && stored.TryGetValue((id, period), out var old))
            {
                if (Math.Abs(old.Qty - qty) <= Tolerance * Math.Max(1, Math.Abs(old.Qty)))
                {
                    plan.Unchanged++;
                    continue;
                }

                plan.SalesChanges.Add(new(id, code, period, qty, old.Qty, old.BatchId));
                plan.Updated++;
            }
            else
            {
                plan.SalesChanges.Add(new(skuId, code, period, qty, null, null));
                plan.Inserted++;
            }
        }

        foreach (var (key, texts) in monthNotes.Where(kv => totals.ContainsKey(kv.Key))
                     .OrderBy(kv => kv.Key.Code, StringComparer.Ordinal).ThenBy(kv => kv.Key.Period, StringComparer.Ordinal))
        {
            string text = string.Join("\n", texts);
            if (text.Length > NoteRepository.MaxLength)
            {
                plan.Warnings.Add($"The notes for {key.Code} {Period.Label(key.Period)} add up to more than {NoteRepository.MaxLength} characters and were cut short.");
                text = text[..NoteRepository.MaxLength];
            }

            AddNote(plan, notes!, key.Code, key.Period, text);
        }

        AddSalesWarnings(plan, totals, existing, stored, unknown, negative, anyFullDate, firstDate, lastDate, today, request.CreateUnknownSkus);
    }

    private static void AddSalesWarnings(
        Plan plan, Dictionary<(string Code, string Period), double> totals, Dictionary<string, Sku> existing,
        Dictionary<(long SkuId, string Period), (double Qty, long? BatchId)> stored, SortedSet<string> unknown,
        int negative, bool anyFullDate, DateOnly? firstDate, DateOnly? lastDate, DateOnly today, bool createUnknown)
    {
        var inv = CultureInfo.InvariantCulture;
        if (plan.Updated > 0)
        {
            plan.Warnings.Add($"{plan.Updated} month total(s) already stored will be replaced by this file's totals for the same SKU and month.");
        }

        if (unknown.Count > 0)
        {
            string sample = string.Join(", ", unknown.Take(5)) + (unknown.Count > 5 ? ", ..." : string.Empty);
            plan.Warnings.Add($"{unknown.Count} SKU(s) are not in the SKU master ({sample}). Import the SKU master first, or tick 'Create unknown SKUs'.");
        }

        if (createUnknown && plan.NewSkuCodes.Count > 0)
        {
            plan.Warnings.Add($"{plan.NewSkuCodes.Count} new SKU(s) will be created with organisation defaults.");
        }

        if (plan.HeldBackMonths > 0)
        {
            plan.Warnings.Add($"{plan.HeldBackMonths} SKU-month(s) were held back because one of their rows was rejected; importing part of a month would understate it.");
        }

        if (anyFullDate && firstDate is DateOnly first && first.Day != 1)
        {
            plan.Warnings.Add($"The file starts on {first.ToString("d MMM yyyy", inv)}, so {Period.Label(Period.Of(first))} may be incomplete.");
        }

        string currentPeriod = Period.Of(today);
        if (anyFullDate && lastDate is DateOnly last && last.Day != DateTime.DaysInMonth(last.Year, last.Month)
            && string.CompareOrdinal(Period.Of(last), currentPeriod) < 0)
        {
            plan.Warnings.Add($"The file ends on {last.ToString("d MMM yyyy", inv)}, so {Period.Label(Period.Of(last))} may be incomplete.");
        }

        int open = totals.Keys.Select(k => k.Period).Distinct().Count(p => string.CompareOrdinal(p, currentPeriod) >= 0);
        if (open > 0)
        {
            plan.Warnings.Add($"The file includes {Period.Label(currentPeriod)} or later, which has not finished. Forecasts use closed months only.");
        }

        if (negative > 0)
        {
            plan.Warnings.Add($"{negative} SKU-month total(s) are negative (returns larger than sales). They are stored as-is and counted as zero when forecasting.");
        }

        var inFile = totals.Keys.Select(k => k.Code).ToHashSet(StringComparer.Ordinal);
        var withSales = stored.Keys.Select(k => k.SkuId).ToHashSet();
        int missing = existing.Values.Count(s => withSales.Contains(s.Id) && !inFile.Contains(s.Code));
        if (missing > 0 && totals.Count > 0)
        {
            plan.Warnings.Add($"{missing} SKU(s) with stored sales are not in this file. Their stored history is kept unchanged.");
        }
    }

    private static Dictionary<(long SkuId, string Period), (double Qty, long? BatchId)> StoredSales(SqliteConnection c, SqliteTransaction tx, long orgId)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT sku_id, period, qty, batch_id FROM sales WHERE org_id = $org;";
        cmd.Parameters.AddWithValue("$org", orgId);
        var map = new Dictionary<(long, string), (double, long?)>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[(r.GetInt64(0), r.GetString(1))] = (r.GetDouble(2), r.IsDBNull(3) ? null : r.GetInt64(3));
        }

        return map;
    }

    private static void WriteSales(SqliteConnection c, SqliteTransaction tx, long orgId, long batchId, Plan plan)
    {
        var newIds = new Dictionary<string, long>(StringComparer.Ordinal);
        if (plan.NewSkuCodes.Count > 0)
        {
            using var create = c.CreateCommand();
            create.Transaction = tx;
            create.CommandText = "INSERT INTO sku (org_id, sku_code, created_batch_id) VALUES ($org, $code, $batch) RETURNING id;";
            create.Parameters.AddWithValue("$org", orgId);
            create.Parameters.AddWithValue("$batch", batchId);
            var code = create.Parameters.Add("$code", SqliteType.Text);
            foreach (string sku in plan.NewSkuCodes)
            {
                code.Value = sku;
                newIds[sku] = Convert.ToInt64(create.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        using var upsert = c.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText = """
            INSERT INTO sales (org_id, sku_id, period, qty, batch_id) VALUES ($org, $sku, $period, $qty, $batch)
            ON CONFLICT (org_id, sku_id, period) DO UPDATE SET qty = excluded.qty, batch_id = excluded.batch_id;
            """;
        upsert.Parameters.AddWithValue("$org", orgId);
        upsert.Parameters.AddWithValue("$batch", batchId);
        var uSku = upsert.Parameters.Add("$sku", SqliteType.Integer);
        var uPeriod = upsert.Parameters.Add("$period", SqliteType.Text);
        var uQty = upsert.Parameters.Add("$qty", SqliteType.Real);

        using var history = c.CreateCommand();
        history.Transaction = tx;
        history.CommandText = """
            INSERT INTO sales_history (batch_id, sku_id, period, old_qty, old_batch_id)
            VALUES ($batch, $sku, $period, $old, $oldBatch);
            """;
        history.Parameters.AddWithValue("$batch", batchId);
        var hSku = history.Parameters.Add("$sku", SqliteType.Integer);
        var hPeriod = history.Parameters.Add("$period", SqliteType.Text);
        var hOld = history.Parameters.Add("$old", SqliteType.Real);
        var hOldBatch = history.Parameters.Add("$oldBatch", SqliteType.Integer);

        foreach (var change in plan.SalesChanges)
        {
            long skuId = change.SkuId ?? newIds[change.Code];
            if (change.OldQty is double oldQty)
            {
                hSku.Value = skuId;
                hPeriod.Value = change.Period;
                hOld.Value = oldQty;
                hOldBatch.Value = (object?)change.OldBatchId ?? DBNull.Value;
                history.ExecuteNonQuery();
            }

            uSku.Value = skuId;
            uPeriod.Value = change.Period;
            uQty.Value = change.Qty;
            upsert.ExecuteNonQuery();
        }
    }

    // ---------------------------------------------------------------- Batch rows

    private static long InsertBatch(SqliteConnection c, SqliteTransaction tx, ImportRequest request, Plan plan)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO import_batch (org_id, kind, file_name, rows_in, inserted, updated, unchanged, rejected, created_at)
            VALUES ($org, $kind, $file, $rows, $ins, $upd, $same, $rej, $now) RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$org", request.Org.Id);
        cmd.Parameters.AddWithValue("$kind", request.Kind == ImportKind.Sku ? "sku" : "sales");
        cmd.Parameters.AddWithValue("$file", request.Table.FileName);
        cmd.Parameters.AddWithValue("$rows", plan.RowsIn);
        cmd.Parameters.AddWithValue("$ins", plan.Inserted);
        cmd.Parameters.AddWithValue("$upd", plan.Updated);
        cmd.Parameters.AddWithValue("$same", plan.Unchanged);
        cmd.Parameters.AddWithValue("$rej", plan.Rejects.Count);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void WriteRejects(SqliteConnection c, SqliteTransaction tx, long batchId, List<RejectedRow> rejects)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO import_reject (batch_id, row_no, reason) VALUES ($batch, $row, $reason);";
        cmd.Parameters.AddWithValue("$batch", batchId);
        var row = cmd.Parameters.Add("$row", SqliteType.Integer);
        var reason = cmd.Parameters.Add("$reason", SqliteType.Text);
        foreach (var r in rejects)
        {
            row.Value = r.RowNumber;
            reason.Value = r.Reason;
            cmd.ExecuteNonQuery();
        }
    }
}

/// <summary>A SKU's values before an import changed them, kept as JSON in sku_history.</summary>
internal sealed record SkuSnapshot(
    string? Description, string? Uom, double? LeadTimeDays, double? ServiceLevel,
    double? Moq, double? PackSize, double? OnHand, double? OnOrder)
{
    public static SkuSnapshot Of(Sku s) => new(s.Description, s.Uom, s.LeadTimeDays, s.ServiceLevel, s.Moq, s.PackSize, s.OnHand, s.OnOrder);
}
