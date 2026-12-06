using MiniExcelLib;
using MiniExcelLib.OpenXml;
using RetroPlanner.Data;
using RetroPlanner.Data.Import;

namespace RetroPlanner.Tests.Data;

public sealed class FileReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "retroplanner-tests", Guid.NewGuid().ToString("N"));

    public FileReaderTests() => Directory.CreateDirectory(_folder);

    private string Write(string name, string text)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void The_web_tool_sample_is_read_as_a_pipe_separated_file()
    {
        var table = TabularFileReader.Read(Path.Combine(AppContext.BaseDirectory, "fixtures", "import", "web-sample.csv"));
        Assert.Equal(1001, table.Rows.Count);
        Assert.Equal("SKU", table.Rows[0].Cells[0]);
        Assert.Contains(table.Notes, n => n.Contains("'|'"));
        Assert.True(ColumnMapper.AutoDetect(table, ImportFields.Sales).Succeeded);
    }

    [Fact]
    public void Quoted_thousands_and_blank_lines_in_a_comma_file()
    {
        string path = Write("sales.csv", "SKU,Date,Qty\r\nA,2025-01-05,\"1,200\"\r\n\r\nB,2025-01-06,3\r\n");
        var table = TabularFileReader.Read(path);
        Assert.Equal(3, table.Rows.Count);
        Assert.Equal("1,200", table.Rows[1].Cells[2]);
        Assert.Equal(4, table.Rows[2].Number); // the row number the user sees, blank line counted
        Assert.True(NumberParser.TryParse(table.Rows[1].Cells[2], out double qty));
        Assert.Equal(1200, qty);
    }

    [Fact]
    public void Semicolon_and_tab_separated_files()
    {
        Assert.Equal(3, TabularFileReader.Read(Write("a.csv", "SKU;Date;Qty\nA;2025-01-05;4\n")).Rows[0].Cells.Length);
        Assert.Equal(3, TabularFileReader.Read(Write("b.txt", "SKU\tDate\tQty\nA\t2025-01-05\t4\n")).Rows[0].Cells.Length);
    }

    [Fact]
    public void Excel_files_keep_real_dates_and_numbers()
    {
        string path = Path.Combine(_folder, "sales.xlsx");
        var rows = new[]
        {
            new Dictionary<string, object> { ["SKU"] = "A", ["Date"] = new DateTime(2025, 3, 7), ["Qty"] = 12.0 },
            new Dictionary<string, object> { ["SKU"] = "B", ["Date"] = new DateTime(2025, 3, 8), ["Qty"] = 4.0 },
        };
        MiniExcelV2.Exporters.GetOpenXmlExporter().Export(path, rows);

        var table = TabularFileReader.Read(path);
        Assert.Equal(3, table.Rows.Count);
        Assert.IsType<DateTime>(table.Rows[1].Cells[1]);
        Assert.True(DateParser.TryParse(table.Rows[1].Cells[1], DateOrder.MonthFirst, out var date));
        Assert.Equal(new DateOnly(2025, 3, 7), date);
    }

    [Fact]
    public void Unsupported_and_missing_files_give_plain_messages()
    {
        var pdf = Assert.Throws<RetroPlannerException>(() => TabularFileReader.Read(Write("x.pdf", "x")));
        Assert.Contains("not a supported file", pdf.Message);
        Assert.Throws<RetroPlannerException>(() => TabularFileReader.Read(Path.Combine(_folder, "missing.csv")));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
