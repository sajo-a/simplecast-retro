using System.Collections.ObjectModel;
using System.Globalization;
using RetroPlanner.Data;
using RetroPlanner.Data.Demo;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>Choose, create, rename or delete an organisation, or load the demo company.</summary>
internal static class OrgPicker
{
    /// <summary>Returns the organisation to open, or null if the user cancelled.</summary>
    public static Org? Show(IApplication app, Database db, long? currentOrgId, bool firstRun)
    {
        var repo = new OrgRepository(db);
        List<Org> orgs = [];
        var items = new ObservableCollection<string>();
        Org? chosen = null;

        using var dialog = new Dialog { Title = "Organisations", Width = 100, Height = 23 };
        var hint = new Label
        {
            X = 2,
            Y = 1,
            Text = "Each organisation keeps its own SKUs, sales and settings.",
        };
        var list = new ListView { X = 2, Y = 3, Width = Dim.Fill(2), Height = 10 };
        list.SetSource(items);
        var details = new Label { X = 2, Y = 14, Width = Dim.Fill(2), Height = 3, Text = string.Empty };

        void Refresh(long? select)
        {
            orgs = repo.List().ToList();
            items.Clear();
            foreach (var o in orgs)
            {
                var s = repo.Stats(o.Id);
                string range = s.FirstPeriod is null ? "no sales yet" : $"{Period.Label(s.FirstPeriod)} - {Period.Label(s.LastPeriod!)}";
                items.Add($"{Trim(o.Name, 34),-34} {s.Skus,5} SKUs  {range}");
            }

            if (orgs.Count > 0)
            {
                int index = select is long id ? Math.Max(0, orgs.FindIndex(o => o.Id == id)) : 0;
                list.SelectedItem = index;
            }

            ShowDetails();
        }

        Org? Selected() => list.SelectedItem is int i && i >= 0 && i < orgs.Count ? orgs[i] : null;

        void ShowDetails()
        {
            if (Selected() is not Org o)
            {
                details.Text = orgs.Count == 0
                    ? "No organisations yet. Choose New to start, or Demo to explore with made-up data."
                    : string.Empty;
                return;
            }

            var s = repo.Stats(o.Id);
            string last = s.LastImportUtc is DateTime t ? t.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) : "never";
            details.Text = $"Dates {(o.DateOrder == DateOrder.DayFirst ? "DD/MM" : "MM/DD")} · default lead time {o.DefaultLeadTimeDays:0.#} days · " +
                           $"service level {o.DefaultServiceLevel:P1}{Environment.NewLine}{s.SalesMonths} SKU-months of sales · last import {last}" +
                           Environment.NewLine + NotePreview(repo.GetNote(o.Id));
        }

        list.ValueChanged += (_, _) => ShowDetails();

        void Open()
        {
            if (Selected() is Org o)
            {
                chosen = o;
                app.RequestStop(dialog);
            }
        }

        list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Open();
        };

        var open = Dialogs.Button("_Open", 2, 18);
        var add = Dialogs.Button("_New...");
        var rename = Dialogs.Button("_Rename...");
        var note = Dialogs.Button("No_te...");
        var delete = Dialogs.Button("_Delete...");
        var demo = Dialogs.Button("De_mo");
        var close = Dialogs.Button(firstRun ? "E_xit" : "_Cancel");
        View previous = open;
        foreach (var b in new[] { add, rename, note, delete, demo, close })
        {
            b.X = Pos.Right(previous) + 2;
            b.Y = 18;
            previous = b;
        }

        open.Accepting += (_, e) => { e.Handled = true; Open(); };
        add.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Dialogs.Prompt(app, "New organisation", "Name:") is string name)
            {
                Try(app, () => Refresh(repo.Create(name).Id));
            }
        };
        rename.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is Org o && Dialogs.Prompt(app, "Rename organisation", "New name:", o.Name) is string name)
            {
                Try(app, () =>
                {
                    repo.Rename(o.Id, name);
                    Refresh(o.Id);
                });
            }
        };
        note.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is Org o && NoteDialog.ShowOrg(app, db, o))
            {
                Refresh(o.Id);
            }
        };
        delete.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is not Org o)
            {
                return;
            }

            var s = repo.Stats(o.Id);
            string message = Dialogs.Wrap(
                $"Delete '{o.Name}' with its {s.Skus} SKUs, {s.SalesMonths} SKU-months of sales and import history?\n\nThis cannot be undone.", 60);
            if (Dialogs.Confirm(app, "Delete organisation", message, "_Delete", "_Keep"))
            {
                Try(app, () =>
                {
                    repo.Delete(o.Id);
                    Refresh(null);
                });
            }
        };
        demo.Accepting += (_, e) =>
        {
            e.Handled = true;
            Try(app, () => Refresh(DemoCompany.Load(db).Id));
        };
        close.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(dialog);
        };

        dialog.Add(hint, list, details, open, add, rename, note, delete, demo, close);
        Refresh(currentOrgId);
        (orgs.Count > 0 ? (View)list : add).SetFocus();
        app.Run(dialog);
        return chosen;
    }

    private static string NotePreview(string note) =>
        note.Length == 0 ? "No organisation note. Note... can add the address and where goods ship from and to." : "Note: " + NoteRepository.Preview(note, 80);

    private static string Trim(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "~";

    private static void Try(IApplication app, Action action)
    {
        try
        {
            action();
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(app, Dialogs.Wrap(ex.Message, 60));
        }
    }
}
