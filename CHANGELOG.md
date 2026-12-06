# Changelog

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
