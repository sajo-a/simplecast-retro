using Microsoft.Data.Sqlite;
using MiniExcelLib;
using MiniExcelLib.OpenXml;

namespace RetroPlanner.Diagnostics;

/// <summary>
/// Proves the packaged exe can use its native and file-format libraries:
/// a SQLite write and read, and an Excel write and read, all in a temporary folder.
/// Run with: RetroPlanner.exe --smoke-test   (exit code 0 = pass).
/// </summary>
internal static class SmokeTest
{
    public static int Run(TextWriter output)
    {
        string folder = Path.Combine(Path.GetTempPath(), "RetroPlanner-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        int failures = 0;

        output.WriteLine($"{AppInfo.Name} {AppInfo.Version} smoke test");
        failures += Check(output, ".NET runtime", () => $"{Environment.Version} ({System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription})");
        failures += Check(output, "SQLite write and read", () => SqliteRoundTrip(Path.Combine(folder, "smoke.db")));
        failures += Check(output, "Excel write and read", () => ExcelRoundTrip(Path.Combine(folder, "smoke.xlsx")));

        try
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            output.WriteLine($"  note: could not remove {folder}");
        }

        output.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
        return failures == 0 ? 0 : 1;
    }

    private static int Check(TextWriter output, string name, Func<string> test)
    {
        try
        {
            output.WriteLine($"  OK    {name}: {test()}");
            return 0;
        }
        catch (Exception ex)
        {
            output.WriteLine($"  FAIL  {name}: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static string SqliteRoundTrip(string dbPath)
    {
        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();

        using (var create = connection.CreateCommand())
        {
            create.CommandText =
                "CREATE TABLE sales (sku TEXT NOT NULL, period TEXT NOT NULL, qty REAL NOT NULL, " +
                "UNIQUE (sku, period));" +
                "INSERT INTO sales VALUES ('SKU-A', '2026-01', 12), ('SKU-A', '2026-02', 15);" +
                "INSERT INTO sales VALUES ('SKU-A', '2026-02', 18) " +
                "ON CONFLICT (sku, period) DO UPDATE SET qty = excluded.qty;";
            create.ExecuteNonQuery();
        }

        using var query = connection.CreateCommand();
        query.CommandText = "SELECT COUNT(*), SUM(qty), sqlite_version() FROM sales;";
        using var reader = query.ExecuteReader();
        reader.Read();
        long rows = reader.GetInt64(0);
        double total = reader.GetDouble(1);
        string version = reader.GetString(2);

        if (rows != 2 || Math.Abs(total - 30) > 1e-9)
        {
            throw new InvalidOperationException($"expected 2 rows totalling 30, got {rows} rows totalling {total}");
        }

        return $"2 rows, upsert applied, SQLite {version}";
    }

    private static string ExcelRoundTrip(string xlsxPath)
    {
        SmokeRow[] rows =
        [
            new() { Sku = "SKU-A", Period = "2026-01", Qty = 12 },
            new() { Sku = "SKU-B", Period = "2026-01", Qty = 7 },
        ];
        MiniExcelV2.Exporters.GetOpenXmlExporter().Export(xlsxPath, rows);

        var readBack = MiniExcelV2.Importers.GetOpenXmlImporter().Query<SmokeRow>(xlsxPath).ToList();
        if (readBack.Count != 2 || readBack[1].Sku != "SKU-B" || readBack[1].Qty != 7)
        {
            throw new InvalidOperationException($"expected 2 rows with SKU-B qty 7, got {readBack.Count} rows");
        }

        return $"2 rows, {new FileInfo(xlsxPath).Length:N0} bytes";
    }

    private sealed class SmokeRow
    {
        public string Sku { get; set; } = "";
        public string Period { get; set; } = "";
        public double Qty { get; set; }
    }
}
