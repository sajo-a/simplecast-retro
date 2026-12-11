# Changelog

## 1.1.1 (2026-12-11)

- **Security:** the exe now carries .NET runtime 10.0.16, which fixes the denial-of-service
  flaw CVE-2026-128145 in the runtime that 1.1.0 carried (10.0.10). The smoke test reports
  the runtime, and the release script refuses a build without the pinned one.
- **Plan figures in whole units** on the screens, in the Excel export and in the AI
  request: safety stock and order-up-to level rounded up, lead-time demand to the nearest
  unit, days of cover rounded down, and the reorder point as the highest whole stock that
  still orders. The maths is unchanged and no order or status changes (ADR-002). The
  export's raw order column is now *Order before rounding (working figure)*.
- **Monthly forecasts are labelled as averages** (*Avg/month* on the forecast detail,
  *Average forecast* in the export) and keep one decimal.
- **AI quantities are whole units**: a suggested order or extra safety stock of 25.5 is
  rounded up to 26.
- **Security:** System.Text.Json is pinned to 11.0.1 for the same flaw.

## 1.1.0 (2026-12-07)

- **Notes** on the organisation, on SKUs and on sales months. The organisation note
  (File → Organisation note, or Note... on the Organisations screen) holds the address and
  where goods ship from and to, and goes with every AI request. The SKU master has a Notes column and a new
  Sales view (F4) lists every SKU-month with its total and note; double-click or N to read
  or write a note, A for a month with no sales yet. Imports read an optional Notes column.
  Notes are kept apart from the figures, so re-imports and undo never delete them.
- **AI insights (optional, bring your own AI).** Several named connections in the
  OpenAI-compatible or Anthropic Messages format, for OpenAI, Azure OpenAI, Google Gemini,
  xAI, OpenRouter, Anthropic, Ollama and LM Studio. Keys in Windows Credential Manager.
  Anthropic connections can set their own API version; blank uses the built-in 2026-10-21.
- **Ask AI (F12)** about up to 25 SKUs: the forecast, plan, recent sales and notes go with
  a fixed instruction to evaluate the deterministic plan. The exact text is shown before
  sending; the organisation name is not sent. A time limit of 60 to 900 seconds bounds
  the whole request, and each step is shown as it happens.
- **AI advice beside the plan**: suggested order, extra safety stock, reasons, the notes
  relied on and assumptions, in a results screen, the reorder list, the forecast detail
  and a new *AI advice* export sheet. Nothing the AI says changes a figure.
- The Excel export also has a *Notes* sheet.
- **Privacy:** RetroPlanner makes no network connections unless you send a request to
  your own AI service.

## 1.0.0 (2026-12-06)

First release. An offline Windows program that turns a small business's sales history into
monthly SKU forecasts, safety stock and reorder suggestions, in a DOS-era text-mode
interface.

- **Organisations** kept apart in one database, with a picker at start-up and a built-in
  demo company.
- **Imports** of a SKU master and sales history from CSV, text and Excel files, with header
  matching, a preview, rejected rows with file row numbers, safe re-imports and undo.
- **Forecasting** per SKU: months without sales counted as 0, demand classed, Naive, SES,
  damped Holt, Holt-Winters, Croston and SBA tested on held-out months, the most accurate
  chosen, with a stability rule and a per-SKU method override.
- **Planning**: safety stock from forecast error, reorder point, order-up-to level and an
  order rounded to MOQ and pack size; a reorder list sorted by days of cover.
- **Excel export** of forecasts, every method's score and the reorder plan.
- **Chart** of each SKU's sales and forecast with its planning range, drawn in block
  characters.
- **Help screens**, a **high-contrast** colour mode and **portable mode**.
- **No network connections.** Your data stays in one SQLite file.

On the project's made-up test data, forecast error (WAPE) is 28% to 44% lower than the
earlier web tool's; see [docs/accuracy-comparison.md](docs/accuracy-comparison.md).
