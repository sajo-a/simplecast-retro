using System.Reflection;
using RetroPlanner.Engine;

namespace RetroPlanner.Tests;

/// <summary>
/// The engine must stay free of UI, database and file-format libraries so it can be
/// tested alone and shared with other front ends.
/// </summary>
public class EngineBoundaryTests
{
    private static readonly string[] Forbidden =
    [
        "Terminal.Gui",
        "Microsoft.Data.Sqlite",
        "SQLitePCLRaw",
        "MiniExcel",
        "CsvHelper",
        "ExcelDataReader",
    ];

    [Fact]
    public void Engine_references_no_ui_database_or_file_libraries()
    {
        var references = typeof(EngineInfo).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        var offending = references
            .Where(name => Forbidden.Any(f => name.StartsWith(f, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void Data_layer_references_no_ui_or_export_libraries()
    {
        var offending = typeof(RetroPlanner.Data.Database).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => name.StartsWith("Terminal.Gui", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("MiniExcel", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void Engine_version_is_set()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+$", EngineInfo.Version);
    }
}
