# SimpleCast RetroPlanner

A free, offline Windows program that turns a small business's sales history into
monthly SKU forecasts, safety stock and reorder suggestions, in a DOS-era text-mode
interface.

> **Status: M3, planning.** Keep several organisations apart, import a SKU master and
> sales history from CSV or Excel with a preview and undo, forecast every SKU with a
> method chosen by holdout error, and get safety stock, reorder points and a reorder
> list with order quantities, all exportable to Excel. A made-up demo company is built
> in. Charts and a high-contrast mode arrive in M4.

## Privacy

RetroPlanner makes no network connections. Your data stays in the .db file you choose.

There is no telemetry, no update check and no sign-in. You can verify this with a
firewall: `RetroPlanner.exe` makes no outbound connections. Windows itself
(SmartScreen, Defender) may check a downloaded file; that traffic comes from Windows,
not from RetroPlanner.

## Running it

- Windows 10 or 11, x64. Nothing else needs to be installed.
- Double-click `RetroPlanner.exe`. It runs in Windows Terminal or the classic console.
- The screen is designed for the default console size of 120 × 30 characters.

| Key | Action |
| --- | --- |
| F1 | About / Help |
| F2 | SKU master |
| F3 | Import sales |
| F5 | Run forecast |
| F6 | Switch organisation |
| F7 | Forecast results |
| F8 | Reorder list |
| F9 | Export to Excel |
| F10 | Menu |
| Alt+X | Exit |
| Enter | Edit the selected SKU (SKU master, reorder list), or open a forecast's detail |

The mouse works too. More keys arrive with the features behind them.

### Importing data

Use **File → Import SKU master** and **File → Import sales (F3)**. Files can be
`.csv`, `.txt` (comma, semicolon, pipe or tab separated), `.xlsx`, `.xlsm` or `.xls`
(first worksheet only).

- **Columns** are found from the header row by name, for example `Item Code`,
  `Invoice Date`, `Qty Sold`. If the first row doesn't name them, you type the column
  letter for each field. Columns are never guessed from the values.
- **Sales** lines are added up per SKU per calendar month. Returns (negative
  quantities, or `(5)`) are netted in.
- **Dates** can be Excel dates, `2025-03-07`, `07/03/2025`, `7-Mar-25`, `Mar-2025` and
  more. For `03/04/2025` the order comes from the file when a date like `25/04/2025`
  proves it, otherwise from the organisation setting (DD/MM by default).
- **Preview first.** Nothing is saved until you choose Import. The preview shows new,
  replaced and unchanged months, every rejected row with its file row number, and
  warnings such as incomplete first or last months.
- **Re-importing is safe.** A month already stored is replaced by the file's total for
  that SKU and month; other months are kept. Importing the same file twice changes
  nothing.
- **Undo.** File → Import log lists every import and its rejected rows. The latest
  import can be undone, then the one before it, and so on.
- **SKU master:** a blank cell keeps the stored value. Blank lead time or service level
  uses the organisation default (7 days, 95%), shown as `default` in the SKU list.

### Where data is kept

By default: `%LOCALAPPDATA%\RetroPlanner\retroplanner.db`.

**Portable mode:** put an empty file named `RetroPlanner.portable` beside the exe and
data is kept in a `data` folder beside the exe instead (useful on a USB stick).
Don't run the exe from inside a zip file: Windows unpacks it to a temporary folder
that is later deleted.

### Unsigned exe warning

The exe is not code-signed yet, so Windows SmartScreen may show
"Windows protected your PC". Choose **More info → Run anyway**. Check the download
against the SHA-256 checksum published with each release first.

### Forecasting

Press **F5** to forecast every SKU with sales, 1 to 24 months ahead (12 by default),
from the months up to the last closed month. For each SKU RetroPlanner:

- fills months without sales with 0 between the first sale and the last closed month;
- classes demand as limited, intermittent, stable, variable or volatile;
- tests Naive, SES, damped Holt, Holt-Winters (with 30+ months) and, for intermittent
  demand, Croston and SBA on the last 3 months (6 with 24+ months of history), each
  with parameters tuned on the months before;
- picks the lowest MAPE (WAPE when a held-out month is 0), keeps last run's method
  unless the new winner is more than 10% better, and forecasts with the winner.

**F7** lists the results. Enter on a SKU shows why its method won, every candidate's
score and parameters, the months ahead with a planning range, and lets you force a
method for that SKU. The full method, with formulas, is in
[docs/methods/forecasting.md](docs/methods/forecasting.md).

### Reorder list and export

**F8** lists the SKUs whose stock (on hand + on order) is at or below the reorder point,
fewest days of cover first, with the quantity to order rounded up to the MOQ and pack
size. Tick *Show all forecast SKUs* to see every plan. Enter edits the SKU, so a new
stock count or lead time shows at once without forecasting again. For each SKU:

- safety stock = z × σ × √((lead time + review period) / 30), z from the service level;
- reorder point = forecast demand over the lead time + safety stock;
- order = forecast demand over lead time + review period + safety stock − stock, when
  stock is at or below the reorder point.

A SKU with no on-hand figure is listed as *No stock count* rather than ordered from 0,
and a SKU forecast at 0 is not ordered just to build safety stock. Lead times and
service levels taken from the organisation defaults are shown in yellow. The formulas
and worked examples are in [docs/methods/planning.md](docs/methods/planning.md).

**F9** saves one Excel workbook for the organisation: a summary, the forecasts, every
forecast month with its range, every method's holdout score, and the reorder plan.

## Building from source

Needs the .NET 10 SDK.

```powershell
dotnet build
dotnet test
dotnet publish src/RetroPlanner -p:PublishProfile=win-x64
```

The last command writes `publish\win-x64\RetroPlanner.exe`, a single self-contained
file. Check that the packaged exe can use its database and Excel libraries:

```powershell
.\publish\win-x64\RetroPlanner.exe --smoke-test
```

It prints `RESULT: PASS` and exits with code 0. `--version` prints the version.

## Project layout

| Path | What it is |
| --- | --- |
| `src/RetroPlanner` | The app: text UI and export |
| `src/RetroPlanner.Data` | The database, file reading, imports, undo and the demo company. No UI references |
| `src/RetroPlanner.Engine` | Forecasting and inventory-planning maths. No UI, database or file-format references, so it can be tested alone |
| `tests/RetroPlanner.Tests` | xUnit tests |
| `fixtures` | Language-neutral golden test cases and synthetic import files |
| `docs/methods` | The maths, with worked examples: forecasting and planning |
| `docs/adr` | Architecture decision records |

## Licence

MIT. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
