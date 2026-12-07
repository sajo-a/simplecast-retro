using RetroPlanner.Data;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// Reads and edits one note: a SKU's own note, the note on one of its sales months, or the
/// organisation's note. The whole note is shown, wrapped, so a long note can be read in full.
/// </summary>
internal static class NoteDialog
{
    private const string Hint = "Free text, any length up to 4000 characters. Enter starts a new line; Tab moves to the buttons.";

    /// <summary>Returns true if the note was saved or cleared.</summary>
    public static bool Show(IApplication app, Database db, Org org, string skuCode, string period)
    {
        var notes = new NoteRepository(db);
        string current = notes.Get(org.Id, skuCode, period) ?? string.Empty;
        string what = period.Length == 0 ? $"SKU {skuCode}" : $"SKU {skuCode}, {Period.Label(period)}";
        return Edit(app, $"Note: {what}", $"the note on {what}", Hint, current, text => notes.Set(org.Id, skuCode, period, text));
    }

    /// <summary>
    /// The organisation's own note, for example its address and where goods ship from and to.
    /// Returns true if it was saved or cleared.
    /// </summary>
    public static bool ShowOrg(IApplication app, Database db, Org org)
    {
        var repo = new OrgRepository(db);
        string current = repo.GetNote(org.Id);
        const string hint =
            "For example the address, the regions you sell to, and where suppliers ship from. It applies to every SKU\n" +
            "and is sent with every AI request (shown in the preview first). Up to 4000 characters; Tab moves to the buttons.";
        return Edit(app, $"Organisation note: {org.Name}", "the organisation note", hint, current, text => repo.SetNote(org.Id, text));
    }

    private static bool Edit(IApplication app, string title, string what, string hintText, string current, Action<string?> store)
    {
        bool saved = false;

        using var dialog = new Dialog { Title = title, Width = Dim.Percent(70), Height = Dim.Percent(70) };
        var hint = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Height = 2,
            Text = hintText,
        };
        // TextView is marked obsolete in favour of a separate editor package; it is kept
        // so the exe needs no extra dependency for a plain multi-line note.
#pragma warning disable CS0618
        var editor = new TextView
        {
            X = 1,
            Y = 3,
            Width = Dim.Fill(1),
            Height = Dim.Fill(4),
            Text = current,
            WordWrap = true,
            TabKeyAddsTab = false,
        };
#pragma warning restore CS0618
        var count = new Label { X = 1, Y = Pos.AnchorEnd(3), Width = Dim.Fill(1), Text = Count(current) };
        editor.ContentsChanged += (_, _) => count.Text = Count(editor.Text);

        var save = Dialogs.Button("_Save", 1, 0);
        save.Y = Pos.AnchorEnd(1);
        var clear = Dialogs.Button("C_lear note");
        clear.X = Pos.Right(save) + 2;
        clear.Y = Pos.AnchorEnd(1);
        var cancel = Dialogs.Button("_Cancel");
        cancel.X = Pos.Right(clear) + 2;
        cancel.Y = Pos.AnchorEnd(1);

        void Store(string? text)
        {
            try
            {
                store(text);
                saved = true;
                app.RequestStop(dialog);
            }
            catch (RetroPlannerException ex)
            {
                Dialogs.Error(app, Dialogs.Wrap(ex.Message, 60));
            }
        }

        save.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (NoteRepository.Clean(editor.Text) == NoteRepository.Clean(current))
            {
                app.RequestStop(dialog);
                return;
            }

            Store(editor.Text);
        };
        clear.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (current.Length == 0)
            {
                editor.Text = string.Empty;
                return;
            }

            if (Dialogs.Confirm(app, "Clear note", $"Delete {what}?"))
            {
                Store(null);
            }
        };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(hint, editor, count, save, clear, cancel);
        editor.SetFocus();
        app.Run(dialog);
        return saved;
    }

    private static string Count(string text)
    {
        int n = NoteRepository.Clean(text).Length;
        return n > NoteRepository.MaxLength
            ? $"{n} / {NoteRepository.MaxLength} characters - too long to save"
            : $"{n} / {NoteRepository.MaxLength} characters";
    }
}
