using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// Small dialogs drawn with plain [ Text ] buttons. The library's own message boxes use
/// glyphs that classic console fonts cannot draw, so these are used instead.
/// </summary>
internal static class Dialogs
{
    public static Button Button(string text, int x = 0, int y = 0) => new()
    {
        Text = $"[ {text} ]",
        NoDecorations = true,
        ShadowStyle = ShadowStyles.None,
        X = x,
        Y = y,
    };

    /// <summary>A row of buttons centred at the bottom of a dialog. Returns the index chosen, or null for Esc.</summary>
    public static int? Choose(IApplication app, string title, string message, params string[] buttons)
    {
        var body = new Label { X = 2, Y = 1, Text = message };
        using var dialog = new Dialog { Title = title, Width = Dim.Auto(minimumContentDim: 40), Height = Dim.Auto() };
        dialog.Add(body);

        int? chosen = null;
        var row = new View { X = Pos.Center(), Y = Pos.Bottom(body) + 1, Width = Dim.Auto(), Height = 1, CanFocus = true };
        View? previous = null;
        for (int i = 0; i < buttons.Length; i++)
        {
            int index = i;
            var b = Button(buttons[i]);
            b.X = previous is null ? 0 : Pos.Right(previous) + 2;
            b.Accepting += (_, e) =>
            {
                e.Handled = true;
                chosen = index;
                app.RequestStop(dialog);
            };
            row.Add(b);
            previous = b;
        }

        dialog.Add(row, new Label { X = 0, Y = Pos.Bottom(row), Text = " " });
        row.SubViews.First().SetFocus();
        app.Run(dialog);
        return chosen;
    }

    public static void Alert(IApplication app, string title, string message) => Choose(app, title, message, "_OK");

    public static void Error(IApplication app, string message) => Choose(app, "Problem", message, "_OK");

    public static bool Confirm(IApplication app, string title, string message, string yes = "_Yes", string no = "_No") =>
        Choose(app, title, message, yes, no) == 0;

    /// <summary>Asks for one line of text. Returns null if cancelled.</summary>
    public static string? Prompt(IApplication app, string title, string label, string initial = "", int width = 40)
    {
        // Wide enough for the label, the field and the two buttons.
        int inner = Math.Max(Math.Max(width, label.Length), 24);
        using var dialog = new Dialog { Title = title, Width = inner + 8, Height = Dim.Auto() };
        var caption = new Label { X = 2, Y = 1, Text = label };
        var field = new TextField { X = 2, Y = 2, Width = width, Text = initial };
        string? result = null;
        var ok = Button("_OK", 0, 0);
        var cancel = Button("_Cancel", 0, 0);
        ok.X = Pos.Center() - 9;
        ok.Y = 4;
        cancel.X = Pos.Right(ok) + 2;
        cancel.Y = 4;
        ok.Accepting += (_, e) =>
        {
            e.Handled = true;
            result = field.Text;
            app.RequestStop(dialog);
        };
        cancel.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(dialog);
        };
        field.Accepting += (_, e) =>
        {
            e.Handled = true;
            result = field.Text;
            app.RequestStop(dialog);
        };
        dialog.Add(caption, field, ok, cancel, new Label { X = 0, Y = 5, Text = " " });
        field.SetFocus();
        app.Run(dialog);
        return result;
    }

    /// <summary>Wraps text to a width, keeping existing line breaks.</summary>
    public static string Wrap(string text, int width)
    {
        var lines = new List<string>();
        foreach (string paragraph in text.Replace("\r", string.Empty).Split('\n'))
        {
            string line = string.Empty;
            foreach (string word in paragraph.Split(' '))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(line);
                    line = word;
                }
                else
                {
                    line = line.Length == 0 ? word : line + " " + word;
                }
            }

            lines.Add(line);
        }

        return string.Join(Environment.NewLine, lines);
    }
}
