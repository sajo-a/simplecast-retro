using System.Collections.ObjectModel;
using RetroPlanner.Data;
using RetroPlanner.Data.Charts;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace RetroPlanner.Ui;

/// <summary>F1: help topics on the left, the selected topic on the right.</summary>
internal static class HelpDialog
{
    private const int TextWidth = 74;

    /// <summary>Each topic's title and text. Paragraphs are separated by a blank line and wrapped to fit.</summary>
    public static IReadOnlyList<(string Title, string Text)> Topics { get; } =
    [
        ("Getting started", """
            1. Pick or create an organisation (F6). Each one keeps its own SKUs, sales and forecasts.

            2. Import a SKU master (File > Import SKU master) and sales history (F3) from CSV or Excel. Or open the built-in demo company to try things out.

            3. Press F5 to forecast every SKU with sales. F7 lists the results; Enter on a SKU shows its chart and why its method won.

            4. Enter on-hand stock in the SKU master (F2) or the reorder list (F8). F8 lists what to order now.

            5. Press F9 to save everything to one Excel workbook.

            6. Optional: write notes on the organisation (File > Organisation note), SKUs (F2, Notes column) and sales months (F4), and press F12 to ask your own AI service to review the plan with them.
            """),
        ("Keys", """
            F1   Help (this screen)
            F2   SKU master
            F3   Import sales
            F4   Sales and notes
            F5   Run forecast
            F6   Switch organisation
            F7   Forecast results
            F8   Reorder list
            F9   Export to Excel
            F10  Menu
            F12  Ask AI about SKUs
            Alt+X  Exit

            Enter    Edit the selected SKU (SKU master, reorder list) or open a forecast's detail and chart (forecast results)
            C        Chart and detail for the selected SKU (reorder list)
            N        Read or write the note (SKU master, Sales); double-click a note works too
            A        Note for a month with no sales, such as a coming month (Sales)
            Space    Mark a SKU to send (Ask AI)
            Tab      Move to the next field or button
            Esc      Close a dialog without saving

            Underlined letters in menus and buttons work with Alt. The mouse works too.
            """),
        ("Screens and colours", """
            SKU master (F2): every SKU with lead time, service level, MOQ, pack size, on hand and on order. A blank lead time or service level uses the organisation default and shows as 'default' in yellow.

            Forecast results (F7): one row per SKU with its demand class, the method chosen, its holdout score, confidence, safety stock, the order to place and the next months. Low confidence is yellow. * means the method was set by an override; ~ means last run's method was kept because the new winner was under 10% better.

            Reorder list (F8): SKUs at or below their reorder point, fewest days of cover first. 'Order now' is red. Lead times and service levels taken from the organisation defaults are yellow, and so is a missing stock count.

            Colours: View > High-contrast colours switches to white on black with bright highlights, and View > Classic blue colours switches back. The choice is saved.
            """),
        ("Notes", """
            Notes are free text for things the sales history cannot show: a promotion, a stock-out, an expected delivery date, where the supplier is, a lead-time risk.

            Organisation note: File > Organisation note, or Note... on the Organisations screen (F6). One note for the whole organisation, such as its address, the regions it sells to and where suppliers ship from. It applies to every SKU.

            SKU notes: the Notes column of the SKU master (F2) shows the first line. Double-click it or press N to read the whole note or write one.

            Month notes: the Sales view (F4) lists every SKU-month with its total and note. Enter, N or double-click opens the note. A adds a note to a month that has no sales yet, such as next month's expected delivery. Find SKU filters the list.

            Imports: a column named Notes, Remarks, Comment or Narration is read as notes. A note in the file replaces the stored one; a blank cell keeps it. Several rows in one month with different notes are joined.

            Notes are kept apart from the figures, so re-importing or undoing an import never deletes one. A note never changes a forecast or an order. Notes are sent to an AI service only when you ask AI about that SKU and press Send; the organisation note goes with every AI request.
            """),
        ("AI insights", """
            Ask AI (F12) sends the SKUs you mark to your own AI service and shows its advice beside RetroPlanner's plan. It is optional; nothing is sent until you press Send.

            Set up: AI > AI settings. Add a connection for OpenAI, Azure OpenAI, Google Gemini, xAI, OpenRouter or Anthropic, or Ollama or LM Studio on this computer. Each has a format, endpoint, model, key and time limit (60 to 900 seconds, 180 by default). Keys are kept in Windows Credential Manager, not in the database. An Anthropic connection can name its own API version (a date such as 2026-10-21); leave it blank to use the one RetroPlanner is built for. For Azure, the api-version is part of the endpoint address.

            What is sent: for each marked SKU (up to 25), its code, description, unit, lead time, service level, MOQ, pack size, stock, the forecast months with range, the reorder figures, the last 12 months of sales and its notes, as written, plus the organisation note if there is one. The organisation name is not sent, but anything you write in a note is, so leave out what you would not share. You see the exact text first and can cancel.

            What comes back: a summary and, per SKU, advice, an optional suggested order and extra safety stock, the reasons, the notes it relied on and its assumptions. It is stored with the time, connection and model, and shown beside the plan in the reorder list (AI columns) and the forecast detail.

            The AI never changes a figure. Treat its advice as a second opinion. An AI service without web tools has no live weather, news or supplier data: it can only use your notes, the figures and its general knowledge, which it is asked to label "General knowledge".

            AI > AI insight history lists every request; What was sent shows the exact text sent and received.
            """),
        ("Importing files", """
            Files can be .csv, .txt (comma, semicolon, pipe or tab separated), .xlsx, .xlsm or .xls (first worksheet only).

            Columns are found from the header row by name, such as 'Item Code', 'Invoice Date' or 'Qty Sold'. Without a header you type the column letter for each field. Columns are never guessed from the values.

            Sales lines are added up per SKU per calendar month, with returns netted in. Nothing is saved until you choose Import on the preview, which shows new, replaced and unchanged months and every rejected row with its file row number.

            Re-importing is safe: a month already stored is replaced by the file's total for that month, and other months are kept. File > Import log can undo the latest import, then the one before it.
            """),
        ("How forecasts are chosen", """
            Months without sales between the first sale and the last closed month count as 0. The current month is left out because it is not finished.

            Demand is classed as limited (under 6 months), intermittent (30% or more zero months), or stable, variable or volatile by how much it varies.

            The candidates are Naive, SES, damped Holt and Holt-Winters (with 30 or more months), plus Croston and SBA for intermittent demand. Each is tuned on the earlier months and tested on the last 3 months (6 with 24 or more months of history).

            The lowest error wins: MAPE, or WAPE when a tested month is 0, or MAE when all are 0. Last run's method is kept unless the new winner is more than 10% better, so forecasts don't jump between methods. The winner is re-tuned on all months and forecasts ahead.

            You can force a method for one SKU from its forecast detail (Method override).
            """),
        ("How orders are worked out", """
            Plans are worked out from the latest forecast and the SKU master as it is now, so a new stock count or lead time shows at once without forecasting again.

            Safety stock = z x sigma x square root of ((lead time + review period) / 30 days). z comes from the service level, for example 1.645 for 95%. Sigma is the forecast's one-step error over the last 12 months.

            Reorder point = forecast demand over the lead time + safety stock.

            When stock (on hand + on order) is at or below the reorder point, the order is the forecast demand over the lead time plus review period, plus safety stock, minus stock, rounded up to the MOQ and pack size.

            Days of cover is how many days the stock lasts against the forecast.

            Figures are shown in whole units: safety stock and order-up-to level rounded up, days of cover rounded down, and the reorder point as the highest whole stock that still orders (31.35 shows as 31: order at 31 or below). The maths keeps full precision, so no order changes. Monthly forecasts are averages and keep one decimal.

            A SKU with no stock count, a forecast of 0, or a forecast shorter than the lead time plus review period is flagged instead of ordered.
            """),
        ("Reading the chart", $"""
            The chart in a forecast's detail shows monthly sales, then the forecast months with their planning range. When there is not room for every month, the oldest sales months are left out.

            {DemandChart.Legend.Replace("   ", Environment.NewLine)}

            The forecast bar is solid up to the low end of the range, then shaded up to the forecast. The lighter shading above it reaches the high end of the range. The range is forecast plus or minus z x sigma x the square root of the months ahead, so it widens further out.

            The scale on the left starts at 0 and ends at a round number above the highest value shown.
            """),
        ("Privacy and your data", $"""
            {AppInfo.Privacy}

            There is no telemetry, no update check and no sign-in. You can check with a firewall that RetroPlanner.exe makes no outbound connections, except to the AI endpoint you set up, and only after you press Send on an Ask AI preview.

            AI keys are kept in Windows Credential Manager under "RetroPlanner AI connection", not in the data folder.

            Data folder{(DataPaths.IsPortable ? " (portable mode)" : string.Empty)}: {DataPaths.DataFolder}

            To keep data beside the exe instead, for example on a USB stick, put an empty file named RetroPlanner.portable beside the exe.

            To back up, close RetroPlanner and copy the data folder.
            """),
        ("Method references", """
            Hyndman, R.J. and Athanasopoulos, G. (2021). Forecasting: Principles and Practice, 3rd edition. OTexts. SES, Holt, damped trend, Holt-Winters and accuracy measures.

            Gardner, E.S. and McKenzie, E. (1985). Forecasting trends in time series. Management Science 31(10). Damped trend.

            Winters, P.R. (1960). Forecasting sales by exponentially weighted moving averages. Management Science 6(3). Seasonal method.

            Croston, J.D. (1972). Forecasting and stock control for intermittent demands. Operational Research Quarterly 23(3).

            Syntetos, A.A. and Boylan, J.E. (2005). The accuracy of intermittent demand estimates. International Journal of Forecasting 21(2). SBA.

            Silver, E.A., Pyke, D.F. and Thomas, D.J. (2017). Inventory and Production Management in Supply Chains, 4th edition. CRC Press. Periodic review and safety stock.

            Acklam, P.J. (2003). An algorithm for computing the inverse normal cumulative distribution function. The z value for a service level.

            The formulas used, with worked examples, are in docs/methods/forecasting.md and docs/methods/planning.md.
            """),
    ];

    public static void Show(IApplication app, string? topic = null)
    {
        using var dialog = new Dialog { Title = "Help", Width = TextWidth + 36, Height = Dim.Percent(92) };
        var titles = new ObservableCollection<string>(Topics.Select(t => t.Title));
        var topics = new ListView { X = 1, Y = 1, Width = 26, Height = Dim.Fill(3) };
        topics.SetSource(titles);
        var text = new ListView { X = 29, Y = 1, Width = Dim.Fill(1), Height = Dim.Fill(3) };
        void ShowTopic(int i)
        {
            if (i >= 0 && i < Topics.Count)
            {
                text.SetSource(new ObservableCollection<string>(Lines(Topics[i].Text)));
                text.SelectedItem = null;
                dialog.Title = $"Help: {Topics[i].Title}";
            }
        }

        topics.ValueChanged += (_, _) => ShowTopic(topics.SelectedItem ?? 0);
        int start = Math.Max(0, Topics.ToList().FindIndex(t => t.Title == topic));
        topics.SelectedItem = start;
        ShowTopic(start);

        var hint = new Label
        {
            X = 1,
            Y = Pos.AnchorEnd(2),
            Text = "Up/Down: topic   Tab: read the text   ",
        };
        var close = Dialogs.Button("_Close");
        close.X = Pos.Right(hint) + 1;
        close.Y = Pos.AnchorEnd(2);
        close.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(dialog);
        };
        dialog.KeyDown += (_, key) =>
        {
            if (key == Key.Esc)
            {
                key.Handled = true;
                app.RequestStop(dialog);
            }
        };
        dialog.Add(topics, text, hint, close);
        topics.SetFocus();
        app.Run(dialog);
    }

    /// <summary>A topic's text as screen lines: each paragraph wrapped, blank lines kept, list lines kept as they are.</summary>
    internal static IEnumerable<string> Lines(string text)
    {
        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length <= TextWidth)
            {
                yield return line;
                continue;
            }

            foreach (string part in Dialogs.Wrap(line, TextWidth).Split(Environment.NewLine))
            {
                yield return part;
            }
        }
    }
}
