using Microsoft.Data.Sqlite;
using RetroPlanner.Data;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

/// <summary>A fresh database file in a temporary folder, deleted afterwards.</summary>
public sealed class TestDatabase : IDisposable
{
    public static readonly DateOnly Today = new(2026, 12, 6);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "retroplanner-tests", Guid.NewGuid().ToString("N"));

    public TestDatabase()
    {
        Db = Database.Open(Path.Combine(_folder, "test.db"));
        Orgs = new OrgRepository(Db);
        Skus = new SkuRepository(Db);
        Imports = new ImportService(Db);
        Log = new ImportLog(Db);
    }

    public Database Db { get; }

    public OrgRepository Orgs { get; }

    public SkuRepository Skus { get; }

    public ImportService Imports { get; }

    public ImportLog Log { get; }

    public string Folder => _folder;

    public ImportPreview Preview(Org org, ImportKind kind, RawTable table, bool createUnknown = false)
    {
        var mapping = ColumnMapper.AutoDetect(table, ImportFields.For(kind)).Mapping
            ?? throw new InvalidOperationException("Test table headers did not map.");
        return Imports.Preview(new ImportRequest(org, kind, table, mapping, createUnknown), Today);
    }

    public ImportBatch Import(Org org, ImportKind kind, RawTable table, bool createUnknown = false) =>
        Imports.Commit(Preview(org, kind, table, createUnknown), Today);

    public Dictionary<string, double> Sales(Org org, string code)
    {
        var sku = Skus.List(org.Id).Single(s => s.Code == code);
        return Skus.Sales(org.Id, sku.Id).ToDictionary(x => x.Period, x => x.Qty);
    }

    public static RawTable Table(params object?[][] rows) => RawTable.FromRows("test", rows);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A temp file left behind does not affect the result.
        }
    }
}
