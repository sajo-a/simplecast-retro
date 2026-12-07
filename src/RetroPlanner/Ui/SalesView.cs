using System.Globalization;
using RetroPlanner.Data;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// Monthly sales totals, one row per SKU-month, with a note per month. Enter or
/// double-click reads or writes the note; A adds a note to a month with no sales row,
/// such as a coming month. Notes are kept apart from the totals, so an import or undo
/// never removes them.
/// </summary>
internal sealed class SalesView : Window
{
    private const int NoteWidth = 60;
    private readonly IApplication _app;
    private readonly Database _db;
    private readonly TableView _table;
    private readonly TextField _find;
    private readonly Label _empty;
    private Org _org;
    private List<SalesMonth> _all = [];
    private List<SalesMonth> _shown = [];

    public SalesView(IApplication app, Database db, Org org)
    {
        _app = app;
        _db = db;
        _org = org;
        Title = "Sales";
        X = 0;
        Y = 1;
        Width = Dim.Fill();
        Height = Dim.Fill(1);
        BorderStyle = LineStyle.Double;
        SchemeName = Theme.Desktop;

        var findLabel = new Label { X = 1, Y = 0, Text = "Find SKU:" };
        _find = new TextField { X = Pos.Right(findLabel) + 1, Y = 0, Width = 30 };
        _find.TextChanged += (_, _) => Filter();
        var findHint = new Label { X = Pos.Right(_find) + 2, Y = 0, Text = "code or description" };

        _table = new TableView
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            FullRowSelect = true,
        };
        _table.Style.ExpandLastColumn = false;
        _table.Accepting += (_, e) =>
        {
            e.Handled = true;
            EditNote();
        };
        _table.KeyDown += (_, key) =>
        {
            if (key == Key.A || key == Key.A.WithShift)
            {
                key.Handled = true;
                AddMonthNote();
            }
            else if (key == Key.N || key == Key.N.WithShift)
            {
                key.Handled = true;
                EditNote();
            }
        };

        _empty = new Label { X = Pos.Center(), Y = Pos.Center(), Text = string.Empty, Visible = false };
        var help = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(1),
            Text = "Enter, N or double-click: read or write the month's note   A: note for a month with no sales   Tab: Find",
        };
        Add(findLabel, _find, findHint, _table, _empty, help);
        Reload();
    }

    public void SetOrg(Org org)
    {
        _org = org;
        _find.Text = string.Empty;
        Reload();
    }

    public void Reload()
    {
        _all = new SalesRepository(_db).List(_org.Id).ToList();
        Filter();
    }

    public void FocusTable() => _table.SetFocus();

    private void Filter()
    {
        var keep = Selected();
        string find = _find.Text.Trim();
        _shown = find.Length == 0
            ? _all
            : _all.Where(m => m.SkuCode.Contains(find, StringComparison.OrdinalIgnoreCase)
                              || (m.Description?.Contains(find, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        int notes = _shown.Count(m => m.Note is not null);
        Title = $"Sales ({_shown.Count} SKU-months, {notes} with notes)";
        _empty.Text = _all.Count == 0
            ? "No sales yet. Use File > Import sales (F3)."
            : $"No SKU matches '{find}'.";
        _empty.Visible = _shown.Count == 0;
        _table.Visible = _shown.Count > 0;

        var columns = new Dictionary<string, Func<SalesMonth, object>>
        {
            ["SKU"] = m => m.SkuCode,
            ["Description"] = m => m.Description ?? string.Empty,
            ["Month"] = m => Period.Label(m.Period),
            ["Qty"] = m => m.Qty is double q ? q.ToString("#,0.##", CultureInfo.InvariantCulture) : "-",
            ["Note"] = m => NoteRepository.Preview(m.Note, NoteWidth),
        };
        _table.Table = new EnumerableTableSource<SalesMonth>(_shown, columns);
        _table.Style.GetOrCreateColumnStyle(1).MaxWidth = 30;
        var qty = _table.Style.GetOrCreateColumnStyle(3);
        qty.Alignment = Alignment.End;
        qty.MinWidth = 8;
        _table.Style.GetOrCreateColumnStyle(4).MaxWidth = NoteWidth;

        if (keep is not null && _shown.FindIndex(m => m.SkuCode == keep.SkuCode && m.Period == keep.Period) is int row and >= 0)
        {
            _table.SetSelection(0, row, false);
            _table.EnsureCursorIsVisible();
        }

        _table.Update();
    }

    public string? SelectedSkuCode => Selected()?.SkuCode;

    private SalesMonth? Selected()
    {
        if (_table.Value?.SelectedCell is { } cell && cell.Y >= 0 && cell.Y < _shown.Count)
        {
            return _shown[cell.Y];
        }

        return null;
    }

    private void EditNote()
    {
        if (Selected() is SalesMonth m && NoteDialog.Show(_app, _db, _org, m.SkuCode, m.Period))
        {
            Reload();
        }
    }

    /// <summary>A note for a month that has no sales row yet, for example an expected delivery.</summary>
    private void AddMonthNote()
    {
        string? code = Dialogs.Prompt(_app, "Note for a month", "SKU code:", Selected()?.SkuCode ?? string.Empty, 30);
        if (string.IsNullOrWhiteSpace(code))
        {
            return;
        }

        code = code.Trim();
        if (!new SkuRepository(_db).List(_org.Id).Any(s => s.Code == code))
        {
            Dialogs.Error(_app, $"SKU {code} is not in the SKU master.");
            return;
        }

        string? month = Dialogs.Prompt(_app, "Note for a month", "Month (for example 2026-12 or Dec 2026):",
            Period.Label(Period.Of(DateOnly.FromDateTime(DateTime.Today))), 20);
        if (month is null)
        {
            return;
        }

        if (!SalesRepository.TryParseMonth(month, out string period))
        {
            Dialogs.Error(_app, $"'{month}' is not a month. Type it as 2026-12 or Dec 2026.");
            return;
        }

        if (NoteDialog.Show(_app, _db, _org, code, period))
        {
            Reload();
            if (_shown.FindIndex(m => m.SkuCode == code && m.Period == period) is int row and >= 0)
            {
                _table.SetSelection(0, row, false);
                _table.EnsureCursorIsVisible();
            }
        }
    }
}
