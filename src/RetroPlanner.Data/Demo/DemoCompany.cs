using System.Globalization;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Data.Demo;

/// <summary>Demand shapes the demo company covers, so every screen has something to show.</summary>
public enum DemoPattern
{
    Stable,
    TrendUp,
    TrendDown,
    SummerSeasonal,
    WinterSeasonal,
    Intermittent,
    Lumpy,
    NewProduct,
    Discontinued,
}

/// <summary>
/// "Demo Hardware Co": made-up SKUs and 36 months of invoice-level sales ending at the
/// last closed month. The data is generated from a fixed seed, so it is the same on every
/// machine, and it is loaded through the normal import so it behaves like a real company.
/// </summary>
public static class DemoCompany
{
    public const string Name = "Demo Hardware Co";
    public const int Months = 36;
    private const int Seed = 20260101;

    private sealed record DemoSku(string Code, string Description, string Uom, DemoPattern Pattern, double Level,
        double? LeadTime, double? ServiceLevel, double? Moq, double? Pack, double OnHand, double OnOrder);

    private static readonly DemoSku[] Skus =
    [
        new("DHC-1001", "Claw hammer 16 oz", "EA", DemoPattern.Stable, 120, 14, 0.95, null, 6, 140, 0),
        new("DHC-1002", "Screwdriver set 6 pc", "SET", DemoPattern.Stable, 80, 21, 0.95, 24, 12, 60, 48),
        new("DHC-1003", "Tape measure 5 m", "EA", DemoPattern.TrendUp, 60, 10, 0.97, null, 10, 70, 0),
        new("DHC-1004", "Adjustable wrench 10 in", "EA", DemoPattern.Stable, 45, null, null, null, 6, 50, 0),
        new("DHC-1005", "Wood screws 4x40 box 200", "BOX", DemoPattern.TrendUp, 210, 7, 0.98, 100, 25, 180, 100),
        new("DHC-1006", "Wall plugs 6 mm pack 100", "PK", DemoPattern.Stable, 150, 7, 0.95, null, 20, 120, 0),
        new("DHC-1007", "Garden hose 20 m", "EA", DemoPattern.SummerSeasonal, 70, 30, 0.95, 20, 4, 30, 40),
        new("DHC-1008", "Hose connector set", "SET", DemoPattern.SummerSeasonal, 90, 30, 0.9, null, 12, 40, 0),
        new("DHC-1009", "Lawn rake", "EA", DemoPattern.SummerSeasonal, 35, null, 0.95, null, 5, 25, 0),
        new("DHC-1010", "Snow shovel", "EA", DemoPattern.WinterSeasonal, 40, 45, 0.95, 30, 6, 10, 0),
        new("DHC-1011", "De-icing salt 10 kg", "BAG", DemoPattern.WinterSeasonal, 110, 21, 0.97, 50, 10, 30, 50),
        new("DHC-1012", "Draught excluder strip", "EA", DemoPattern.WinterSeasonal, 55, 14, null, null, 12, 20, 0),
        new("DHC-1013", "Cordless drill 18 V", "EA", DemoPattern.TrendDown, 30, 28, 0.95, null, 2, 45, 0),
        new("DHC-1014", "Halogen work light", "EA", DemoPattern.TrendDown, 25, 28, 0.9, null, 4, 40, 0),
        new("DHC-1015", "Pipe wrench 18 in", "EA", DemoPattern.Intermittent, 3, 35, 0.9, null, null, 4, 0),
        new("DHC-1016", "Tile cutter 600 mm", "EA", DemoPattern.Intermittent, 2, 42, 0.9, null, null, 2, 0),
        new("DHC-1017", "Ladder 3-section 6 m", "EA", DemoPattern.Intermittent, 4, null, null, null, null, 3, 0),
        new("DHC-1018", "Contractor cement mixer", "EA", DemoPattern.Lumpy, 40, 60, 0.9, 5, null, 6, 0),
        new("DHC-1019", "Plasterboard screws bulk 5 kg", "BOX", DemoPattern.Lumpy, 60, 21, 0.95, 10, 10, 20, 0),
        new("DHC-1020", "Smart radiator valve", "EA", DemoPattern.NewProduct, 50, 21, 0.95, null, 6, 30, 24),
        new("DHC-1021", "LED bulb E27 9 W pack 4", "PK", DemoPattern.NewProduct, 160, 14, 0.97, 48, 12, 90, 96),
        new("DHC-1022", "Incandescent bulb 60 W", "EA", DemoPattern.Discontinued, 90, 14, 0.9, null, 10, 35, 0),
        new("DHC-1023", "Corded sander 240 V", "EA", DemoPattern.Discontinued, 20, 28, 0.9, null, 2, 8, 0),
        new("DHC-1024", "Masking tape 25 mm", "ROLL", DemoPattern.Stable, 260, 7, 0.95, null, 36, 300, 0),
        new("DHC-1025", "Paint brush set 5 pc", "SET", DemoPattern.SummerSeasonal, 65, null, null, null, 6, 40, 0),
        new("DHC-1026", "Exterior wood stain 2.5 L", "TIN", DemoPattern.SummerSeasonal, 50, 21, 0.95, 12, 4, 20, 24),
        new("DHC-1027", "Safety goggles", "EA", DemoPattern.Stable, 75, 14, 0.99, null, 10, 80, 0),
        new("DHC-1028", "Work gloves pair", "PR", DemoPattern.TrendUp, 140, 10, 0.95, 60, 12, 100, 60),
        new("DHC-1029", "Padlock 40 mm", "EA", DemoPattern.Stable, 35, 21, null, null, 6, 30, 0),
        new("DHC-1030", "Extension lead 4-way 5 m", "EA", DemoPattern.Stable, 55, 14, 0.95, null, 6, 15, 30),
    ];

    /// <summary>Creates the demo organisation and imports its SKU master and sales history.</summary>
    public static Org Load(Database db, DateOnly? today = null)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var orgs = new OrgRepository(db);
        var org = orgs.Create(UniqueName(orgs));
        try
        {
            var service = new ImportService(db);
            Import(service, org, ImportKind.Sku, SkuTable(), day);
            Import(service, org, ImportKind.Sales, SalesTable(day), day);
            return org;
        }
        catch
        {
            orgs.Delete(org.Id);
            throw;
        }
    }

    private static void Import(ImportService service, Org org, ImportKind kind, RawTable table, DateOnly today)
    {
        var mapping = ColumnMapper.AutoDetect(table, ImportFields.For(kind)).Mapping
            ?? throw new InvalidOperationException($"Demo {kind} headers did not map.");
        var preview = service.Preview(new ImportRequest(org, kind, table, mapping), today);
        service.Commit(preview, today);
    }

    private static string UniqueName(OrgRepository orgs)
    {
        var names = orgs.List().Select(o => o.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(Name))
        {
            return Name;
        }

        for (int n = 2; ; n++)
        {
            string candidate = $"{Name} {n}";
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>The SKU master as a file would hold it. Blank lead time or service level means "use the default".</summary>
    public static RawTable SkuTable()
    {
        var rows = new List<object?[]>
        {
            new object?[] { "SKU", "Description", "UOM", "Lead time (days)", "Service level", "MOQ", "Pack size", "On hand", "On order" },
        };
        rows.AddRange(Skus.Select(s => new object?[]
        {
            s.Code, s.Description, s.Uom, s.LeadTime, s.ServiceLevel is double sl ? $"{sl * 100:0.##}%" : null,
            s.Moq, s.Pack, s.OnHand, s.OnOrder,
        }));
        return RawTable.FromRows("Demo SKU master", rows);
    }

    /// <summary>Invoice lines: each SKU-month's demand split across a few dated lines, plus one return.</summary>
    public static RawTable SalesTable(DateOnly today)
    {
        var rng = new Random(Seed);
        string last = Period.LastClosed(today);
        string first = Period.Add(last, -(Months - 1));
        var rows = new List<object?[]> { new object?[] { "Invoice date", "Item code", "Qty" } };

        foreach (var sku in Skus)
        {
            for (int t = 0; t < Months; t++)
            {
                DateOnly monthStart = Period.FirstDay(Period.Add(first, t));
                double demand = Math.Max(0, Math.Round(Demand(sku, t, monthStart.Month, rng)));
                if (demand == 0)
                {
                    continue;
                }

                int lines = demand < 4 ? 1 : 1 + rng.Next(3);
                double remaining = demand;
                int days = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
                for (int line = 0; line < lines; line++)
                {
                    double qty = line == lines - 1 ? remaining : Math.Floor(remaining * rng.Next(30, 60) / 100.0);
                    remaining -= qty;
                    if (qty <= 0)
                    {
                        continue;
                    }

                    var date = monthStart.AddDays(rng.Next(days));
                    rows.Add([date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), sku.Code, qty]);
                }
            }
        }

        // A customer return, so the preview and history show a netted month.
        var returnDate = Period.FirstDay(Period.Add(last, -4)).AddDays(9);
        rows.Add([returnDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "DHC-1013", -6.0]);
        return RawTable.FromRows("Demo sales history", rows);
    }

    private static double Demand(DemoSku sku, int t, int monthOfYear, Random rng)
    {
        double level = sku.Level;
        double noise() => 1 + (0.15 * Gaussian(rng));
        return sku.Pattern switch
        {
            DemoPattern.Stable => level * noise(),
            DemoPattern.TrendUp => level * (1 + (0.03 * t)) * noise(),
            DemoPattern.TrendDown => level * Math.Max(0.15, 1 - (0.022 * t)) * noise(),
            DemoPattern.SummerSeasonal => level * (1 + (0.7 * Math.Cos(2 * Math.PI * (monthOfYear - 7) / 12))) * noise(),
            DemoPattern.WinterSeasonal => level * (1 + (0.8 * Math.Cos(2 * Math.PI * (monthOfYear - 1) / 12))) * noise(),
            DemoPattern.Intermittent => rng.NextDouble() < 0.35 ? 1 + rng.Next((int)level + 2) : 0,
            DemoPattern.Lumpy => rng.NextDouble() < 0.2 ? level * (0.5 + rng.NextDouble()) : 0,
            DemoPattern.NewProduct => t >= Months - 8 ? level * Math.Min(1, (t - (Months - 9)) / 4.0) * noise() : 0,
            DemoPattern.Discontinued => t < Months - 6 ? level * noise() : 0,
            _ => 0,
        };
    }

    private static double Gaussian(Random rng)
    {
        double u1 = 1 - rng.NextDouble();
        double u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
