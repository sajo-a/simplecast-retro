# SimpleCast RetroPlanner

**Offline inventory forecasting for small businesses, in a DOS-style text interface.**
Import your sales history and RetroPlanner forecasts every SKU, works out safety stock and
reorder points, and lists what to order. One Windows exe: no account, no subscription, no
telemetry.

**[Download v1.1.1](https://github.com/sajo-a/simplecast-retro/releases/latest)** ·
[Website](https://sajo-a.github.io/simplecast-retro/) ·
[How the forecast is calculated](#how-the-forecast-is-calculated) ·
[Privacy](#privacy)

<img width="1897" height="1011" alt="Forecast results: 30 SKUs with demand class, chosen method, holdout score, confidence, safety stock and the next three months" src="https://github.com/user-attachments/assets/555a4d1b-2e46-4588-8094-b804041537e8" />
<img width="1910" height="1007" alt="Forecast detail for one SKU: a chart of 36 months of sales and 12 months of forecast, why Holt-Winters was chosen, and each method's holdout score" src="https://github.com/user-attachments/assets/894563d5-de86-447a-8bc9-991f35d52f0b" />

## What it does

- **Forecasts every SKU** with six textbook methods: Naive, simple exponential smoothing,
  damped Holt, Holt-Winters, Croston and SBA. They compete on your own most recent months;
  the lowest error wins and the screen shows why. Same data and settings, same answer,
  every time.
- **Plans reorders:** safety stock, reorder point and order quantity, raised to the MOQ and
  rounded up to whole packs.
- **Imports** a SKU master and sales from CSV or Excel with a preview and undo, and
  **exports** everything to one Excel workbook.
- **Notes** on the organisation, each SKU and each sales month.
- **Optional AI insights** from your own AI service (OpenAI, Azure, Gemini, xAI,
  OpenRouter, Anthropic, or Ollama and LM Studio on your computer). You see the exact text
  before it is sent, and the advice sits beside the plan without changing a figure.
- Several organisations in one file, a made-up demo company, help screens and a
  high-contrast mode.

**Who it is for:** a shop or wholesaler with tens to a few hundred SKUs that reorders
monthly, today from a spreadsheet. It needs Windows 10 or 11 (64-bit). It plans in months,
not days or weeks, and does not model variable supplier lead times.

**Accuracy:** on synthetic test data, forecast error is 28% to 44% lower than the simple
web tool RetroPlanner replaced. It has not yet been benchmarked on a public dataset. See
[docs/accuracy-comparison.md](docs/accuracy-comparison.md) for how this was measured and
its limits.

## Privacy

RetroPlanner makes no network connections unless you send a request to your own AI
service. Your data stays in the .db file you choose.

There is no telemetry, no update check and no sign-in. You can verify this with a
firewall: `RetroPlanner.exe` makes no outbound connections, except to the AI endpoint
you set up yourself, and only after you press **Send** on the preview of an AI request.
If you never set up AI, it never connects. Windows itself
(SmartScreen, Defender) may check a downloaded file; that traffic comes from Windows,
not from RetroPlanner.

Everything you import, every forecast and the colour setting are kept in one SQLite
file, `retroplanner.db`, in the data folder (see [Where data is kept](#where-data-is-kept)).
To back up or move your data, close RetroPlanner and copy that folder. Excel exports go
only where you save them. **Help → Privacy and your data** shows the data folder in use.

**AI requests** (optional, F12) send the SKUs you mark, with their codes, descriptions,
figures, recent sales and notes as written (including the organisation note, if you
wrote one), to the endpoint you configured. The organisation name is not sent.
You always see the exact text first. Keys are kept in
Windows Credential Manager, not in the database. What your AI provider does with the
request is governed by your agreement with them; a local service such as Ollama keeps
everything on your computer.

Checked for v1.0 and kept in v1.1: RetroPlanner's database, Excel and CSV code and
libraries contain no network code. All network code is in one project,
`src/RetroPlanner.Ai`, and a test checks that the engine and data layers reference no
network library. Terminal.Gui, the screen library, includes a
Unicode lookup client used only by its character-map control. RetroPlanner doesn't use that
control, so the client never runs.

## Download

From the [Releases](https://github.com/sajo-a/simplecast-retro/releases) page, download
`RetroPlanner-1.1.1-win-x64.zip` and its `.sha256` file. Check the zip before opening it:

```powershell
(Get-FileHash .\RetroPlanner-1.1.1-win-x64.zip -Algorithm SHA256).Hash
```

The result must match the text in the `.sha256` file (ignoring upper and lower case).
Then extract the zip to a folder of your own, for example `Documents\RetroPlanner`, and run
`RetroPlanner.exe` from there.

## Running it

- Windows 10 or 11, x64. Nothing else needs to be installed.
- Double-click `RetroPlanner.exe`. It runs in Windows Terminal or the classic console.
- The screen is designed for the default console size of 120 × 30 characters.

| Key | Action |
| --- | --- |
| F1 | Help topics |
| F2 | SKU master |
| F3 | Import sales |
| F4 | Sales and notes |
| F5 | Run forecast |
| F6 | Switch organisation |
| F7 | Forecast results |
| F8 | Reorder list |
| F9 | Export to Excel |
| F10 | Menu |
| F12 | Ask AI about SKUs |
| Alt+X | Exit |
| Enter | Edit the selected SKU (SKU master, reorder list), or open a forecast's detail and chart |
| C | Chart and detail for the selected SKU (reorder list) |
| N | Read or write the note (SKU master, Sales); double-clicking a note works too |
| A | Note for a month with no sales yet (Sales) |
| Esc | Close a dialog without saving |

The mouse works too.

**Help (F1)** has topics on getting started, keys, screens and colours, importing, how
forecasts are chosen, how orders are worked out, notes, AI insights, reading the chart,
privacy and the method references. **Help → About** shows the version and licence.

**Colours:** **View → High-contrast colours** switches to white on black with bright
yellow and cyan highlights, for low vision, glare or a projector; **View → Classic blue
colours** switches back. The choice is saved with your data.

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
- **Notes:** an optional column named `Notes`, `Remarks`, `Comment` or `Narration` is
  read into the SKU's note (SKU master) or the month's note (sales). A blank cell keeps
  the stored note. Undoing the import keeps the notes.

### Notes

Notes are free text for what the sales history can't show: a promotion, a stock-out, an
expected delivery date, a supplier's location or a lead-time risk.

- **Organisation note:** **File → Organisation note**, or **Note...** on the
  Organisations screen (F6). One note for the whole organisation, such as its address,
  the regions it sells to and where suppliers ship from, so an AI request knows where
  goods travel from and to. It applies to every SKU.
- **SKU notes:** the SKU master (F2) has a Notes column showing the first line.
  Double-click it, or press N, to read the whole note or write one.
- **Month notes:** **F4** lists every SKU-month with its total and note, with a Find box.
  Enter, N or double-click opens the note; A adds a note to a month with no sales yet,
  such as next month's expected delivery.

Notes are stored apart from the figures, so a re-import or undo never deletes one, and a
note never changes a forecast or an order. They appear in the forecast detail and in the
Excel export.

### AI insights (optional)

Bring your own AI. **AI → AI settings** holds one or more connections, each with a
format (OpenAI-compatible or Anthropic Messages), endpoint, model, key and a time limit
of 60 to 900 seconds (180 by default) that bounds the whole request. Presets fill in
OpenAI, Azure OpenAI, Google Gemini, xAI, OpenRouter, Anthropic, Ollama and LM Studio.
Endpoints must use https, except a service on this computer when you allow it.
An Anthropic connection has an optional **API version** (the `anthropic-version` date);
blank uses the built-in 2026-10-21, so a newer date can be used without a new release.
For Azure OpenAI the `api-version` is part of the endpoint address you enter.

**F12** asks AI about up to 25 SKUs you mark (it starts on the SKU under the cursor):

1. RetroPlanner builds a fixed request: an instruction to evaluate the deterministic
   forecast and plan and give forecast-related insights, then each SKU's figures, the
   forecast months, the reorder figures, the last 12 months of sales and its notes, after
   the organisation note if there is one.
2. You read the exact text and press Send or Cancel.
3. The steps show as they happen: *Sending to AI*, *AI connection successful*,
   *Awaiting AI response*, *Processing AI response*. Cancel stops it.
4. The answer opens beside the plan: per SKU, the plan's status, order and safety stock
   next to the AI's suggested order, extra safety stock and advice, with its reasons,
   the notes it relied on and its assumptions.

The AI is told not to invent facts and to label general or seasonal knowledge as such.
A service without web tools has no live weather or news; it reasons only from your
notes, the figures and what it generally knows. Every request is saved with its time,
connection and model (**AI → AI insight history**, with the exact text sent and
received). The reorder list shows the latest AI order and extra safety stock in their
own columns, and the export has an *AI advice* sheet. **No AI figure is ever applied to
a forecast or an order.**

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

Every formula is listed under [How the forecast is calculated](#how-the-forecast-is-calculated).

**F7** lists the results. Enter on a SKU shows a block-character chart of its monthly
sales and forecast with the planning range, why its method won, every candidate's score
and parameters, the last 12 months of sales and the months ahead, and lets you force a
method for that SKU.

```
100┤
   │            █ █                     ▒ ░ ░ ░
   │            █ █ █                   ▓ ▒ ▒ ░ ░
 50┤          █ █ █ █ █ █             █ ▓ ▓ ▒ ▒ ▒ ░
   │      █ █ █ █ █ █ █ █ █       █ █ █ ▓ ▓ ▓ ▓ ▒ ░
   │█ _ █ █ █ █ █ █ █ █ █ █ █ _ █ █ █ █ ▓ ▓ ▓ ▓ ▓ ▒
  0└──────────────────────────────────────────────────────
    Jun 25        2026                    2027
```

Demo SKU DHC-1010: `█` is sales, `▓` the forecast, `▒` / `░` the planning range below
and above the forecast, and `_` a month under half a step. When the window is too narrow for every month, the oldest sales months are
left out. The full method, with formulas, is in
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
forecast month with its range, every method's holdout score, the reorder plan, every
note and the latest AI advice per SKU.

## How the forecast is calculated

RetroPlanner uses standard industry methods to calculate the forecast
**deterministically**: the same sales history and settings always give the same
forecast and the same order. There is no machine learning, no random starting point and
no online service in the calculation. Every number comes from a named textbook method,
and the screen shows which method was used, its tuned parameters and its score.

Notation used below:

```
y[t]      sales in month t (t = 0 is the first month with a sale)
F[t]      forecast for month t, made at the end of month t-1
F(h)      forecast h months after the last closed month
L, b, s   level, trend and seasonal parts of a smoothing method
α β γ φ   smoothing weights for level, trend and season, and the trend damping
```

### 1. Preparing the sales

- Sales are totalled per SKU per calendar month, with returns netted in.
- The series runs from the first month with a sale to the last closed month (the month
  before today). Months in between with no sales count as 0.
- A month with negative sales (more returns than sales) counts as 0.
- The current, unfinished month is not used.

### 2. Classifying demand

```
zero share = months with 0 sales / all months
CV         = population standard deviation / mean     (coefficient of variation)
```

| Class | Rule | Methods tried |
|---|---|---|
| Limited | fewer than 6 months | SES only, no holdout test, low confidence |
| Intermittent | zero share 30% or more | Naive, SES, Croston, SBA |
| Stable | CV below 0.5 | Naive, SES, damped Holt, Holt-Winters |
| Variable | CV 0.5 to 1.0 | as Stable |
| Volatile | CV above 1.0 | as Stable |

Damped Holt needs 6 or more training months; Holt-Winters needs 24 training months, so
30 months of history.

### 3. Forecasting methods

**Naive.** Next month equals this month.

```
F[t] = y[t-1]
F(h) = y[last]
```

**Simple exponential smoothing (SES).** A weighted average that leans on recent months.

```
start:   L = y[0]
each t:  F[t] = L
         L    = L + α × (y[t] - L)
ahead:   F(h) = L
```

**Damped Holt (Gardner and McKenzie).** Level plus a trend that flattens out over time.

```
start:   L, b = intercept and slope of a least-squares line through months 0 to 3
each t:  F[t]  = L + φ × b
         L'    = α × y[t] + (1 - α) × (L + φ × b)
         b     = β × (L' - L) + (1 - β) × φ × b
         L     = L'
ahead:   F(h)  = L + (φ + φ² + ... + φʰ) × b
```

**Holt-Winters, additive, 12-month season.** Level, trend and a seasonal amount for
each calendar month.

```
start:   m1, m2 = average of year 1 and of year 2
         b      = (m2 - m1) / 12
         L      = m1 + 5.5 × b                       (level moved to month 11)
         s[i]   = y[i] - m1                          for i = 0 to 11
each t (from month 12):
         F[t]   = L + b + s[t-12]
         L'     = α × (y[t] - s[t-12]) + (1 - α) × (L + b)
         b      = β × (L' - L) + (1 - β) × b
         s[t]   = γ × (y[t] - L') + (1 - γ) × s[t-12]
         L      = L'
ahead:   F(h)   = L + h × b + s[same calendar month in the last year]
```

**Croston (intermittent demand).** Smooths the size of each sale and the gap between
sales separately.

```
start:   z = first non-zero sale,  p = 1
each t:  F[t] = z / p
         if y[t] > 0:
             q = months since the last sale
             z = z + α × (y[t] - z)
             p = p + α × (q - p)
ahead:   F(h) = z / p
```

**SBA, Syntetos-Boylan approximation.** Croston with its known over-forecast removed.

```
F = (1 - α / 2) × z / p
```

Every forecast is floored at 0.

### 4. Choosing the method for each SKU

1. **Hold out** the last 3 months (6 months when the SKU has 24 or more months).
2. **Tune** each method on the months before the holdout. RetroPlanner tries every
   value in the grid and keeps the one with the lowest mean squared one-step error
   (the first one wins a tie):

   | Weight | Values tried |
   |---|---|
   | α (SES, Holt, Holt-Winters) | 0.1, 0.2, ... 0.9 |
   | β (trend) | 0.05, 0.1, 0.2, 0.3 |
   | γ (season) | 0.05, 0.1, 0.2, 0.3 |
   | φ (damping) | 0.8, 0.9, 0.98 |
   | α (Croston, SBA) | 0.05, 0.1, 0.15, 0.2, 0.3 |

3. **Score** each tuned method on the held-out months:

   ```
   MAPE = average of |actual - forecast| / actual            (normal case)
   WAPE = total |actual - forecast| / total actual           (a held-out month is 0)
   MAE  = average of |actual - forecast|                     (every held-out month is 0)
   ```

4. **Pick** the lowest score. A tie goes to the simpler method: Naive, SES, Holt,
   Holt-Winters (Naive, SES, Croston, SBA for intermittent demand).
5. **Keep** last run's method unless the new winner scores more than 10% better:
   switch only if `new score < 0.9 × old score`.
6. **Override:** a method you force for the SKU replaces the winner, if it can run.
7. **Refit** the chosen method on the whole history and forecast 1 to 24 months ahead.

**Confidence:** High when the score is below 20%, Medium from 20% to 50% (and at most
Medium for a Volatile SKU), Low above 50%, with limited history or when scored by MAE.

### 5. Forecast error and planning range

```
σ          = RMSE of the chosen method's one-step errors over the last 12 months
           = √( average of (y[t] - F[t])² )
z          = inverse standard normal of the service level   (95% gives 1.6449)
range(h)   = F(h) ± z × σ × √h,  low end floored at 0
```

If a series is too short to have any one-step error, σ is the average monthly sales.

### 6. Reorder quantities (periodic review)

```
lead time     LT days;  review period R months;  1 month = 30 days
P             = LT + 30 × R                          protection period, days
safety stock  SS  = z × σ × √(P / 30)
D(d)          = forecast demand over d days: whole months plus a pro-rated part month
                (45 days = F(1) + 0.5 × F(2))
reorder point ROP = D(LT) + SS
order-up-to   S   = D(P) + SS
position      IP  = on hand + on order
order due     when IP ≤ ROP
raw order     = S - IP
suggested     = raw order raised to the MOQ, then rounded up to whole packs
days of cover = days until IP runs out against the forecast
```

The service level is a cycle service level: 95% means that in about 19 of 20
replenishment cycles the shelf does not run empty. Lead-time variability is not
modelled.

**Worked example.** Forecast 100 a month, σ = 20, lead time 30 days, review 1 month,
service level 95%, 50 on hand, nothing on order:

```
z   = 1.6449
P   = 30 + 30                    = 60 days
SS  = 1.6449 × 20 × √(60 / 30)   = 46.52
ROP = 100 + 46.52                = 146.52
S   = 200 + 46.52                = 246.52
IP  = 50                         ≤ ROP, so an order is due
order = 246.52 - 50 = 196.52     rounded up to 197
```

**How the figures are shown.** The maths keeps full precision, but nobody buys 0.52 of
an item, so the screens, the Excel export and the AI request show the plan in whole
units ([ADR-002](docs/adr/002-readable-whole-unit-plan.md)): safety stock and
order-up-to level rounded up, lead-time demand to the nearest unit, days of cover rounded
down, and the reorder point as the highest whole stock position that still orders. In the
example above that reads safety stock **47**, reorder point **146** (order at 146 or
below), order-up-to **247**, order **197**. Monthly forecasts are averages, so they keep
one decimal. No order or status changes because of this; the export's *Order before
rounding (working figure)* column shows the exact step.

The full rules, edge cases and golden test cases are in
[docs/methods/forecasting.md](docs/methods/forecasting.md) and
[docs/methods/planning.md](docs/methods/planning.md). AI insights (optional) never feed
into any of these figures.

## Method references

The methods are standard ones; RetroPlanner's exact rules and formulas, with worked
examples, are in [docs/methods/forecasting.md](docs/methods/forecasting.md) and
[docs/methods/planning.md](docs/methods/planning.md).

- Hyndman, R.J. and Athanasopoulos, G. (2021). *Forecasting: Principles and Practice*,
  3rd edition. OTexts. <https://otexts.com/fpp3/>. SES, Holt, damped trend,
  Holt-Winters and forecast accuracy measures.
- Gardner, E.S. and McKenzie, E. (1985). Forecasting trends in time series.
  *Management Science* 31(10), 1237–1246. Damped trend.
- Winters, P.R. (1960). Forecasting sales by exponentially weighted moving averages.
  *Management Science* 6(3), 324–342. Seasonal (Holt-Winters) method.
- Croston, J.D. (1972). Forecasting and stock control for intermittent demands.
  *Operational Research Quarterly* 23(3), 289–303.
- Syntetos, A.A. and Boylan, J.E. (2005). The accuracy of intermittent demand
  estimates. *International Journal of Forecasting* 21(2), 303–314. SBA.
- Silver, E.A., Pyke, D.F. and Thomas, D.J. (2017). *Inventory and Production
  Management in Supply Chains*, 4th edition. CRC Press. Periodic review, safety stock
  and the order-up-to level.
- Acklam, P.J. (2003). An algorithm for computing the inverse normal cumulative
  distribution function. The z value for a service level.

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

To build the release zip and its checksum (it runs the tests, publishes, checks the exe's
version and smoke test, then zips the exe with the README, licence, notices and changelog):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\release.ps1
```

The accuracy comparison with the earlier web tool runs with
`dotnet run --project tools/RetroPlanner.Compare`.

## Project layout

| Path | What it is |
| --- | --- |
| `src/RetroPlanner` | The app: text UI and export |
| `src/RetroPlanner.Data` | The database, file reading, imports, undo, notes, the AI request text and the demo company. No UI or network references |
| `src/RetroPlanner.Ai` | The only network code: sends a previewed request to your own AI service; keys in Windows Credential Manager |
| `src/RetroPlanner.Engine` | Forecasting and inventory-planning maths. No UI, database or file-format references, so it can be tested alone |
| `tests/RetroPlanner.Tests` | xUnit tests |
| `tools/RetroPlanner.Compare` | Accuracy comparison with the earlier web tool's method. Not shipped |
| `scripts` | `release.ps1`: builds the release zip and checksum |
| `fixtures` | Language-neutral golden test cases and synthetic import files |
| `docs/methods` | The maths, with worked examples: forecasting and planning |
| `docs/accuracy-comparison.md` | How RetroPlanner's accuracy compares with the earlier web tool, and the limits of that test |
| `docs/adr` | Architecture decision records |

## Licence

MIT. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
