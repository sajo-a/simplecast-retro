using MiniExcelLib;
using MiniExcelLib.OpenXml;
using RetroPlanner.Data;
using RetroPlanner.Data.Export;
using Terminal.Gui.App;

namespace RetroPlanner.Ui;

/// <summary>F9: writes the organisation's forecasts, scores and reorder plan to one Excel workbook.</summary>
internal static class ExcelExport
{
    private static string? _lastFolder;

    public static void Run(IApplication app, Database db, Org org)
    {
        IReadOnlyList<ExportSheet> sheets;
        try
        {
            sheets = new ExportBuilder(db).Build(org);
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(app, ex.Message);
            return;
        }

        string folder = _lastFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string suggested = Path.Combine(folder, ExportBuilder.DefaultFileName(org, DateOnly.FromDateTime(DateTime.Today)));
        string? text = Dialogs.Prompt(app, "Export to Excel", "Save the workbook as:", suggested, 72);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        string path;
        try
        {
            path = Path.GetFullPath(text.Trim().Trim('"'));
            if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
            {
                path += ".xlsx";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Dialogs.Error(app, $"'{text}' is not a valid file path.");
            return;
        }

        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            Dialogs.Error(app, Dialogs.Wrap($"The folder {Path.GetDirectoryName(path)} does not exist.", 60));
            return;
        }

        if (File.Exists(path) && !Dialogs.Confirm(app, "Replace file?", Dialogs.Wrap($"{path} already exists. Replace it?", 60)))
        {
            return;
        }

        try
        {
            Save(path, sheets);
        }
        catch (IOException ex)
        {
            Dialogs.Error(app, Dialogs.Wrap($"Could not save {Path.GetFileName(path)}: {ex.Message} If it is open in Excel, close it and try again.", 60));
            return;
        }
        catch (UnauthorizedAccessException)
        {
            Dialogs.Error(app, Dialogs.Wrap($"Windows did not allow saving to {Path.GetDirectoryName(path)}. Choose another folder.", 60));
            return;
        }

        _lastFolder = Path.GetDirectoryName(path);
        Dialogs.Alert(app, "Export complete", Dialogs.Wrap(
            $"Saved {path}\nSheets: {string.Join(", ", sheets.Select(s => $"{s.Name} ({s.Rows.Count})"))}", 70));
    }

    /// <summary>Writes each sheet in order, replacing the file if it exists.</summary>
    public static void Save(string path, IReadOnlyList<ExportSheet> sheets)
    {
        var workbook = new Dictionary<string, object>();
        foreach (var sheet in sheets)
        {
            workbook[sheet.Name] = sheet.Rows;
        }

        MiniExcelV2.Exporters.GetOpenXmlExporter().Export(path, workbook, overwriteFile: true);
    }
}
