using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using RetroPlanner.Ai;
using RetroPlanner.Data;
using RetroPlanner.Data.Ai;
using RetroPlanner.Data.Export;
using RetroPlanner.Data.Planning;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>
/// Ask AI (F12): choose SKUs and a connection, read exactly what will be sent, send it
/// while each step is shown, and see the advice beside the deterministic plan. Nothing
/// the AI says changes a figure.
/// </summary>
internal static class AiRequestFlow
{
    /// <summary>Returns true when a new insight was saved.</summary>
    public static bool Run(IApplication app, Database db, IKeyStore keys, Org org, string? selectedSku)
    {
        var store = new AiStore(db);
        if (store.Connections().Count == 0)
        {
            if (!Dialogs.Confirm(app, "Ask AI", "No AI service is set up yet.\nOpen AI settings to add your own (OpenAI, Azure, Gemini, Anthropic, Ollama...)?"))
            {
                return false;
            }

            AiSettingsDialog.Show(app, db, keys);
            if (store.Connections().Count == 0)
            {
                return false;
            }
        }

        var snapshot = new PlanningService(db).Build(org);
        if (snapshot.Run is null)
        {
            Dialogs.Error(app, "There is no forecast yet. Run the forecast first (F5).");
            return false;
        }

        var choice = Pick(app, db, org, snapshot, store.Connections(), selectedSku);
        if (choice is null)
        {
            return false;
        }

        var (codes, connection) = choice.Value;
        AiPayload payload;
        try
        {
            payload = AiPayload.Build(db, org, codes);
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(app, Dialogs.Wrap(ex.Message, 70));
            return false;
        }

        if (!Preview(app, payload, connection))
        {
            return false;
        }

        string? key;
        try
        {
            key = keys.Get(connection.Id);
        }
        catch (RetroPlannerException ex)
        {
            Dialogs.Error(app, Dialogs.Wrap(ex.Message, 70));
            return false;
        }

        var outcome = Send(app, connection, key, payload);
        if (outcome.Error is AiException error)
        {
            Dialogs.Choose(app, error.Kind == AiErrorKind.Cancelled ? "Cancelled" : "AI request failed", Dialogs.Wrap(error.Message, 72), "_OK");
            return false;
        }

        var result = outcome.Result!;
        var insight = new AiInsight(0, org.Id, payload.RunId, connection.Name, result.Model, DateTime.UtcNow,
            Math.Round(result.Seconds, 1), payload.Preview, AiClient.Scrub(result.Reply, key), result.Answer.Summary, result.Answer.Skus);
        long id = store.SaveInsight(insight);
        AiResultDialog.Show(app, db, org, store.GetInsight(id), result.Answer.Problems);
        return true;
    }

    // ------------------------------------------------------------------ choose SKUs

    private static (List<string> Codes, AiConnection Connection)? Pick(
        IApplication app, Database db, Org org, PlanningSnapshot snapshot, IReadOnlyList<AiConnection> connections, string? selectedSku)
    {
        var plans = snapshot.ReorderList.Concat(snapshot.Plans.Where(p => p.Status != PlanStatus.OrderNow)).ToList();
        var notes = new NoteRepository(db);
        var skuNotes = notes.SkuNotes(org.Id);
        var monthNoteSkus = notes.SalesNotes(org.Id).Keys.Select(k => k.SkuCode).ToHashSet(StringComparer.Ordinal);
        var marked = new HashSet<string>(StringComparer.Ordinal);
        if (selectedSku is not null && plans.Any(p => p.Sku.Code == selectedSku))
        {
            marked.Add(selectedSku);
        }

        (List<string>, AiConnection)? chosen = null;
        using var dialog = new Dialog { Title = "Ask AI: choose SKUs", Width = Dim.Percent(85), Height = Dim.Percent(85) };
        var intro = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Text = $"Space marks a SKU (up to {AiPayload.MaxSkus}). Each marked SKU's forecast, plan, last {AiPayload.SalesMonths} months of sales and notes are sent, with the organisation note.\n" +
                   "N = the SKU has notes. You will see the exact text before anything is sent.",
        };
        var rows = new ObservableCollection<string>();
        var list = new ListView { X = 1, Y = 3, Width = Dim.Fill(1), Height = Dim.Fill(connections.Count > 1 ? 9 : 5) };
        list.SetSource(rows);
        var count = new Label { X = 1, Y = Pos.Bottom(list), Width = Dim.Fill(1), Text = " " };

        string Row(SkuPlan p)
        {
            bool hasNotes = skuNotes.ContainsKey(p.Sku.Code) || monthNoteSkus.Contains(p.Sku.Code);
            return $"[{(marked.Contains(p.Sku.Code) ? "x" : " ")}] {(hasNotes ? "N" : " ")} {Cut(p.Sku.Code, 20),-20} {Cut(ExportBuilder.StatusText(p), 24),-24} {p.Sku.Description}";
        }

        void Refresh()
        {
            int? keep = list.SelectedItem;
            rows.Clear();
            foreach (var p in plans)
            {
                rows.Add(Row(p));
            }

            list.SelectedItem = keep ?? 0;
            count.Text = $"{marked.Count} of {AiPayload.MaxSkus} marked";
        }

        void Toggle()
        {
            if (list.SelectedItem is not int i || i < 0 || i >= plans.Count)
            {
                return;
            }

            string code = plans[i].Sku.Code;
            if (!marked.Remove(code))
            {
                if (marked.Count >= AiPayload.MaxSkus)
                {
                    Dialogs.Error(app, $"At most {AiPayload.MaxSkus} SKUs can be sent in one request.");
                    return;
                }

                marked.Add(code);
            }

            rows[i] = Row(plans[i]);
            count.Text = $"{marked.Count} of {AiPayload.MaxSkus} marked";
        }

        list.KeyDown += (_, key) =>
        {
            if (key == Key.Space)
            {
                key.Handled = true;
                Toggle();
            }
        };
        list.Accepting += (_, e) =>
        {
            e.Handled = true;
            Toggle();
        };

        ListView? connList = null;
        if (connections.Count > 1)
        {
            dialog.Add(new Label { X = 1, Y = Pos.AnchorEnd(6), Text = "Send to:" });
            connList = new ListView { X = 11, Y = Pos.AnchorEnd(6), Width = Dim.Fill(1), Height = Math.Min(connections.Count, 3) };
            connList.SetSource(new ObservableCollection<string>(connections.Select(c => $"{c.Name}  ({c.FormatLabel}, {c.Model})")));
            connList.SelectedItem = 0;
            dialog.Add(connList);
        }
        else
        {
            dialog.Add(new Label { X = 1, Y = Pos.AnchorEnd(4), Text = $"Send to: {connections[0].Name}  ({connections[0].FormatLabel}, {connections[0].Model})" });
        }

        var orderNow = Dialogs.Button("Mark _order-now SKUs");
        var clear = Dialogs.Button("C_lear marks");
        var next = Dialogs.Button("_Next: preview");
        var cancel = Dialogs.Button("_Cancel");
        orderNow.X = 1;
        orderNow.Y = Pos.AnchorEnd(2);
        clear.X = Pos.Right(orderNow) + 2;
        clear.Y = Pos.AnchorEnd(2);
        next.X = Pos.Right(clear) + 2;
        next.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(next) + 2;
        cancel.Y = Pos.AnchorEnd(2);

        orderNow.Accepting += (_, e) =>
        {
            e.Handled = true;
            foreach (var p in snapshot.ReorderList.Take(AiPayload.MaxSkus))
            {
                if (marked.Count < AiPayload.MaxSkus)
                {
                    marked.Add(p.Sku.Code);
                }
            }

            Refresh();
        };
        clear.Accepting += (_, e) =>
        {
            e.Handled = true;
            marked.Clear();
            Refresh();
        };
        next.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (marked.Count == 0)
            {
                Dialogs.Error(app, "Mark at least one SKU with Space.");
                return;
            }

            var conn = connections[connList?.SelectedItem ?? 0];
            chosen = (plans.Select(p => p.Sku.Code).Where(marked.Contains).ToList(), conn);
            app.RequestStop(dialog);
        };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(intro, list, count, orderNow, clear, next, cancel);
        Refresh();
        if (selectedSku is not null && plans.FindIndex(p => p.Sku.Code == selectedSku) is int at and >= 0)
        {
            list.SelectedItem = at;
        }

        list.SetFocus();
        app.Run(dialog);
        return chosen;
    }

    // ------------------------------------------------------------------ preview

    private static bool Preview(IApplication app, AiPayload payload, AiConnection connection)
    {
        bool send = false;
        string host = Uri.TryCreate(connection.Endpoint, UriKind.Absolute, out var uri) ? uri.Host : connection.Endpoint;
        using var dialog = new Dialog { Title = "Ask AI: this exact text will be sent", Width = Dim.Percent(92), Height = Dim.Percent(92) };
        var head = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Text = $"To: {connection.Name} at {host}, model {connection.Model}. {payload.SkuCodes.Count} SKU(s), {payload.Preview.Length:#,0} characters.\n" +
                   "SKU codes, descriptions, figures and notes (the organisation note too) are sent as written. The organisation name is not.",
            SchemeName = Theme.Desktop,
        };
        var list = TextList(payload.Preview, 3, 3);
        var sendButton = Dialogs.Button("_Send");
        var cancel = Dialogs.Button("_Cancel");
        sendButton.X = 1;
        sendButton.Y = Pos.AnchorEnd(2);
        cancel.X = Pos.Right(sendButton) + 2;
        cancel.Y = Pos.AnchorEnd(2);
        sendButton.Accepting += (_, e) =>
        {
            e.Handled = true;
            send = true;
            app.RequestStop(dialog);
        };
        cancel.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(head, list, sendButton, cancel);
        cancel.SetFocus();
        app.Run(dialog);
        return send;
    }

    // ------------------------------------------------------------------ send

    private sealed record Outcome(AiResult? Result, AiException? Error);

    private static Outcome Send(IApplication app, AiConnection connection, string? key, AiPayload payload)
    {
        using var cancel = new CancellationTokenSource();
        using var dialog = new Dialog { Title = $"Ask AI: {connection.Name}", Width = 70, Height = 13 };
        var steps = new Label { X = 2, Y = 1, Width = Dim.Fill(2), Height = 5, Text = string.Empty };
        var timer = new Label { X = 2, Y = 7, Width = Dim.Fill(2), Text = string.Empty };
        var stop = Dialogs.Button("_Cancel request", 2, 9);
        dialog.Add(steps, timer, stop);

        var shown = new List<string>();
        var clock = Stopwatch.StartNew();
        Outcome? outcome = null;

        void Stage(AiStage stage) => app.Invoke(() =>
        {
            string text = stage switch
            {
                AiStage.Sending => "Sending to AI",
                AiStage.Connected => "AI connection successful",
                AiStage.Awaiting => "Awaiting AI response",
                _ => "Processing AI response",
            };
            shown.Add($"{clock.Elapsed.TotalSeconds,5:0.0} s  {text}");
            steps.Text = string.Join("\n", shown.TakeLast(5));
        });

        object? tick = app.AddTimeout(TimeSpan.FromMilliseconds(250), () =>
        {
            timer.Text = $"Elapsed {clock.Elapsed.TotalSeconds:0} s of the {connection.TimeoutSeconds} s limit.";
            return outcome is null;
        });

        var task = Task.Run(async () =>
        {
            try
            {
                var r = await new AiClient().AskAsync(connection, key, payload, new InvokeProgress(Stage), cancel.Token);
                return new Outcome(r, null);
            }
            catch (AiException ex)
            {
                return new Outcome(null, ex);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
            {
                return new Outcome(null, new AiException(AiErrorKind.CannotConnect, AiClient.Scrub(ex.Message, key)));
            }
        });
        task.ContinueWith(t => app.Invoke(() =>
        {
            outcome = t.Result;
            app.RequestStop(dialog);
        }), TaskScheduler.Default);

        stop.Accepting += (_, e) =>
        {
            e.Handled = true;
            cancel.Cancel();
            stop.Enabled = false;
            shown.Add("Cancelling...");
            steps.Text = string.Join("\n", shown.TakeLast(5));
        };

        app.Run(dialog);
        if (tick is not null)
        {
            app.RemoveTimeout(tick);
        }
        if (outcome is null)
        {
            // Closed with Esc while the request was still running: stop it and wait briefly.
            cancel.Cancel();
            task.Wait(TimeSpan.FromSeconds(10));
            outcome = task.IsCompletedSuccessfully ? task.Result : null;
        }

        return outcome ?? new Outcome(null, new AiException(AiErrorKind.Cancelled, "The request was cancelled. Nothing was saved."));
    }

    private sealed class InvokeProgress(Action<AiStage> report) : IProgress<AiStage>
    {
        public void Report(AiStage value) => report(value);
    }

    /// <summary>Read-only text as a scrolling list of wrapped lines.</summary>
    internal static ListView TextList(string text, int y, int bottom)
    {
        var lines = new ObservableCollection<string>();
        foreach (string paragraph in text.Replace("\r", string.Empty).Split('\n'))
        {
            if (paragraph.Length <= 120)
            {
                lines.Add(paragraph);
                continue;
            }

            string indent = new(' ', paragraph.Length - paragraph.TrimStart().Length);
            foreach (string l in Dialogs.Wrap(paragraph.TrimStart(), 120 - indent.Length).Split(Environment.NewLine))
            {
                lines.Add(indent + l);
            }
        }

        var list = new ListView { X = 1, Y = y, Width = Dim.Fill(1), Height = Dim.Fill(bottom) };
        list.SetSource(lines);
        return list;
    }

    internal static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "~";
}

/// <summary>
/// The AI's advice beside the deterministic plan, one row per SKU, with the reasons,
/// the notes it relied on and its assumptions for the selected SKU.
/// </summary>
internal static class AiResultDialog
{
    public static void Show(IApplication app, Database db, Org org, AiInsight insight, IReadOnlyList<string>? problems = null)
    {
        var plans = new PlanningService(db).Build(org).Plans.ToDictionary(p => p.Sku.Code, StringComparer.Ordinal);
        var skus = insight.Skus.ToList();
        string when = insight.CreatedAtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        using var dialog = new Dialog
        {
            Title = $"AI insights: {insight.ConnectionName}, {insight.Model}, {when}",
            Width = Dim.Percent(94),
            Height = Dim.Percent(94),
        };

        var banner = new Label
        {
            X = 1,
            Y = 0,
            Width = Dim.Fill(1),
            Text = "Advice only: no forecast, safety stock or order has been changed. Plan = RetroPlanner's calculation now; AI = the AI's suggestion.",
            SchemeName = "Error",
        };
        var summary = new Label { X = 1, Y = 1, Width = Dim.Fill(1), Height = 2, Text = Dialogs.Wrap(insight.Summary.Length > 0 ? insight.Summary : "(no summary)", 130) };

        var table = new TableView { X = 1, Y = 3, Width = Dim.Fill(1), Height = Dim.Percent(40), FullRowSelect = true };
        table.Style.ExpandLastColumn = true;
        var columns = new Dictionary<string, Func<AiSkuInsight, object>>
        {
            ["SKU"] = s => s.SkuCode,
            ["Plan status"] = s => plans.TryGetValue(s.SkuCode, out var p) ? ExportBuilder.StatusText(p) : "not in forecast",
            ["Plan order"] = s => plans.TryGetValue(s.SkuCode, out var p) ? Whole(p.OrderQuantity) : string.Empty,
            ["Plan safety"] = s => plans.TryGetValue(s.SkuCode, out var p) && p.Result is { } r ? Whole(r.Readable.SafetyStock) : string.Empty,
            ["AI order"] = s => s.SuggestedOrder is double d ? Num(d) : "-",
            ["AI +safety"] = s => s.ExtraSafetyStock is double d ? Num(d) : "-",
            ["AI advice"] = s => s.Advice,
        };
        table.Table = new EnumerableTableSource<AiSkuInsight>(skus, columns);
        foreach (int col in new[] { 2, 3, 4, 5 })
        {
            var style = table.Style.GetOrCreateColumnStyle(col);
            style.Alignment = Alignment.End;
            style.MinWidth = 9;
        }

        var aiScheme = Theme.Flag();
        table.Style.GetOrCreateColumnStyle(4).ColorGetter = _ => aiScheme;
        table.Style.GetOrCreateColumnStyle(5).ColorGetter = _ => aiScheme;

        var detail = new ObservableCollection<string>();
        var detailList = new ListView { X = 1, Y = Pos.Bottom(table) + 1, Width = Dim.Fill(1), Height = Dim.Fill(3) };
        detailList.SetSource(detail);

        void ShowDetail()
        {
            detail.Clear();
            if (table.Value?.SelectedCell is not { } cell || cell.Y < 0 || cell.Y >= skus.Count)
            {
                return;
            }

            var s = skus[cell.Y];
            detail.Add($"{s.SkuCode}: advice");
            Add(detail, s.Advice, "  ");
            Section(detail, "Reasons", s.Reasons);
            Section(detail, "Notes the AI relied on", s.NotesUsed);
            Section(detail, "Assumptions (\"General knowledge\" = not from your data)", s.Assumptions);
            if (problems is { Count: > 0 })
            {
                Section(detail, "Set aside from the reply", problems);
            }
        }

        table.ValueChanged += (_, _) => ShowDetail();

        var sent = Dialogs.Button("_What was sent");
        var close = Dialogs.Button("_Close");
        sent.X = 1;
        sent.Y = Pos.AnchorEnd(2);
        close.X = Pos.Right(sent) + 2;
        close.Y = Pos.AnchorEnd(2);
        sent.Accepting += (_, e) =>
        {
            e.Handled = true;
            ShowText(app, "What was sent and received",
                insight.Payload + "\n\n--- Reply ---\n" + insight.Response +
                $"\n\n--- Request ---\nConnection {insight.ConnectionName}, model {insight.Model}, {insight.Seconds:0.0} s.");
        };
        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };

        dialog.Add(banner, summary, table, detailList, sent, close);
        if (skus.Count > 0)
        {
            table.SetSelection(0, 0, false);
        }

        ShowDetail();
        table.SetFocus();
        app.Run(dialog);
    }

    public static void ShowText(IApplication app, string title, string text)
    {
        using var dialog = new Dialog { Title = title, Width = Dim.Percent(92), Height = Dim.Percent(92) };
        var list = AiRequestFlow.TextList(text, 0, 3);
        var close = Dialogs.Button("_Close", 1, 0);
        close.Y = Pos.AnchorEnd(2);
        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(list, close);
        list.SetFocus();
        app.Run(dialog);
    }

    private static void Section(ObservableCollection<string> lines, string title, IReadOnlyList<string> items)
    {
        lines.Add(string.Empty);
        lines.Add(title + (items.Count == 0 ? ": none" : ":"));
        foreach (string item in items)
        {
            Add(lines, "- " + item, "    ");
        }
    }

    private static void Add(ObservableCollection<string> lines, string text, string indent)
    {
        string[] wrapped = Dialogs.Wrap(text, 120).Split(Environment.NewLine);
        lines.Add((indent.Length > 2 ? "  " : indent) + wrapped[0]);
        foreach (string l in wrapped.Skip(1))
        {
            lines.Add(indent + l);
        }
    }

    private static string Num(double v) => v.ToString("#,0.##", CultureInfo.InvariantCulture);

    /// <summary>Plan figures as the reorder list shows them.</summary>
    private static string Whole(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);
}

/// <summary>Every saved AI request for the organisation, newest first.</summary>
internal static class AiHistoryDialog
{
    public static void Show(IApplication app, Database db, Org org)
    {
        var store = new AiStore(db);
        var insights = store.Insights(org.Id).ToList();
        using var dialog = new Dialog { Title = "AI insight history", Width = Dim.Percent(85), Height = Dim.Percent(80) };
        var rows = new ObservableCollection<string>();
        var list = new ListView { X = 1, Y = 1, Width = Dim.Fill(1), Height = Dim.Fill(4) };
        list.SetSource(rows);
        var empty = new Label { X = 1, Y = 1, Text = "No AI requests yet. Press F12 to ask AI about SKUs." };

        void Refresh()
        {
            rows.Clear();
            foreach (var i in insights)
            {
                rows.Add($"{i.CreatedAtUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture),-18} " +
                         $"{AiRequestFlow.Cut(i.ConnectionName, 18),-18} {AiRequestFlow.Cut(i.Model, 22),-22} {AiRequestFlow.Cut(i.Summary, 80)}");
            }

            empty.Visible = insights.Count == 0;
            list.Visible = insights.Count > 0;
        }

        AiInsight? Selected() => list.SelectedItem is int n && n >= 0 && n < insights.Count ? insights[n] : null;

        list.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is { } i)
            {
                AiResultDialog.Show(app, db, org, store.GetInsight(i.Id));
            }
        };

        var delete = Dialogs.Button("_Delete");
        var close = Dialogs.Button("_Close");
        delete.X = 1;
        delete.Y = Pos.AnchorEnd(2);
        close.X = Pos.Right(delete) + 2;
        close.Y = Pos.AnchorEnd(2);
        delete.Accepting += (_, e) =>
        {
            e.Handled = true;
            if (Selected() is { } i && Dialogs.Confirm(app, "Delete AI insight", "Delete this AI request and its advice?"))
            {
                store.DeleteInsight(i.Id);
                insights.Remove(i);
                Refresh();
            }
        };
        close.Accepting += (_, e) => { e.Handled = true; app.RequestStop(dialog); };
        dialog.Add(new Label { X = 1, Y = 0, Text = "Enter: open" }, list, empty, delete, close);
        Refresh();
        (insights.Count > 0 ? (View)list : close).SetFocus();
        app.Run(dialog);
    }
}
