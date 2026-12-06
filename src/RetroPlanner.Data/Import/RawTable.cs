using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;
using ExcelDataReader;

namespace RetroPlanner.Data.Import;

/// <summary>A row read from a file. <see cref="Number"/> is the row number the user sees in Excel or a text editor.</summary>
public sealed record RawRow(int Number, object?[] Cells)
{
    public object? Cell(int column) => column >= 0 && column < Cells.Length ? Cells[column] : null;
}

/// <summary>The cells of a CSV file or the first worksheet of an Excel file, before any interpretation.</summary>
public sealed class RawTable(string fileName, IReadOnlyList<RawRow> rows, IReadOnlyList<string>? notes = null)
{
    public string FileName { get; } = fileName;

    /// <summary>Non-blank rows in file order.</summary>
    public IReadOnlyList<RawRow> Rows { get; } = rows;

    public int ColumnCount { get; } = rows.Count == 0 ? 0 : rows.Max(r => r.Cells.Length);

    /// <summary>Facts about how the file was read, shown in the preview (e.g. which sheet).</summary>
    public IReadOnlyList<string> Notes { get; } = notes ?? [];

    /// <summary>Builds a table from values held in memory (used by the demo company and tests).</summary>
    public static RawTable FromRows(string fileName, IEnumerable<object?[]> rows) =>
        new(fileName, rows.Select((cells, i) => new RawRow(i + 1, cells)).ToList());
}

/// <summary>Reads .csv, .txt, .xlsx, .xlsm and .xls files into a <see cref="RawTable"/>.</summary>
public static class TabularFileReader
{
    private static readonly string[] CsvExtensions = [".csv", ".txt"];
    private static readonly string[] ExcelExtensions = [".xlsx", ".xlsm", ".xls"];

    public static IReadOnlyList<string> SupportedExtensions { get; } = [.. CsvExtensions, .. ExcelExtensions];

    static TabularFileReader()
    {
        // Legacy .xls files use Windows code pages that .NET does not load by default.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static RawTable Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new RetroPlannerException($"File not found: {path}");
        }

        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (CsvExtensions.Contains(ext))
            {
                return ReadCsv(path);
            }

            if (ExcelExtensions.Contains(ext))
            {
                return ReadExcel(path);
            }
        }
        catch (IOException ex)
        {
            throw new RetroPlannerException(
                $"Could not open {Path.GetFileName(path)}. If it is open in Excel, close it and try again. ({ex.Message})");
        }
        catch (Exception ex) when (ex is not RetroPlannerException)
        {
            throw new RetroPlannerException($"Could not read {Path.GetFileName(path)}: {ex.Message}");
        }

        throw new RetroPlannerException(
            $"{Path.GetFileName(path)} is not a supported file. Use one of: {string.Join(", ", SupportedExtensions)}.");
    }

    private static RawTable ReadCsv(string path)
    {
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = false,
            DetectDelimiter = true,
            DetectDelimiterValues = [",", ";", "|", "\t"],
            BadDataFound = null,
            MissingFieldFound = null,
            TrimOptions = TrimOptions.Trim,
            IgnoreBlankLines = true,
        };

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        using var parser = new CsvParser(reader, config);

        var rows = new List<RawRow>();
        while (parser.Read())
        {
            string[] record = parser.Record ?? [];
            if (record.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            rows.Add(new RawRow(parser.RawRow, record.Cast<object?>().ToArray()));
        }

        string delimiter = parser.Delimiter switch
        {
            "\t" => "tab",
            var d => $"'{d}'",
        };
        return new RawTable(Path.GetFileName(path), rows, [$"Read as text separated by {delimiter}."]);
    }

    private static RawTable ReadExcel(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = ExcelReaderFactory.CreateReader(stream);

        var rows = new List<RawRow>();
        int rowNumber = 0;
        string sheet = reader.Name;
        while (reader.Read())
        {
            rowNumber++;
            var cells = new object?[reader.FieldCount];
            bool blank = true;
            for (int i = 0; i < cells.Length; i++)
            {
                object? value = reader.GetValue(i);
                if (value is string s)
                {
                    value = s.Trim();
                }

                cells[i] = value;
                if (value is not null && !(value is string t && t.Length == 0))
                {
                    blank = false;
                }
            }

            if (!blank)
            {
                rows.Add(new RawRow(rowNumber, cells));
            }
        }

        var notes = new List<string> { $"Read worksheet '{sheet}'." };
        if (reader.ResultsCount > 1)
        {
            notes.Add($"The workbook has {reader.ResultsCount} worksheets; only the first, '{sheet}', was read.");
        }

        return new RawTable(Path.GetFileName(path), rows, notes);
    }
}
