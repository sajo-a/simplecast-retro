using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Export;
using RetroPlanner.Data.Planning;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// F8: SKUs at or below their reorder point, fewest days of cover first, with the order to
/// place. Enter edits the SKU (on hand, on order, lead time...) and the plan updates at once.
/// </summary>
internal sealed class ReorderView : Window
{
    private readonly IApplication _app;
    private readonly Database _db;
    private readonly TableView _table;
    private readonly Label _status;
    private readonly Label _empty;
    private readonly CheckBox _all;
    private Org _org;
    private List<SkuPlan> _rows = [];

    public ReorderView(IApplication app, Database db, Org org)
    {
        _app = app;
        _db = db;
        _org = org;
        X = 0;
        Y = 1;
        Width = Dim.Fill();
        Height = Dim.Fill(1);
        BorderStyle = LineStyle.Double;
        SchemeName = Theme.Desktop;

        _status = new Label { X = 1, Y = 0, Width = Dim.Fill(30), Text = string.Empty };
        _all = new CheckBox { X = Pos.AnchorEnd(28), Y = 0, Text = "Show _all forecast SKUs" };
        _all.ValueChanged += (_, _) =>
        {
            Reload();
            FocusTable();
        };
        _table = new TableView { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1), FullRowSelect = true };
        _table.Style.ExpandLastColumn = false;
        _table.Accepting += (_, e) =>
        {
            e.Handled = true;
            Edit();
        };
        _table.KeyDown += (_, key) =>
        {
            if (key == Key.C || key == Key.C.WithShift)
            {
                key.Handled = true;
                ShowChart();
            }
        };
        _empty = new Label { X = Pos.Center(), Y = Pos.Center(), Text = string.Empty, Visible = false };
        var help = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(1),
            Text = "Enter: edit SKU   C: chart and AI advice   F12: ask AI   AI columns = latest AI advice, never applied   yellow = organisation default",
        };
        Add(_status, _all, _table, _empty, help);
        Reload();
    }

    /// <summary>Puts the cursor on the table, so Enter and the arrow keys work at once.</summary>
    public void FocusTable()
    {
        if (_table.Visible)
        {
            _table.SetFocus();
        }
    }

    public void SetOrg(Org org)
    {
        _org = org;
        Reload();
    }

    public void Reload()
    {
        var snapshot = new PlanningService(_db).Build(_org);
        bool all = _all.Value == CheckState.Checked;
        Title = $"{_org.Name}: reorder list";

        if (snapshot.Run is null)
        {
            Show(false, "No forecast yet. Press F5 to forecast, then the reorder list is worked out from it.");
            return;
        }

        _rows = all
            ? snapshot.ReorderList.Concat(snapshot.Plans.Where(p => p.Status != PlanStatus.OrderNow)).ToList()
            : snapshot.ReorderList.ToList();

        string stale = snapshot.DataChanged ? "   ! Data changed since the forecast: press F5 first." : string.Empty;
        var notes = new List<string> { $"{snapshot.Count(PlanStatus.OrderNow)} to order now" };
        if (snapshot.Count(PlanStatus.NoStockCount) > 0)
        {
            notes.Add($"{snapshot.Count(PlanStatus.NoStockCount)} without a stock count");
        }

        if (snapshot.Count(PlanStatus.ForecastTooShort) > 0)
        {
            notes.Add($"{snapshot.Count(PlanStatus.ForecastTooShort)} need a longer forecast");
        }

        if (snapshot.Count(PlanStatus.NoDemand) > 0)
        {
            notes.Add($"{snapshot.Count(PlanStatus.NoDemand)} with no forecast demand");
        }

        _status.Text = $"From the forecast on sales to {Period.Label(snapshot.Run.LastPeriod)}, review every {_org.ReviewPeriodMonths:0.#} month(s): " +
                       string.Join(", ", notes) + stale;

        if (_rows.Count == 0)
        {
            Show(true, "Nothing is at or below its reorder point. Tick 'Show all forecast SKUs' to see every plan.");
            return;
        }

        Show(true, null);
        var columns = new Dictionary<string, Func<SkuPlan, object>>
        {
            ["SKU"] = p => p.Sku.Code,
            ["Description"] = p => Cut(p.Sku.Description ?? string.Empty, 24),
            ["Status"] = p => ExportBuilder.StatusText(p),
            ["On hand"] = p => p.Sku.OnHand is double oh ? Num(oh) : "none",
            ["On order"] = p => Num(p.Sku.OnOrder ?? 0),
            ["Lead time"] = p => $"{p.LeadTimeDays:0.#} d",
            ["Service"] = p => $"{p.ServiceLevel * 100:0.##}%",
            ["Safety"] = p => p.Result is { } r ? Num(r.Readable.SafetyStock) : string.Empty,
            ["Reorder pt"] = p => p.Result is { } r ? Num(r.Readable.ReorderPoint) : string.Empty,
            ["Cover"] = p => Cover(p),
            ["Order"] = p => p.Status is PlanStatus.OrderNow or PlanStatus.Ok ? Num(p.OrderQuantity) : string.Empty,
            ["MOQ/pack"] = p => Rounding(p.Sku),
        };

        // The latest AI advice sits beside the calculated plan; it never changes it.
        var ai = new AiStore(_db).LatestBySku(_org.Id);
        if (ai.Count > 0)
        {
            columns["AI order"] = p => ai.TryGetValue(p.Sku.Code, out var a) ? (a.Insight.SuggestedOrder is double d ? Num(d) : "-") : string.Empty;
            columns["AI +safety"] = p => ai.TryGetValue(p.Sku.Code, out var a) ? (a.Insight.ExtraSafetyStock is double d ? Num(d) : "-") : string.Empty;
        }

        _table.Table = new EnumerableTableSource<SkuPlan>(_rows, columns);

        var yellow = Theme.Flag();
        var red = Theme.Alert();
        Scheme? Row(int row, Func<SkuPlan, bool> test, Scheme scheme) =>
            row >= 0 && row < _rows.Count && test(_rows[row]) ? scheme : null;

        _table.Style.GetOrCreateColumnStyle(2).ColorGetter = a => Row(a.RowIndex, p => p.Status == PlanStatus.OrderNow, red)
                                                                   ?? Row(a.RowIndex, p => p.Status is PlanStatus.NoStockCount or PlanStatus.ForecastTooShort, yellow);
        _table.Style.GetOrCreateColumnStyle(3).ColorGetter = a => Row(a.RowIndex, p => p.Sku.OnHand is null, yellow);
        _table.Style.GetOrCreateColumnStyle(5).ColorGetter = a => Row(a.RowIndex, p => p.LeadTimeIsDefault, yellow);
        _table.Style.GetOrCreateColumnStyle(6).ColorGetter = a => Row(a.RowIndex, p => p.ServiceLevelIsDefault, yellow);
        for (int col = 3; col <= 10; col++)
        {
            var style = _table.Style.GetOrCreateColumnStyle(col);
            style.Alignment = Alignment.End;
            style.MinWidth = 8;
        }

        if (ai.Count > 0)
        {
            var aiScheme = Theme.Flag();
            foreach (int col in new[] { 12, 13 })
            {
                var style = _table.Style.GetOrCreateColumnStyle(col);
                style.Alignment = Alignment.End;
                style.MinWidth = 9;
                style.ColorGetter = a => Row(a.RowIndex, p => ai.ContainsKey(p.Sku.Code), aiScheme);
            }
        }

        _table.Update();
    }

    public string? SelectedSkuCode =>
        _table.Visible && _table.Value?.SelectedCell is { } cell && cell.Y >= 0 && cell.Y < _rows.Count ? _rows[cell.Y].Sku.Code : null;

    private void Show(bool hasRun, string? emptyText)
    {
        _status.Visible = hasRun;
        _all.Visible = hasRun;
        _table.Visible = emptyText is null;
        _empty.Visible = emptyText is not null;
        _empty.Text = emptyText ?? string.Empty;
    }

    private void Edit()
    {
        if (_table.Value?.SelectedCell is not { } cell || cell.Y < 0 || cell.Y >= _rows.Count)
        {
            return;
        }

        if (SkuEditDialog.Show(_app, _db, _org, _rows[cell.Y].Sku))
        {
            Reload();
        }
    }

    private void ShowChart()
    {
        if (_table.Value?.SelectedCell is { } cell && cell.Y >= 0 && cell.Y < _rows.Count)
        {
            ForecastDetailDialog.Show(_app, _db, _org, _rows[cell.Y].Forecast);
        }
    }

    private static string Cover(SkuPlan p) => p.Status switch
    {
        PlanStatus.NoStockCount or PlanStatus.ForecastTooShort => string.Empty,
        PlanStatus.NoDemand => "no demand",
        _ when p.CoverDays is double d => $"{Math.Floor(d):0} d",
        _ => $"{p.Forecast.Months.Count * 30}+ d",
    };

    private static string Rounding(Sku s)
    {
        var parts = new List<string>();
        if (s.Moq is > 0)
        {
            parts.Add($"min {Num(s.Moq.Value)}");
        }

        if (s.PackSize is > 1)
        {
            parts.Add($"x{Num(s.PackSize.Value)}");
        }

        return string.Join(" ", parts);
    }

    private static string Num(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "~";
}
