using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Forecasts;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// The desktop: menu bar on top, the SKU master in the blue work area, F-key bar at the
/// bottom. Only keys whose features exist are shown, so the bar never offers a dead key.
/// </summary>
internal sealed class MainWindow : Runnable
{
    private readonly IApplication _app;
    private readonly Database _db;
    private Org? _org;
    private SkuMasterView? _skus;
    private ForecastView? _forecasts;
    private ReorderView? _reorder;

    public MainWindow(IApplication app, Database db)
    {
        _app = app;
        _db = db;
        MenuBar.DefaultKey = Key.F10; // F9 is kept free for Export.
        Title = AppInfo.Name;
        Width = Dim.Fill();
        Height = Dim.Fill();
        BorderStyle = LineStyle.None;
        SchemeName = Theme.Desktop;

        var menu = new MenuBar(
        [
            new MenuBarItem("_File",
            [
                new MenuItem("_Switch organisation...", Key.F6, SwitchOrg),
                new MenuItem("Import S_KU master...", Key.Empty, () => Import(ImportKind.Sku)),
                new MenuItem("_Import sales...", Key.F3, () => Import(ImportKind.Sales)),
                new MenuItem("Import _log...", Key.Empty, ShowLog),
                new MenuItem("_Export to Excel...", Key.F9, Export),
                new MenuItem("E_xit", Key.X.WithAlt, Quit),
            ]),
            new MenuBarItem("_View",
            [
                new MenuItem("_SKU master", Key.F2, ShowSkus),
                new MenuItem("_Forecasts", Key.F7, ShowForecasts),
                new MenuItem("_Reorder list", Key.F8, ShowReorder),
            ]),
            new MenuBarItem("F_orecast",
            [
                new MenuItem("_Run forecast...", Key.F5, RunForecast),
            ]),
            new MenuBarItem("_Help",
            [
                new MenuItem("_About...", Key.F1, ShowAbout),
            ]),
        ]);

        var status = new StatusBar(
        [
            new Shortcut(Key.F1, "Help", ShowAbout) { BindKeyToApplication = true },
            new Shortcut(Key.F2, "SKUs", ShowSkus) { BindKeyToApplication = true },
            new Shortcut(Key.F3, "Import", () => Import(ImportKind.Sales)) { BindKeyToApplication = true },
            new Shortcut(Key.F5, "Forecast", RunForecast) { BindKeyToApplication = true },
            new Shortcut(Key.F6, "Org", SwitchOrg) { BindKeyToApplication = true },
            new Shortcut(Key.F7, "Results", ShowForecasts) { BindKeyToApplication = true },
            new Shortcut(Key.F8, "Reorder", ShowReorder) { BindKeyToApplication = true },
            new Shortcut(Key.F9, "Export", Export) { BindKeyToApplication = true },
            new Shortcut(Key.F10, "Menu", () => menu.InvokeCommand(Command.HotKey)),
            new Shortcut(Key.X.WithAlt, "Exit", Quit) { BindKeyToApplication = true },
        ]);

        Add(menu, status);
        IsRunningChanged += (_, e) =>
        {
            if (e.Value && _org is null)
            {
                // Ask for an organisation once the desktop is on screen.
                _app.Invoke(() => ChooseOrg(firstRun: true));
            }
        };
    }

    private void ChooseOrg(bool firstRun)
    {
        var org = OrgPicker.Show(_app, _db, _org?.Id, firstRun);
        if (org is null)
        {
            if (_org is null)
            {
                Quit();
                return;
            }

            // The current organisation may have been renamed or deleted in the picker.
            try
            {
                org = new OrgRepository(_db).Get(_org.Id);
            }
            catch (RetroPlannerException)
            {
                _org = null;
                ChooseOrg(firstRun: true);
                return;
            }
        }

        _org = org;
        Title = $"{AppInfo.ShortName} - {org.Name}";
        if (_skus is null)
        {
            _skus = new SkuMasterView(_app, _db, org);
            _forecasts = new ForecastView(_app, _db, org) { Visible = false };
            _reorder = new ReorderView(_app, _db, org) { Visible = false };
            Add(_skus, _forecasts, _reorder);
            ShowSkus();
        }
        else
        {
            _skus.SetOrg(org);
            _forecasts!.SetOrg(org);
            _reorder!.SetOrg(org);
        }
    }

    private void ShowSkus()
    {
        _skus?.Reload();
        ShowOnly(_skus);
    }

    private void ShowForecasts()
    {
        _forecasts?.Reload();
        ShowOnly(_forecasts);
    }

    private void ShowReorder()
    {
        _reorder?.Reload();
        ShowOnly(_reorder);
        _reorder?.FocusTable();
    }

    /// <summary>Shows one work view and hides the others. Each view reloads when shown, so an edit made in one appears in the next.</summary>
    private void ShowOnly(View? view)
    {
        if (view is null)
        {
            return;
        }

        foreach (View v in new View?[] { _skus, _forecasts, _reorder }.OfType<View>())
        {
            v.Visible = v == view;
        }

        view.SetFocus();
    }

    private void Export()
    {
        if (_org is not null)
        {
            ExcelExport.Run(_app, _db, _org);
        }
    }

    private void RunForecast()
    {
        if (_org is null)
        {
            return;
        }

        string? text = Dialogs.Prompt(_app, "Run forecast",
            $"Months ahead to forecast (1 to {ForecastService.MaxHorizon}):", ForecastService.DefaultHorizon.ToString(CultureInfo.InvariantCulture), 12);
        if (text is null)
        {
            return;
        }

        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int horizon))
        {
            Dialogs.Error(_app, $"'{text}' is not a whole number of months.");
            return;
        }

        try
        {
            var run = new ForecastService(_db).Run(_org, horizon);
            Dialogs.Alert(_app, "Forecast complete",
                $"{run.Skus} SKUs forecast {run.Horizon} months ahead from sales to {Period.Label(run.LastPeriod)}" +
                (run.Skipped > 0 ? $"\n{run.Skipped} SKUs without sales were skipped." : string.Empty) +
                $"\nTook {run.Seconds:0.0} seconds.");
            ShowForecasts();
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(_app, Dialogs.Wrap(ex.Message, 60));
        }
    }

    private void SwitchOrg() => ChooseOrg(firstRun: false);

    private void Import(ImportKind kind)
    {
        if (_org is null)
        {
            return;
        }

        if (ImportWizard.Run(_app, _db, _org, kind))
        {
            _skus?.Reload();
            _forecasts?.Reload();
            _reorder?.Reload();
        }
    }

    private void ShowLog()
    {
        if (_org is not null && ImportLogDialog.Show(_app, _db, _org))
        {
            _skus?.Reload();
            _forecasts?.Reload();
            _reorder?.Reload();
        }
    }

    private void ShowAbout() => AboutDialog.Show(_app);

    private void Quit() => _app.RequestStop();
}
