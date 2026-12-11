using System.Collections.ObjectModel;
using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Charts;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Planning;
using RetroPlanner.Engine.Forecasting;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>The latest forecast run: one row per SKU with the winning method and its score. Enter shows the detail.</summary>
internal sealed class ForecastView : Window
{
    private readonly IApplication _app;
    private readonly Database _db;
    private readonly TableView _table;
    private readonly Label _status;
    private readonly Label _empty;
    private Org _org;
    private List<SkuForecast> _rows = [];

    public ForecastView(IApplication app, Database db, Org org)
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

        _status = new Label { X = 1, Y = 0, Width = Dim.Fill(1), Text = string.Empty };
        _table = new TableView { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1), FullRowSelect = true };
        _table.Style.ExpandLastColumn = false;
        _table.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is SkuForecast f)
            {
                ForecastDetailDialog.Show(_app, _db, _org, f);
            }
        };
        _empty = new Label
        {
            X = Pos.Center(),
            Y = Pos.Center(),
            Text = "No forecast yet. Press F5 (Forecast > Run forecast) to forecast every SKU.",
            Visible = false,
        };
        var help = new Label { X = 1, Y = Pos.AnchorEnd(1), Text = "Enter: details and method override   * method set by override   ~ kept from the last run (stability rule)   F5: run again" };
        Add(_status, _table, _empty, help);
        Reload();
    }

    public void SetOrg(Org org)
    {
        _org = org;
        Reload();
    }

    public void Reload()
    {
        var repo = new ForecastRepository(_db);
        var run = repo.LatestRun(_org.Id);
        _rows = run is null ? [] : repo.Results(run.Id).ToList();
        Title = $"{_org.Name}: forecasts";
        _empty.Visible = run is null;
        _table.Visible = run is not null;
        _status.Visible = run is not null;
        if (run is null)
        {
            return;
        }

        string when = run.CreatedAtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        string stale = repo.DataChangedSince(run) ? "   ! Data changed since this run: press F5 to forecast again." : string.Empty;
        _status.Text = $"Run {when} on sales to {Period.Label(run.LastPeriod)}: {run.Skus} SKUs forecast" +
                       (run.Skipped > 0 ? $", {run.Skipped} without sales skipped" : string.Empty) + stale;

        var first = _rows.FirstOrDefault()?.Months ?? [];
        var plans = new PlanningService(_db).Build(_org).Plans.ToDictionary(p => p.Sku.Id);
        var columns = new Dictionary<string, Func<SkuForecast, object>>
        {
            ["SKU"] = f => f.SkuCode,
            ["Description"] = f => Cut(f.Description ?? string.Empty, 22),
            ["Demand"] = f => f.Class.ToString(),
            ["Method"] = f => Tournament.Name(f.Method) + (f.Overridden ? "*" : f.KeptPrevious ? "~" : string.Empty),
            ["Score"] = f => f.Score is double s ? $"{Tournament.MetricName(f.Metric)} {Tournament.FormatScore(f.Metric, s)}" : "no holdout",
            ["Conf."] = f => f.Confidence.ToString(),
            ["Safety"] = f => plans.TryGetValue(f.SkuId, out var p) && p.Result is { } r ? Num(r.Readable.SafetyStock) : string.Empty,
            ["Order"] = f => plans.TryGetValue(f.SkuId, out var p) && p.Status is PlanStatus.OrderNow or PlanStatus.Ok ? Num(p.OrderQuantity) : string.Empty,
        };
        for (int i = 0; i < Math.Min(3, first.Count); i++)
        {
            int month = i;
            columns[Period.Label(first[i].Period)] = f => Num(f.Months[month].Forecast);
        }

        columns[$"Next {run.Horizon} mo"] = f => Num(f.Months.Sum(m => m.Forecast));
        _table.Table = new EnumerableTableSource<SkuForecast>(_rows, columns);

        var low = Theme.Flag();
        _table.Style.GetOrCreateColumnStyle(5).ColorGetter = a => Equals(a.CellValue, "Low") ? low : null;
        for (int col = 6; col < columns.Count; col++)
        {
            var style = _table.Style.GetOrCreateColumnStyle(col);
            style.Alignment = Alignment.End;
            style.MinWidth = 9;
        }

        _table.Update();
    }

    public string? SelectedSkuCode => Selected()?.SkuCode;

    private SkuForecast? Selected() =>
        _table.Value?.SelectedCell is { } cell && cell.Y >= 0 && cell.Y < _rows.Count ? _rows[cell.Y] : null;

    internal static string Num(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "~";
}

/// <summary>One SKU's forecast: why the method won, every candidate's score, the months and their range.</summary>
internal static class ForecastDetailDialog
{
    /// <summary>Rows the chart takes at the top of the dialog: bars, axis and month labels.</summary>
    private const int ChartHeight = 11;

    /// <summary>Sales months listed in the monthly table before the forecast months.</summary>
    private const int TableSalesMonths = 12;

    public static void Show(IApplication app, Database db, Org org, SkuForecast f)
    {
        string lastSales = Period.Add(f.HistoryStart, f.HistoryMonths - 1);
        var sales = new ForecastRepository(db).SalesHistory(org.Id, f.SkuId, lastSales);
        using var dialog = new Dialog { Title = $"Forecast: {f.SkuCode}", Width = Dim.Percent(94), Height = Dim.Percent(94) };
        var chart = new ChartView(DemandChart.Months(sales, f.Months)) { X = 1, Y = 0, Width = Dim.Fill(1), Height = ChartHeight };
        var legend = new Label { X = 1, Y = ChartHeight, Width = Dim.Fill(1), Text = DemandChart.Legend };
        var lines = new ObservableCollection<string>
        {
            $"{f.SkuCode}  {f.Description}",
            $"Demand: {f.Class}   History: {f.HistoryMonths} months from {Period.Label(f.HistoryStart)}   Confidence: {f.Confidence}",
            $"Forecast error (sigma, one-step RMSE over the last 12 months): {f.Sigma:0.##}",
            string.Empty,
        };
        foreach (string l in Dialogs.Wrap(f.Explanation, 100).Split(Environment.NewLine))
        {
            lines.Add(l);
        }

        if (new AiStore(db).LatestBySku(org.Id).TryGetValue(f.SkuCode, out var ai))
        {
            lines.Add(string.Empty);
            lines.Add($"Latest AI advice ({ai.Connection}, {ai.AtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}; advice only, not applied):");
            foreach (string l in Dialogs.Wrap(ai.Insight.Advice, 100).Split(Environment.NewLine))
            {
                lines.Add("  " + l);
            }

            if (ai.Insight.SuggestedOrder is not null || ai.Insight.ExtraSafetyStock is not null)
            {
                lines.Add($"  AI suggested order: {(ai.Insight.SuggestedOrder is double o ? o.ToString("#,0", CultureInfo.InvariantCulture) : "-")}" +
                          $"   AI extra safety stock: {(ai.Insight.ExtraSafetyStock is double x ? x.ToString("#,0", CultureInfo.InvariantCulture) : "-")}");
            }

            foreach (string a in ai.Insight.Assumptions)
            {
                lines.Add($"  Assumption: {a}");
            }
        }

        var skuNotes = new NoteRepository(db).ForSku(org.Id, f.SkuCode);
        if (skuNotes.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Notes:");
            foreach (var n in skuNotes)
            {
                string label = n.IsSkuNote ? "SKU" : Period.Label(n.Period);
                string text = n.Text.Replace('\n', ' ');
                foreach (string l in Dialogs.Wrap($"{label}: {text}", 100).Split(Environment.NewLine))
                {
                    lines.Add("  " + l);
                }
            }
        }

        if (f.Scores.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add($"Holdout test on the last {f.HoldoutMonths} months ({Tournament.MetricName(f.Metric)}, lower is better):");
            foreach (var s in f.Scores.OrderBy(s => s.Score))
            {
                var m = Enum.Parse<ForecastMethod>(s.Method);
                string mark = m == f.Method ? " <- used" : string.Empty;
                lines.Add($"  {Tournament.Name(m),-14} {Tournament.FormatScore(f.Metric, s.Score),9}   {Params(m, s.Parameters)}{mark}");
            }
        }

        lines.Add(string.Empty);
        lines.Add($"Parameters re-tuned on all {f.HistoryMonths} months: {Params(f.Method, f.Parameters)}");
        lines.Add(string.Empty);
        lines.Add($"{"Month",-10} {"Sales",10} {"Avg/month",10} {"Range low",10} {"Range high",11}");
        foreach (var (period, qty) in sales.TakeLast(TableSalesMonths))
        {
            lines.Add($"{Period.Label(period),-10} {qty,10:#,0.#}");
        }

        foreach (var m in f.Months)
        {
            lines.Add($"{Period.Label(m.Period),-10} {string.Empty,10} {m.Forecast,10:#,0.#} {m.Low,10:#,0.#} {m.High,11:#,0.#}");
        }

        lines.Add(string.Empty);
        lines.Add("Avg/month is the average expected sales, so it can have a decimal; orders are always whole units.");
        lines.Add("The range is forecast +/- z x sigma x sqrt(month ahead), with z from the SKU's service level.");

        var list = new ListView { X = 1, Y = ChartHeight + 1, Width = Dim.Fill(1), Height = Dim.Fill(3) };
        list.SetSource(lines);
        var method = Dialogs.Button("_Method override...");
        var close = Dialogs.Button("_Close");
        method.X = 1;
        method.Y = Pos.AnchorEnd(2);
        close.X = Pos.Right(method) + 2;
        close.Y = Pos.AnchorEnd(2);
        method.Accepting += (_, e) =>
        {
            e.Handled = true;
            ChooseOverride(app, db, org, f);
        };
        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(chart, legend, list, method, close);
        list.SetFocus();
        app.Run(dialog);
    }

    private static void ChooseOverride(IApplication app, Database db, Org org, SkuForecast f)
    {
        var sku = new SkuRepository(db).List(org.Id).FirstOrDefault(s => s.Id == f.SkuId);
        if (sku is null)
        {
            Dialogs.Error(app, "That SKU no longer exists.");
            return;
        }

        var options = new List<ForecastMethod?> { null };
        options.AddRange(Enum.GetValues<ForecastMethod>().Cast<ForecastMethod?>());
        var labels = new ObservableCollection<string>(options.Select(o => o is ForecastMethod m ? Tournament.Name(m) : "Automatic (best holdout score)"));
        int current = Math.Max(0, options.FindIndex(o => o?.ToString() == sku.MethodOverride));

        using var dialog = new Dialog { Title = $"Method for {f.SkuCode}", Width = 60, Height = 19 };
        var hint = new Label
        {
            X = 2,
            Y = 1,
            Text = Dialogs.Wrap("Applies from the next forecast run. A method that cannot run for this SKU (for example Holt-Winters with under 30 months) is ignored and the best one is used.", 54),
        };
        var list = new ListView { X = 2, Y = 5, Width = Dim.Fill(2), Height = Dim.Fill(3) };
        list.SetSource(labels);
        list.SelectedItem = current;
        bool chosen = false;
        void Pick()
        {
            chosen = true;
            app.RequestStop(dialog);
        }

        list.Accepting += (_, e) => { e.Handled = true; Pick(); };
        var ok = Dialogs.Button("_OK");
        var cancel = Dialogs.Button("_Cancel");
        ok.X = 2;
        ok.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(ok) + 2;
        cancel.Y = Pos.AnchorEnd(2);
        ok.Accepting += (_, e) => { e.Handled = true; Pick(); };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(hint, list, ok, cancel);
        list.SetFocus();
        app.Run(dialog);

        if (chosen && list.SelectedItem is int i && i >= 0 && i < options.Count)
        {
            try
            {
                new SkuRepository(db).SetMethodOverride(org.Id, f.SkuId, options[i]?.ToString());
                Dialogs.Alert(app, "Method override", $"{f.SkuCode}: {labels[i]}. Run the forecast again (F5) to apply it.");
            }
            catch (RetroPlannerException ex)
            {
                Dialogs.Error(app, ex.Message);
            }
        }
    }

    internal static string Params(ForecastMethod m, IReadOnlyList<double> p) => ForecastText.Parameters(m, p);
}
