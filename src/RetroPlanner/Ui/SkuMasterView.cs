using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Import;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// The SKU master as a table. Lead time and service level that come from the
/// organisation default are shown as "default" in a different colour; Enter edits a SKU.
/// The Notes column shows the first line of the SKU's note; double-click it, or press N,
/// to read the whole note or write one.
/// </summary>
internal sealed class SkuMasterView : Window
{
    private readonly IApplication _app;
    private readonly Database _db;
    private readonly TableView _table;
    private readonly Label _empty;
    private Org _org;
    private List<Sku> _skus = [];
    private IReadOnlyDictionary<string, string> _notes = new Dictionary<string, string>();
    private const int NotesColumn = 9;
    private const int NotesWidth = 30;

    public SkuMasterView(IApplication app, Database db, Org org)
    {
        _app = app;
        _db = db;
        _org = org;
        Title = "SKU master";
        X = 0;
        Y = 1;
        Width = Dim.Fill();
        Height = Dim.Fill(1);
        BorderStyle = LineStyle.Double;
        SchemeName = Theme.Desktop;

        _table = new TableView
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            FullRowSelect = true,
        };
        _table.Style.ExpandLastColumn = false;
        _table.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (_table.Value?.SelectedCell is { X: NotesColumn })
            {
                EditNote();
            }
            else
            {
                EditSelected();
            }
        };
        _table.KeyDown += (_, key) =>
        {
            if (key == Key.N || key == Key.N.WithShift)
            {
                key.Handled = true;
                EditNote();
            }
        };

        _empty = new Label
        {
            X = Pos.Center(),
            Y = Pos.Center(),
            Text = "No SKUs yet. Use File > Import SKU master, or File > Import sales (F3)\nwith 'Create unknown SKUs' ticked.",
            Visible = false,
        };
        var help = new Label { X = 1, Y = Pos.AnchorEnd(1), Text = "Enter: edit SKU   N or double-click Notes: read or write the note   'default' = organisation default is used" };
        Add(_table, _empty, help);
        Reload();
    }

    public void SetOrg(Org org)
    {
        _org = org;
        Reload();
    }

    public void Reload()
    {
        long? keep = Selected()?.Id;
        _skus = new SkuRepository(_db).List(_org.Id).ToList();
        _notes = new NoteRepository(_db).SkuNotes(_org.Id);
        Title = $"SKU master ({_skus.Count})";
        _empty.Visible = _skus.Count == 0;
        _table.Visible = _skus.Count > 0;

        var columns = new Dictionary<string, Func<Sku, object>>
        {
            ["SKU"] = s => s.Code,
            ["Description"] = s => s.Description ?? string.Empty,
            ["UOM"] = s => s.Uom ?? string.Empty,
            ["Lead time"] = s => s.LeadTimeDays is double lt ? $"{lt:0.#} d" : "default",
            ["Service"] = s => s.ServiceLevel is double sl ? sl.ToString("0.##%", CultureInfo.InvariantCulture) : "default",
            ["MOQ"] = s => Num(s.Moq),
            ["Pack"] = s => Num(s.PackSize),
            ["On hand"] = s => Num(s.OnHand),
            ["On order"] = s => Num(s.OnOrder),
            ["Notes"] = s => NoteRepository.Preview(_notes.GetValueOrDefault(s.Code), NotesWidth),
        };
        _table.Table = new EnumerableTableSource<Sku>(_skus, columns);

        var defaultScheme = Theme.Flag();
        foreach (int col in new[] { 3, 4 })
        {
            var style = _table.Style.GetOrCreateColumnStyle(col);
            style.ColorGetter = args => Equals(args.CellValue, "default") ? defaultScheme : null;
        }

        foreach (int col in new[] { 5, 6, 7, 8 })
        {
            var style = _table.Style.GetOrCreateColumnStyle(col);
            style.Alignment = Alignment.End;
            style.MinWidth = 8;
        }

        var notesStyle = _table.Style.GetOrCreateColumnStyle(NotesColumn);
        notesStyle.MaxWidth = NotesWidth;
        notesStyle.MinWidth = 8;

        if (keep is long id && _skus.FindIndex(s => s.Id == id) is int row and >= 0)
        {
            _table.SetSelection(0, row, false);
        }

        _table.Update();
    }

    public string? SelectedSkuCode => Selected()?.Code;

    private Sku? Selected()
    {
        if (_table.Value?.SelectedCell is { } cell && cell.Y >= 0 && cell.Y < _skus.Count)
        {
            return _skus[cell.Y];
        }

        return null;
    }

    private void EditSelected()
    {
        if (Selected() is Sku sku && SkuEditDialog.Show(_app, _db, _org, sku))
        {
            Reload();
        }
    }

    private void EditNote()
    {
        if (Selected() is Sku sku && NoteDialog.Show(_app, _db, _org, sku.Code, NoteRepository.SkuLevel))
        {
            Reload();
        }
    }

    private static string Num(double? v) => v is double d ? d.ToString("#,0.##", CultureInfo.InvariantCulture) : string.Empty;
}

/// <summary>Edit one SKU's planning fields. Blank means "use the organisation default" or "none".</summary>
internal static class SkuEditDialog
{
    public static bool Show(IApplication app, Database db, Org org, Sku sku)
    {
        bool saved = false;
        using var dialog = new Dialog { Title = $"SKU {sku.Code}", Width = 64, Height = Dim.Auto() };
        var fields = new List<(string Label, TextField Field, string Hint)>
        {
            ("Description", new TextField { Text = sku.Description ?? string.Empty }, string.Empty),
            ("UOM", new TextField { Text = sku.Uom ?? string.Empty }, string.Empty),
            ("Lead time (days)", new TextField { Text = Text(sku.LeadTimeDays) }, $"blank = default {org.DefaultLeadTimeDays:0.#}"),
            ("Service level %", new TextField { Text = sku.ServiceLevel is double sl ? (sl * 100).ToString("0.##", CultureInfo.InvariantCulture) : string.Empty }, $"blank = default {org.DefaultServiceLevel * 100:0.##}"),
            ("MOQ", new TextField { Text = Text(sku.Moq) }, "blank = none"),
            ("Pack size", new TextField { Text = Text(sku.PackSize) }, "blank = whole units"),
            ("On hand", new TextField { Text = Text(sku.OnHand) }, string.Empty),
            ("On order", new TextField { Text = Text(sku.OnOrder) }, string.Empty),
        };

        int y = 1;
        foreach (var (label, field, hint) in fields)
        {
            field.X = 20;
            field.Y = y;
            field.Width = label is "Description" ? 38 : 10;
            dialog.Add(new Label { X = 2, Y = y, Text = label }, field);
            if (hint.Length > 0)
            {
                dialog.Add(new Label { X = 32, Y = y, Text = hint });
            }

            y++;
        }

        var problem = new Label { X = 2, Y = y + 1, Width = Dim.Fill(2), Text = " ", SchemeName = "Error", Visible = false };
        var save = Dialogs.Button("_Save", 2, y + 3);
        var cancel = Dialogs.Button("_Cancel");
        cancel.X = Pos.Right(save) + 2;
        cancel.Y = y + 3;
        save.Accepting += (_, e) =>
        {
            e.Handled = true;
            var errors = new List<string>();
            string? Str(int i) => string.IsNullOrWhiteSpace(fields[i].Field.Text) ? null : fields[i].Field.Text.Trim();
            double? Num(int i)
            {
                string? s = Str(i);
                if (s is null)
                {
                    return null;
                }

                if (NumberParser.TryParse(s, out double v))
                {
                    return v;
                }

                errors.Add($"{fields[i].Label} '{s}' is not a number.");
                return null;
            }

            double? service = null;
            if (Str(3) is string slText)
            {
                if (ServiceLevelParser.TryParse(slText.Contains('%') ? slText : slText + "%", out double v, out string? why))
                {
                    service = v;
                }
                else
                {
                    errors.Add(why!);
                }
            }

            var edited = sku with
            {
                Description = Str(0),
                Uom = Str(1),
                LeadTimeDays = Num(2),
                ServiceLevel = service,
                Moq = Num(4),
                PackSize = Num(5),
                OnHand = Num(6),
                OnOrder = Num(7),
            };
            errors.AddRange(SkuValidation.Problems(edited));
            if (errors.Count > 0)
            {
                problem.Text = string.Join(" ", errors);
                problem.Visible = true;
                return;
            }

            try
            {
                new SkuRepository(db).UpdatePlanningFields(edited);
                saved = true;
                app.RequestStop(dialog);
            }
            catch (RetroPlannerException ex)
            {
                problem.Text = ex.Message;
                problem.Visible = true;
            }
        };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(problem, save, cancel, new Label { X = 0, Y = y + 4, Text = " " });
        fields[0].Field.SetFocus();
        app.Run(dialog);
        return saved;
    }

    private static string Text(double? v) => v is double d ? d.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;
}
