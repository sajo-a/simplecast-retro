using System.Collections.ObjectModel;
using RetroPlanner.Data;
using RetroPlanner.Data.Import;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>Choose a file → match columns if needed → preview → commit.</summary>
internal static class ImportWizard
{
    /// <summary>Returns true if something was imported.</summary>
    public static bool Run(IApplication app, Database db, Org org, ImportKind kind)
    {
        string what = kind == ImportKind.Sku ? "SKU master" : "sales history";
        string? path = ChooseFile(app, $"Import {what}");
        if (path is null)
        {
            return false;
        }

        RawTable table;
        try
        {
            table = TabularFileReader.Read(path);
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(app, Dialogs.Wrap(ex.Message, 64));
            return false;
        }

        var fields = ImportFields.For(kind);
        var detected = ColumnMapper.AutoDetect(table, fields);
        ColumnMapping? mapping = detected.Mapping;
        if (mapping is null)
        {
            mapping = MapColumns(app, table, fields, detected.MissingFields, null);
            if (mapping is null)
            {
                return false;
            }
        }

        var service = new ImportService(db);
        bool createUnknown = false;
        while (true)
        {
            ImportPreview preview;
            try
            {
                preview = service.Preview(new ImportRequest(org, kind, table, mapping, createUnknown));
            }
            catch (RetroPlannerException ex)
            {
                Dialogs.Error(app, Dialogs.Wrap(ex.Message, 64));
                return false;
            }

            var action = ShowPreview(app, preview, ref createUnknown);
            switch (action)
            {
                case PreviewAction.Commit:
                    try
                    {
                        var batch = service.Commit(preview);
                        Dialogs.Alert(app, "Import complete",
                            $"{batch.FileName}\n\nAdded {batch.Inserted}, replaced {batch.Updated}, unchanged {batch.Unchanged}, rejected {batch.Rejected}.\n\nUse File > Import log to see rejected rows or undo this import.");
                        return true;
                    }
                    catch (RetroPlannerException ex)
                    {
                        Dialogs.Error(app, Dialogs.Wrap(ex.Message, 64));
                        continue;
                    }

                case PreviewAction.Remap:
                    mapping = MapColumns(app, table, fields, [], mapping) ?? mapping;
                    continue;
                case PreviewAction.Refresh:
                    continue;
                default:
                    return false;
            }
        }
    }

    private static string? ChooseFile(IApplication app, string title) =>
        FilePicker.Show(app, title, TabularFileReader.SupportedExtensions);

    private enum PreviewAction { Cancel, Commit, Remap, Refresh }

    private static PreviewAction ShowPreview(IApplication app, ImportPreview p, ref bool createUnknown)
    {
        bool isSales = p.Kind == ImportKind.Sales;
        string unit = isSales ? "SKU-months" : "SKUs";
        var action = PreviewAction.Cancel;

        using var dialog = new Dialog { Title = $"Preview: {p.FileName}", Width = Dim.Percent(90), Height = Dim.Percent(90) };
        var summary = new Label
        {
            X = 2,
            Y = 1,
            Text = $"{p.RowsIn} rows read.  New {unit}: {p.Inserted}   Replaced: {p.Updated}   Unchanged: {p.Unchanged}   " +
                   $"Rejected rows: {p.Rejected.Count}" + (isSales && p.NewSkus > 0 ? $"   New SKUs: {p.NewSkus}" : string.Empty) +
                   (p.NotesSaved > 0 ? $"   Notes: {p.NotesSaved}" : string.Empty),
        };

        var lines = new ObservableCollection<string>();
        foreach (string n in p.Notes)
        {
            lines.Add($"  {n}");
        }

        if (p.Warnings.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Check before importing:");
            foreach (string w in p.Warnings)
            {
                lines.Add($"  ! {w}");
            }
        }

        if (p.Rejected.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add($"Rejected rows ({p.Rejected.Count}), with the row number as it appears in the file:");
            foreach (var r in p.Rejected.Take(500))
            {
                lines.Add($"  Row {r.RowNumber,6}: {r.Reason}");
            }

            if (p.Rejected.Count > 500)
            {
                lines.Add($"  ... and {p.Rejected.Count - 500} more (all are kept in the import log).");
            }
        }

        if (!p.HasChanges)
        {
            lines.Add(string.Empty);
            lines.Add("Nothing would change: every row is unchanged or rejected.");
        }

        var list = new ListView { X = 2, Y = 3, Width = Dim.Fill(2), Height = Dim.Fill(4) };
        list.SetSource(lines);
        dialog.Add(summary, list);

        View? create = null;
        if (isSales)
        {
            var box = new CheckBox
            {
                X = 2,
                Y = Pos.AnchorEnd(3),
                Text = "Create _unknown SKUs (with organisation defaults)",
                Value = createUnknown ? CheckState.Checked : CheckState.UnChecked,
            };
            bool initial = createUnknown;
            box.ValueChanged += (_, _) =>
            {
                if ((box.Value == CheckState.Checked) != initial)
                {
                    action = PreviewAction.Refresh;
                    app.RequestStop(dialog);
                }
            };
            dialog.Add(box);
            create = box;
        }

        var commit = Dialogs.Button("_Import");
        var remap = Dialogs.Button("_Columns...");
        var cancel = Dialogs.Button("_Cancel");
        commit.X = 2;
        commit.Y = Pos.AnchorEnd(2);
        commit.Enabled = p.HasChanges;
        remap.X = Pos.Right(commit) + 2;
        remap.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(remap) + 2;
        cancel.Y = Pos.AnchorEnd(2);
        commit.Accepting += (_, e) => { e.Handled = true; action = PreviewAction.Commit; app.RequestStop(dialog); };
        remap.Accepting += (_, e) => { e.Handled = true; action = PreviewAction.Remap; app.RequestStop(dialog); };
        cancel.Accepting += (_, e) => { e.Handled = true; action = PreviewAction.Cancel; app.RequestStop(dialog); };
        dialog.Add(commit, remap, cancel);

        (p.HasChanges ? commit : cancel).SetFocus();
        app.Run(dialog);

        if (action == PreviewAction.Refresh && create is CheckBox c)
        {
            createUnknown = c.Value == CheckState.Checked;
        }

        return action;
    }

    /// <summary>Lets the user say which column holds each field, by letter. Returns null if cancelled.</summary>
    private static ColumnMapping? MapColumns(IApplication app, RawTable table, IReadOnlyList<ImportField> fields,
        IReadOnlyList<string> missing, ColumnMapping? current)
    {
        ColumnMapping? result = null;
        using var dialog = new Dialog { Title = "Match columns", Width = 84, Height = Dim.Percent(90) };

        string why = missing.Count > 0
            ? $"The first row does not name these columns: {string.Join(", ", missing)}. Type the column letter for each field."
            : "Type the column letter for each field. Leave optional fields blank to skip them.";
        dialog.Add(new Label { X = 2, Y = 1, Text = Dialogs.Wrap(why, 78) });

        var sample = new ObservableCollection<string>();
        int columns = Math.Min(table.ColumnCount, 26 * 3);
        for (int c = 0; c < columns; c++)
        {
            var values = table.Rows.Take(4).Select(r => NumberParser.Text(r.Cell(c))).Select(v => v.Length > 14 ? v[..13] + "~" : v);
            sample.Add($"{ColumnMapper.ColumnName(c),3}: {string.Join(" | ", values)}");
        }

        var sampleList = new ListView { X = 2, Y = 4, Width = 44, Height = Dim.Fill(5) };
        sampleList.SetSource(sample);
        dialog.Add(new Label { X = 2, Y = 3, Text = "Columns (first rows):" }, sampleList);

        var boxes = new Dictionary<string, TextField>();
        int y = 4;
        foreach (var f in fields)
        {
            string label = f.Label + (f.Required ? " *" : string.Empty);
            int? col = current?.ColumnOf(f.Key);
            var field = new TextField { X = 70, Y = y, Width = 6, Text = col is int ci ? ColumnMapper.ColumnName(ci) : string.Empty };
            dialog.Add(new Label { X = 49, Y = y, Text = label }, field);
            boxes[f.Key] = field;
            y++;
        }

        dialog.Add(new Label { X = 49, Y = y + 1, Text = "* required" });
        var header = new CheckBox
        {
            X = 2,
            Y = Pos.AnchorEnd(4),
            Text = "First row is a _header (skip it)",
            Value = (current?.FirstRowIsHeader ?? missing.Count == 0) ? CheckState.Checked : CheckState.UnChecked,
        };
        var problems = new Label { X = 2, Y = Pos.AnchorEnd(3), Width = Dim.Fill(2), Text = string.Empty, SchemeName = "Error", Visible = false };

        var ok = Dialogs.Button("_OK");
        var cancel = Dialogs.Button("_Cancel");
        ok.X = 2;
        ok.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(ok) + 2;
        cancel.Y = Pos.AnchorEnd(2);
        ok.Accepting += (_, e) =>
        {
            e.Handled = true;
            var map = new Dictionary<string, int>();
            var errors = new List<string>();
            foreach (var (key, box) in boxes)
            {
                string text = (box.Text ?? string.Empty).Trim().ToUpperInvariant();
                if (text.Length == 0)
                {
                    continue;
                }

                int? index = ColumnIndex(text);
                if (index is null)
                {
                    errors.Add($"'{text}' is not a column letter.");
                    continue;
                }

                map[key] = index.Value;
            }

            var candidate = new ColumnMapping(map, header.Value == CheckState.Checked);
            errors.AddRange(ColumnMapper.Validate(candidate, fields, table.ColumnCount));
            if (errors.Count > 0)
            {
                problems.Text = string.Join(" ", errors);
                problems.Visible = true;
                return;
            }

            result = candidate;
            app.RequestStop(dialog);
        };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(header, problems, ok, cancel);
        boxes.Values.First().SetFocus();
        app.Run(dialog);
        return result;
    }

    private static int? ColumnIndex(string letters)
    {
        if (letters.Length is 0 or > 3 || !letters.All(ch => ch is >= 'A' and <= 'Z'))
        {
            return null;
        }

        int n = 0;
        foreach (char ch in letters)
        {
            n = (n * 26) + (ch - 'A' + 1);
        }

        return n - 1;
    }
}
