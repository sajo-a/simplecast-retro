using System.Globalization;
using RetroPlanner.Ai;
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
    private SalesView? _sales;
    private ForecastView? _forecasts;
    private ReorderView? _reorder;
    private readonly MenuItem _colours;
    private readonly IKeyStore _keys = new WindowsCredentialStore();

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

        _colours = new MenuItem(ColoursLabel(), Key.Empty, ToggleColours);
        var menu = new MenuBar(
        [
            new MenuBarItem("_File",
            [
                new MenuItem("_Switch organisation...", Key.F6, SwitchOrg),
                new MenuItem("Organisation _note...", Key.Empty, EditOrgNote),
                new MenuItem("Import S_KU master...", Key.Empty, () => Import(ImportKind.Sku)),
                new MenuItem("_Import sales...", Key.F3, () => Import(ImportKind.Sales)),
                new MenuItem("Import _log...", Key.Empty, ShowLog),
                new MenuItem("_Export to Excel...", Key.F9, Export),
                new MenuItem("E_xit", Key.X.WithAlt, Quit),
            ]),
            new MenuBarItem("_View",
            [
                new MenuItem("_SKU master", Key.F2, ShowSkus),
                new MenuItem("Sales and _notes", Key.F4, ShowSales),
                new MenuItem("_Forecasts", Key.F7, ShowForecasts),
                new MenuItem("_Reorder list", Key.F8, ShowReorder),
                _colours,
            ]),
            new MenuBarItem("F_orecast",
            [
                new MenuItem("_Run forecast...", Key.F5, RunForecast),
            ]),
            new MenuBarItem("_AI",
            [
                new MenuItem("_Ask AI about SKUs...", Key.F12, AskAi),
                new MenuItem("AI insight _history...", Key.Empty, ShowAiHistory),
                new MenuItem("AI _settings...", Key.Empty, () => AiSettingsDialog.Show(_app, _db, _keys)),
                new MenuItem("About _AI requests...", Key.Empty, () => HelpDialog.Show(_app, "AI insights")),
            ]),
            new MenuBarItem("_Help",
            [
                new MenuItem("_Help topics...", Key.F1, ShowHelp),
                new MenuItem("_Reading the chart...", Key.Empty, () => HelpDialog.Show(_app, "Reading the chart")),
                new MenuItem("_Privacy and your data...", Key.Empty, () => HelpDialog.Show(_app, "Privacy and your data")),
                new MenuItem("_About...", Key.Empty, ShowAbout),
            ]),
        ]);

        var status = new StatusBar(
        [
            new Shortcut(Key.F1, "Help", ShowHelp) { BindKeyToApplication = true },
            new Shortcut(Key.F2, "SKUs", ShowSkus) { BindKeyToApplication = true },
            new Shortcut(Key.F3, "Import", () => Import(ImportKind.Sales)) { BindKeyToApplication = true },
            new Shortcut(Key.F4, "Sales", ShowSales) { BindKeyToApplication = true },
            new Shortcut(Key.F5, "Forecast", RunForecast) { BindKeyToApplication = true },
            new Shortcut(Key.F6, "Org", SwitchOrg) { BindKeyToApplication = true },
            new Shortcut(Key.F7, "Results", ShowForecasts) { BindKeyToApplication = true },
            new Shortcut(Key.F8, "Reorder", ShowReorder) { BindKeyToApplication = true },
            new Shortcut(Key.F9, "Export", Export) { BindKeyToApplication = true },
            new Shortcut(Key.F10, "Menu", () => menu.InvokeCommand(Command.HotKey)),
            new Shortcut(Key.F12, "Ask AI", AskAi) { BindKeyToApplication = true },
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
            _sales = new SalesView(_app, _db, org) { Visible = false };
            _forecasts = new ForecastView(_app, _db, org) { Visible = false };
            _reorder = new ReorderView(_app, _db, org) { Visible = false };
            Add(_skus, _sales, _forecasts, _reorder);
            ShowSkus();
        }
        else
        {
            _skus.SetOrg(org);
            _sales!.SetOrg(org);
            _forecasts!.SetOrg(org);
            _reorder!.SetOrg(org);
        }
    }

    private void ShowSkus()
    {
        _skus?.Reload();
        ShowOnly(_skus);
    }

    private void ShowSales()
    {
        _sales?.Reload();
        ShowOnly(_sales);
        _sales?.FocusTable();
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

        foreach (View v in new View?[] { _skus, _sales, _forecasts, _reorder }.OfType<View>())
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

    private void EditOrgNote()
    {
        if (_org is not null)
        {
            NoteDialog.ShowOrg(_app, _db, _org);
        }
    }

    private void Import(ImportKind kind)
    {
        if (_org is null)
        {
            return;
        }

        if (ImportWizard.Run(_app, _db, _org, kind))
        {
            ReloadAll();
        }
    }

    private void ShowLog()
    {
        if (_org is not null && ImportLogDialog.Show(_app, _db, _org))
        {
            ReloadAll();
        }
    }

    private void AskAi()
    {
        if (_org is null)
        {
            return;
        }

        string? selected = (_reorder?.Visible == true ? _reorder.SelectedSkuCode : null)
                           ?? (_forecasts?.Visible == true ? _forecasts.SelectedSkuCode : null)
                           ?? (_sales?.Visible == true ? _sales.SelectedSkuCode : null)
                           ?? (_skus?.Visible == true ? _skus.SelectedSkuCode : null);
        if (AiRequestFlow.Run(_app, _db, _keys, _org, selected))
        {
            _reorder?.Reload();
        }
    }

    private void ShowAiHistory()
    {
        if (_org is not null)
        {
            AiHistoryDialog.Show(_app, _db, _org);
        }
    }

    private void ShowAbout() => AboutDialog.Show(_app);

    private void ShowHelp() => HelpDialog.Show(_app);

    private static string ColoursLabel() =>
        Theme.Mode == ColourMode.Classic ? "_High-contrast colours" : "_Classic blue colours";

    /// <summary>Switches between classic blue and high contrast, saves the choice and redraws every screen.</summary>
    private void ToggleColours()
    {
        var mode = Theme.Mode == ColourMode.Classic ? ColourMode.HighContrast : ColourMode.Classic;
        Theme.Apply(mode);
        try
        {
            new SettingsRepository(_db).Set(SettingsRepository.ColourScheme, mode.ToString());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            Dialogs.Error(_app, Dialogs.Wrap($"The colours changed but could not be saved for next time: {ex.Message}", 60));
        }

        _colours.Title = ColoursLabel();
        ReloadAll();
        SetNeedsDraw();
    }

    private void ReloadAll()
    {
        _skus?.Reload();
        _sales?.Reload();
        _forecasts?.Reload();
        _reorder?.Reload();
    }

    private void Quit() => _app.RequestStop();
}
