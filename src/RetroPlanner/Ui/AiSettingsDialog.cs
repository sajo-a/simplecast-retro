using System.Collections.ObjectModel;
using System.Globalization;
using RetroPlanner.Ai;
using RetroPlanner.Data;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// The user's own AI services: several named connections, each with its format, endpoint,
/// model and time limit. Keys go to Windows Credential Manager, never to the database.
/// </summary>
internal static class AiSettingsDialog
{
    private sealed record Preset(string Label, AiFormat Format, string Endpoint, string Model, bool LocalHttp);

    private static readonly Preset[] Presets =
    [
        new("OpenAI", AiFormat.OpenAiCompatible, "https://api.openai.com/v1/chat/completions", string.Empty, false),
        new("Azure OpenAI", AiFormat.OpenAiCompatible,
            "https://YOUR-RESOURCE.openai.azure.com/openai/deployments/YOUR-DEPLOYMENT/chat/completions?api-version=2024-10-21", string.Empty, false),
        new("Google Gemini", AiFormat.OpenAiCompatible, "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions", string.Empty, false),
        new("xAI Grok", AiFormat.OpenAiCompatible, "https://api.x.ai/v1/chat/completions", string.Empty, false),
        new("OpenRouter", AiFormat.OpenAiCompatible, "https://openrouter.ai/api/v1/chat/completions", string.Empty, false),
        new("Anthropic Claude", AiFormat.AnthropicMessages, "https://api.anthropic.com/v1/messages", "claude-opus-5-5", false),
        new("Ollama on this computer", AiFormat.OpenAiCompatible, "http://localhost:11434/v1/chat/completions", string.Empty, true),
        new("LM Studio on this computer", AiFormat.OpenAiCompatible, "http://localhost:1234/v1/chat/completions", string.Empty, true),
    ];

    public static void Show(IApplication app, Database db, IKeyStore keys)
    {
        var store = new AiStore(db);
        var connections = store.Connections().ToList();
        AiConnection? current = null;

        using var dialog = new Dialog { Title = "AI settings: your own AI services", Width = Dim.Percent(92), Height = Dim.Percent(90) };

        var names = new ObservableCollection<string>();
        var list = new ListView { X = 1, Y = 1, Width = 28, Height = 14 };
        list.SetSource(names);
        dialog.Add(new Label { X = 1, Y = 0, Text = "Connections" }, list);
        var add = Dialogs.Button("_New", 1, 16);
        var delete = Dialogs.Button("_Delete");
        delete.X = Pos.Right(add) + 1;
        delete.Y = 16;
        dialog.Add(add, delete);

        const int fx = 55;
        int y = 1;
        TextField Field(string label, int width)
        {
            var f = new TextField { X = fx, Y = y, Width = width };
            dialog.Add(new Label { X = 32, Y = y, Text = label }, f);
            y++;
            return f;
        }

        var name = Field("Name", 30);
        var presetButton = Dialogs.Button("Fill _in for...", fx, y);
        dialog.Add(new Label { X = 32, Y = y, Text = "Service" }, presetButton);
        y++;
        dialog.Add(new Label { X = 32, Y = y, Text = "Format" });
        var formats = new ListView { X = fx, Y = y, Width = 30, Height = 2 };
        formats.SetSource(new ObservableCollection<string>(["OpenAI-compatible", "Anthropic Messages"]));
        dialog.Add(formats);
        y += 3;
        var endpoint = Field("Endpoint", 50);
        var model = Field("Model", 30);
        var apiVersion = Field("API version", 12);
        dialog.Add(new Label { X = fx + 14, Y = y - 1, Text = $"Anthropic only; blank uses {AiConnection.DefaultAnthropicVersion}" });
        var key = Field("Key", 30);
        key.Secret = true;
        var keyState = new Label { X = fx, Y = y, Width = Dim.Fill(1), Text = " " };
        dialog.Add(keyState);
        y++;
        var localHttp = new CheckBox { X = fx, Y = y, Text = "Allow http on this computer (Ollama, LM Studio)" };
        dialog.Add(localHttp);
        y++;
        var timeout = Field("Time limit (seconds)", 6);
        dialog.Add(new Label { X = fx + 8, Y = y - 1, Text = $"{AiConnection.MinTimeoutSeconds} to {AiConnection.MaxTimeoutSeconds}; bounds the whole request" });

        var problem = new Label { X = 32, Y = y + 1, Width = Dim.Fill(1), Height = 2, Text = " ", SchemeName = "Error", Visible = false };
        var save = Dialogs.Button("_Save", 32, y + 3);
        var close = Dialogs.Button("_Close");
        close.X = Pos.Right(save) + 2;
        close.Y = y + 3;
        dialog.Add(problem, save, close);
        dialog.Add(new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(3),
            Width = Dim.Fill(1),
            Text = "Keys are kept in Windows Credential Manager, not in the database. RetroPlanner connects to the endpoint\n" +
                   "only when you press Send on the preview of an AI request. An AI service without web tools has no live\n" +
                   "weather or news: it can only use your notes, the figures and its general knowledge.",
        });

        void Fill(AiConnection? c)
        {
            current = c;
            problem.Visible = false;
            name.Text = c?.Name ?? string.Empty;
            formats.SelectedItem = c?.Format == AiFormat.AnthropicMessages ? 1 : 0;
            endpoint.Text = c?.Endpoint ?? string.Empty;
            model.Text = c?.Model ?? string.Empty;
            apiVersion.Text = c?.ApiVersion ?? string.Empty;
            key.Text = string.Empty;
            localHttp.Value = c?.AllowLocalHttp == true ? CheckState.Checked : CheckState.UnChecked;
            timeout.Text = (c?.TimeoutSeconds ?? AiConnection.DefaultTimeoutSeconds).ToString(CultureInfo.InvariantCulture);
            ShowKeyState();
            delete.Enabled = c is not null;
        }

        void ShowKeyState()
        {
            bool saved = false;
            if (current is not null)
            {
                try
                {
                    saved = keys.Get(current.Id) is not null;
                }
                catch (RetroPlannerException ex)
                {
                    keyState.Text = ex.Message;
                    return;
                }
            }

            keyState.Text = saved
                ? "A key is saved. Leave blank to keep it; type to replace it."
                : "No key saved. A service on this computer may not need one.";
        }

        void Reload(long? select)
        {
            connections = store.Connections().ToList();
            names.Clear();
            foreach (var c in connections)
            {
                names.Add(c.Name);
            }

            int index = select is long id ? connections.FindIndex(c => c.Id == id) : -1;
            if (index >= 0)
            {
                list.SelectedItem = index;
                Fill(connections[index]);
            }
            else
            {
                Fill(null);
            }
        }

        list.ValueChanged += (_, _) =>
        {
            if (list.SelectedItem is int i && i >= 0 && i < connections.Count && connections[i].Id != current?.Id)
            {
                Fill(connections[i]);
            }
        };

        add.Accepting += (_, e) =>
        {
            e.Handled = true;
            Fill(null);
            name.SetFocus();
        };

        presetButton.Accepting += (_, e) =>
        {
            e.Handled = true;
            int? pick = Pick(app, "Fill in for", Presets.Select(p => p.Label).ToList());
            if (pick is int i)
            {
                var p = Presets[i];
                formats.SelectedItem = p.Format == AiFormat.AnthropicMessages ? 1 : 0;
                endpoint.Text = p.Endpoint;
                if (p.Format != AiFormat.AnthropicMessages)
                {
                    apiVersion.Text = string.Empty;
                }

                if (p.Model.Length > 0 || model.Text.Length == 0)
                {
                    model.Text = p.Model;
                }

                localHttp.Value = p.LocalHttp ? CheckState.Checked : CheckState.UnChecked;
                if (name.Text.Trim().Length == 0)
                {
                    name.Text = p.Label;
                }

                (p.Model.Length == 0 ? model : endpoint).SetFocus();
            }
        };

        delete.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (current is null || !Dialogs.Confirm(app, "Delete connection", $"Delete '{current.Name}' and its saved key?"))
            {
                return;
            }

            try
            {
                keys.Delete(current.Id);
                store.Delete(current.Id);
                Reload(null);
            }
            catch (RetroPlannerException ex)
            {
                Dialogs.Error(app, Dialogs.Wrap(ex.Message, 60));
            }
        };

        save.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (!int.TryParse(timeout.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
            {
                seconds = -1;
            }

            var edited = new AiConnection(
                current?.Id ?? 0, name.Text, formats.SelectedItem == 1 ? AiFormat.AnthropicMessages : AiFormat.OpenAiCompatible,
                endpoint.Text, model.Text, localHttp.Value == CheckState.Checked, seconds, apiVersion.Text);
            try
            {
                var saved = store.Save(edited);
                if (key.Text.Trim().Length > 0)
                {
                    keys.Set(saved.Id, key.Text.Trim());
                }

                Reload(saved.Id);
            }
            catch (RetroPlannerException ex)
            {
                problem.Text = Dialogs.Wrap(ex.Message, 68);
                problem.Visible = true;
            }
        };

        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        Reload(connections.FirstOrDefault()?.Id);
        (connections.Count == 0 ? (View)presetButton : list).SetFocus();
        app.Run(dialog);
    }

    /// <summary>A short list to choose from. Returns the index, or null for Esc.</summary>
    internal static int? Pick(IApplication app, string title, IReadOnlyList<string> items)
    {
        int? chosen = null;
        using var dialog = new Dialog { Title = title, Width = Math.Max(30, items.Max(i => i.Length) + 8), Height = items.Count + 6 };
        var list = new ListView { X = 1, Y = 1, Width = Dim.Fill(1), Height = items.Count };
        list.SetSource(new ObservableCollection<string>(items));
        list.SelectedItem = 0;
        list.Accepting += (_, e) =>
        {
            e.Handled = true;
            chosen = list.SelectedItem;
            app.RequestStop(dialog);
        };
        dialog.Add(list, new Label { X = 1, Y = Pos.AnchorEnd(2), Text = "Enter: choose   Esc: cancel" });
        list.SetFocus();
        app.Run(dialog);
        return chosen;
    }
}
