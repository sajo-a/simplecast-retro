using System.Text;

namespace RetroPlanner.Data.Import;

/// <summary>A field an import needs, with the header names it is recognised by.</summary>
public sealed record ImportField(string Key, string Label, bool Required, IReadOnlyList<string> Synonyms);

public static class ImportFields
{
    public const string SkuCode = "sku";
    public const string Date = "date";
    public const string Quantity = "qty";
    public const string Description = "description";
    public const string Uom = "uom";
    public const string LeadTime = "lead_time_days";
    public const string ServiceLevel = "service_level";
    public const string Moq = "moq";
    public const string PackSize = "pack_size";
    public const string OnHand = "on_hand";
    public const string OnOrder = "on_order";
    public const string Notes = "notes";

    private static readonly string[] NoteSynonyms =
        ["notes", "note", "remarks", "remark", "comment", "comments", "narration", "memo", "planner notes"];

    private static readonly string[] SkuSynonyms =
    [
        "sku", "sku code", "sku no", "sku id", "item", "item code", "item no", "item number", "item id",
        "product", "product code", "product id", "part", "part no", "part number", "material", "material code",
        "stock item", "name of item", "article", "article no",
    ];

    public static IReadOnlyList<ImportField> Sales { get; } =
    [
        new(SkuCode, "SKU", true, SkuSynonyms),
        new(Date, "Date", true,
        [
            "date", "sale date", "sales date", "invoice date", "inv date", "bill date", "txn date", "transaction date",
            "order date", "voucher date", "doc date", "document date", "posting date", "period", "month",
        ]),
        new(Quantity, "Quantity", true,
        [
            "qty", "quantity", "qty ord", "qty ordered", "qty sold", "quantity sold", "sold qty", "sales qty",
            "sales quantity", "units", "units sold", "billed qty", "actual qty", "actual quantity", "net qty", "demand",
        ]),
        new(Notes, "Notes", false, NoteSynonyms),
    ];

    public static IReadOnlyList<ImportField> Sku { get; } =
    [
        new(SkuCode, "SKU", true, SkuSynonyms),
        new(Description, "Description", false,
            ["description", "desc", "item description", "product description", "product name", "item name", "name"]),
        new(Uom, "UOM", false, ["uom", "unit", "units", "unit of measure", "units of measure", "base unit"]),
        new(LeadTime, "Lead time (days)", false,
            ["lead time", "lead time days", "lead time (days)", "leadtime", "lt", "lt days", "lead days", "supplier lead time"]),
        new(ServiceLevel, "Service level", false,
            ["service level", "target service level", "service level target", "sla", "expected sla", "csl", "service"]),
        new(Moq, "MOQ", false, ["moq", "min order qty", "minimum order qty", "minimum order quantity", "min qty"]),
        new(PackSize, "Pack size", false,
            ["pack", "pack size", "pack qty", "case qty", "case pack", "case size", "order multiple", "multiple"]),
        new(OnHand, "On hand", false,
            ["on hand", "onhand", "qty on hand", "stock", "stock on hand", "soh", "closing stock", "closing qty", "current stock"]),
        new(OnOrder, "On order", false, ["on order", "onorder", "qty on order", "open po", "open po qty", "po qty", "in transit"]),
        new(Notes, "Notes", false, NoteSynonyms),
    ];

    public static IReadOnlyList<ImportField> For(ImportKind kind) => kind == ImportKind.Sales ? Sales : Sku;

    /// <summary>Lower-case letters and digits only: "QTY_ORD" and "Qty Ord." both become "qtyord".</summary>
    public static string Normalise(string header)
    {
        var sb = new StringBuilder(header.Length);
        foreach (char ch in header)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString();
    }
}

/// <summary>Which column holds each field, and whether the first row is a header.</summary>
public sealed record ColumnMapping(IReadOnlyDictionary<string, int> Columns, bool FirstRowIsHeader)
{
    public int? ColumnOf(string fieldKey) => Columns.TryGetValue(fieldKey, out int c) ? c : null;
}

/// <summary>Result of looking for the header row. Either a mapping, or the reason one is needed from the user.</summary>
public sealed record MappingResult(ColumnMapping? Mapping, IReadOnlyList<string> MissingFields)
{
    public bool Succeeded => Mapping is not null;
}

public static class ColumnMapper
{
    /// <summary>
    /// Matches the first row's cells against each field's header names. Only header text
    /// is used: a column is never guessed from data values such as "SKU001".
    /// </summary>
    public static MappingResult AutoDetect(RawTable table, IReadOnlyList<ImportField> fields)
    {
        if (table.Rows.Count == 0)
        {
            return new MappingResult(null, fields.Where(f => f.Required).Select(f => f.Label).ToList());
        }

        var header = table.Rows[0].Cells
            .Select(c => c is string s ? ImportFields.Normalise(s) : string.Empty)
            .ToArray();

        var columns = new Dictionary<string, int>();
        var used = new HashSet<int>();
        foreach (var field in fields)
        {
            var names = field.Synonyms.Select(ImportFields.Normalise).ToHashSet();
            for (int c = 0; c < header.Length; c++)
            {
                if (!used.Contains(c) && header[c].Length > 0 && names.Contains(header[c]))
                {
                    columns[field.Key] = c;
                    used.Add(c);
                    break;
                }
            }
        }

        var missing = fields.Where(f => f.Required && !columns.ContainsKey(f.Key)).Select(f => f.Label).ToList();
        return missing.Count == 0
            ? new MappingResult(new ColumnMapping(columns, FirstRowIsHeader: true), [])
            : new MappingResult(null, missing);
    }

    /// <summary>Checks a mapping chosen by the user: required fields set, no column used twice, columns exist.</summary>
    public static IReadOnlyList<string> Validate(ColumnMapping mapping, IReadOnlyList<ImportField> fields, int columnCount)
    {
        var problems = new List<string>();
        foreach (var f in fields.Where(f => f.Required && mapping.ColumnOf(f.Key) is null))
        {
            problems.Add($"Choose a column for {f.Label}.");
        }

        foreach (var group in mapping.Columns.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
        {
            var labels = group.Select(kv => fields.FirstOrDefault(f => f.Key == kv.Key)?.Label ?? kv.Key);
            problems.Add($"Column {ColumnName(group.Key)} is chosen for more than one field ({string.Join(", ", labels)}).");
        }

        foreach (var kv in mapping.Columns.Where(kv => kv.Value < 0 || kv.Value >= columnCount))
        {
            problems.Add($"Column {kv.Value + 1} does not exist.");
        }

        return problems;
    }

    /// <summary>Spreadsheet-style column letter: 0 → A, 26 → AA.</summary>
    public static string ColumnName(int index)
    {
        string name = string.Empty;
        for (int n = index + 1; n > 0; n = (n - 1) / 26)
        {
            name = (char)('A' + ((n - 1) % 26)) + name;
        }

        return name;
    }
}
