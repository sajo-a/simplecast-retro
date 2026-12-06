using System.Collections.ObjectModel;
using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Import;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>Past imports for the current organisation, their rejected rows, and undo of the latest.</summary>
internal static class ImportLogDialog
{
    /// <summary>Returns true if an import was undone.</summary>
    public static bool Show(IApplication app, Database db, Org org)
    {
        var log = new ImportLog(db);
        List<ImportBatch> batches = [];
        var items = new ObservableCollection<string>();
        var rejects = new ObservableCollection<string>();
        bool changed = false;

        using var dialog = new Dialog { Title = $"Import log: {org.Name}", Width = Dim.Percent(90), Height = Dim.Percent(90) };
        var header = new Label
        {
            X = 2,
            Y = 1,
            Text = $"{"When",-17} {"Kind",-6} {"File",-28} {"Rows",7} {"Added",6} {"Repl.",6} {"Same",6} {"Rej.",5}  Status",
        };
        var list = new ListView { X = 2, Y = 2, Width = Dim.Fill(2), Height = Dim.Percent(45) };
        list.SetSource(items);
        var rejectTitle = new Label { X = 2, Y = Pos.Bottom(list) + 1, Text = "Rejected rows of the selected import:" };
        var rejectList = new ListView { X = 2, Y = Pos.Bottom(rejectTitle), Width = Dim.Fill(2), Height = Dim.Fill(3) };
        rejectList.SetSource(rejects);

        void Refresh()
        {
            batches = log.List(org.Id).ToList();
            items.Clear();
            var latest = batches.FirstOrDefault(b => !b.IsUndone);
            foreach (var b in batches)
            {
                string when = b.CreatedAtUtc.ToLocalTime().ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
                string kind = b.Kind == ImportKind.Sku ? "SKUs" : "Sales";
                string file = b.FileName.Length > 28 ? b.FileName[..27] + "~" : b.FileName;
                string status = b.IsUndone ? "undone" : b == latest ? "latest" : string.Empty;
                items.Add($"{when,-17} {kind,-6} {file,-28} {b.RowsIn,7} {b.Inserted,6} {b.Updated,6} {b.Unchanged,6} {b.Rejected,5}  {status}");
            }

            if (batches.Count == 0)
            {
                items.Add("No imports yet.");
            }

            list.SelectedItem = 0;
            ShowRejects();
        }

        ImportBatch? Selected() => list.SelectedItem is int i && i >= 0 && i < batches.Count ? batches[i] : null;

        void ShowRejects()
        {
            rejects.Clear();
            if (Selected() is not ImportBatch b)
            {
                return;
            }

            var rows = log.Rejects(b.Id);
            if (rows.Count == 0)
            {
                rejects.Add("  None.");
            }

            foreach (var r in rows)
            {
                rejects.Add($"  Row {r.RowNumber,6}: {r.Reason}");
            }
        }

        list.ValueChanged += (_, _) => ShowRejects();

        var undo = Dialogs.Button("_Undo latest...");
        var close = Dialogs.Button("_Close");
        undo.X = 2;
        undo.Y = Pos.AnchorEnd(2);
        close.X = Pos.Right(undo) + 2;
        close.Y = Pos.AnchorEnd(2);
        undo.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (log.LatestUndoable(org.Id) is not ImportBatch latest)
            {
                Dialogs.Alert(app, "Undo", "There is no import to undo.");
                return;
            }

            string unit = latest.Kind == ImportKind.Sku ? "SKU(s)" : "month total(s)";
            var parts = new List<string>();
            if (latest.Updated > 0)
            {
                parts.Add($"put back the old values of {latest.Updated} replaced {unit}");
            }

            if (latest.Inserted > 0)
            {
                parts.Add($"remove {latest.Inserted} added {unit}");
            }

            string what = string.Join(" and ", parts) + (latest.Kind == ImportKind.Sales ? ", and remove any SKUs it created" : string.Empty);
            string message = Dialogs.Wrap($"Undo the import of '{latest.FileName}'?\n\nThis will {what}. Only the latest import can be undone; earlier ones can be undone after it.", 60);
            if (!Dialogs.Confirm(app, "Undo import", message, "_Undo", "_Keep"))
            {
                return;
            }

            try
            {
                log.Undo(org.Id, latest.Id);
                changed = true;
                Refresh();
            }
            catch (RetroPlannerException ex)
            {
                Dialogs.Error(app, Dialogs.Wrap(ex.Message, 60));
            }
        };
        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(header, list, rejectTitle, rejectList, undo, close);
        Refresh();
        list.SetFocus();
        app.Run(dialog);
        return changed;
    }
}
