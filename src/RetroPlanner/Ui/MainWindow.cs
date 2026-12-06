using RetroPlanner.Data;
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
                new MenuItem("E_xit", Key.X.WithAlt, Quit),
            ]),
            new MenuBarItem("_Help",
            [
                new MenuItem("_About...", Key.F1, ShowAbout),
            ]),
        ]);

        var status = new StatusBar(
        [
            new Shortcut(Key.F1, "Help", ShowAbout) { BindKeyToApplication = true },
            new Shortcut(Key.F3, "Import sales", () => Import(ImportKind.Sales)) { BindKeyToApplication = true },
            new Shortcut(Key.F6, "Organisation", SwitchOrg) { BindKeyToApplication = true },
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
            Add(_skus);
            _skus.SetFocus();
        }
        else
        {
            _skus.SetOrg(org);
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
        }
    }

    private void ShowLog()
    {
        if (_org is not null && ImportLogDialog.Show(_app, _db, _org))
        {
            _skus?.Reload();
        }
    }

    private void ShowAbout() => AboutDialog.Show(_app);

    private void Quit() => _app.RequestStop();
}
