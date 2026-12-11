# Inventory planning method

Code: `src/RetroPlanner.Engine/Planning/InventoryPlanner.cs`
Tests: `tests/RetroPlanner.Tests/Planning`, golden cases in `fixtures/planning/planning-cases.json`

## Policy

RetroPlanner uses a **periodic-review** policy. Stock is reviewed every review period
R (default 1 month). At each review, if the inventory position is at or below the
reorder point, an order is placed that brings the position up to the order-up-to
level. An order placed now arrives after the lead time L and must last until the
next order arrives, so it has to cover **L + R**: the *protection period*.

## Inputs

| Symbol | Meaning |
| --- | --- |
| F₁, F₂, … | Forecast for each future month, starting with the month after the last closed month |
| σ | Monthly forecast error: one-step-ahead RMSE of the chosen method |
| L | Lead time in days |
| R | Review period in months (30 days each) |
| SL | Target cycle service level: the chance of not running out in a cycle (0.50–0.9999) |
| OH, OO | On hand, on order |
| MOQ, pack | Minimum order quantity, pack size |

A month is 30 days throughout.

## Formulas

| Output | Formula |
| --- | --- |
| z | Inverse standard normal of SL (Acklam's approximation, error below 1.2 × 10⁻⁹) |
| Protection days P | L + 30·R |
| Safety stock SS | z × σ × √(P / 30) |
| Demand over d days D(d) | Sum of whole months + pro-rated part month. 45 days = F₁ + 0.5·F₂ |
| Reorder point ROP | D(L) + SS |
| Order-up-to level S | D(P) + SS |
| Inventory position IP | OH + OO |
| Order due | IP ≤ ROP |
| Raw quantity | S − IP when an order is due, otherwise 0 |
| Suggested order | Raw quantity raised to the MOQ, then rounded up to a multiple of the pack size (whole units when there is none). 0 stays 0. |
| Planning range, month h | F_h ± z × σ × √h, low end floored at 0 |

Notes:

- The service level is a **cycle service level**, not a fill rate. 95% means that in
  about 19 of 20 replenishment cycles the shelf does not run empty.
- Lead-time variability is not modelled in v1.
- √h for the planning range is an approximation that suits the smoothing methods
  used; the range is a communication aid, not a guarantee.
- The planner rejects service levels outside 50%–99.99%, negative inputs, and a
  forecast shorter than the protection period, rather than guessing.

### Change from the PRD

The PRD computed safety stock over the lead time only, but ordered up to
ROP + one month. Under periodic review, the order must also cover the review
period, so safety stock here uses L + R. With R = 1 month this is the PRD's order
formula with the safety stock made consistent with it.

## Reorder list

The reorder list (F8) applies these formulas to each forecast SKU when the screen is
opened, using the latest forecast run and the SKU master as it is then. Plans are not
stored with the run, so a new stock count, lead time or service level takes effect at
once without forecasting again. The forecast itself (and σ) changes only with a new run.

| Status | When | Order |
| --- | --- | --- |
| Order now | IP ≤ ROP | Suggested order |
| OK | IP > ROP | 0 |
| No stock count | On hand is blank. On order blank counts as 0 | None: counting stock first is safer than ordering from 0 |
| No forecast demand | D(P) = 0, for example a discontinued SKU | 0: safety stock alone is no reason to buy |
| Needs an N-month forecast | The run's horizon is shorter than the protection period, ⌈P / 30⌉ months | None: forecast again with a longer horizon |

**Days of cover** is how long the inventory position lasts against the forecast, months
being 30 days and demand spread evenly through each month. 160 units against 100, 100,
… lasts 30 + 30 × 60/100 = 48 days. Order-now SKUs are listed fewest days first. Stock
that outlasts the forecast shows as "360+ d" for a 12-month run.

## Excel export

F9 writes one workbook per organisation:

| Sheet | Rows |
| --- | --- |
| About | Organisation, run date, sales used, counts by status, defaults, engine version |
| Forecasts | One per SKU: class, method, metric and score, confidence, σ, explanation, each month and the total |
| Forecast months | One per SKU per month: forecast, range low and high |
| Method scores | One per SKU per candidate method: rank, score, tuned parameters, whether it was used |
| Reorder plan | One per SKU, order-now first: status, stock, lead time and service level with their source (SKU or default), σ, safety stock, reorder point, order-up-to level, days of cover, MOQ, pack size, order before rounding (working figure) and suggested order; plan figures in whole units |

MAPE and WAPE scores are written as percentages, MAE in units, with a unit column.

## Worked example (golden case A)

DHC-BOLT-M8: forecast 100 a month, σ = 20, L = 30 days, R = 1 month, SL = 95%,
on hand 50, nothing on order.

| Step | Calculation | Result |
| --- | --- | --- |
| z | inverse normal of 0.95 | 1.6449 |
| P | 30 + 30 | 60 days |
| SS | 1.6449 × 20 × √(60/30) = 1.6449 × 20 × 1.4142 | 46.52 |
| D(L) | 30 days = F₁ | 100 |
| ROP | 100 + 46.52 | 146.52 |
| D(P) | 60 days = F₁ + F₂ | 200 |
| S | 200 + 46.52 | 246.52 |
| IP | 50 + 0 | 50 → at or below ROP, order due |
| Raw | 246.52 − 50 | 196.52 |
| Suggested | whole units, rounded up | **197** |

Golden case B adds pro-rating and a pack size: L = 45 days, forecast 80, 100, 120, …,
pack 12. D(L) = 80 + 0.5 × 100 = 130. P = 75 days, so D(P) = 80 + 100 + 0.5 × 120 = 240.
SS = 1.6449 × 15 × √2.5 = 39.01. ROP = 169.01, S = 279.01. With IP = 100, the raw
quantity is 179.01, which rounds up to 15 packs of 12 = **180**.

## How the figures are shown

The formulas above keep full precision. The screens, the Excel export and the AI request
show the plan in whole units ([ADR-002](../adr/002-readable-whole-unit-plan.md)):

| Figure | Shown as | Golden case A |
| --- | --- | --- |
| Safety stock | rounded up | 46.52 → 47 |
| Lead-time demand | nearest whole unit | 100 |
| Reorder point | highest whole position with IP ≤ ROP | 146.52 → 146 |
| Order-up-to level | rounded up | 246.52 → 247 |
| Days of cover | rounded down | |
| Monthly forecast and range | one decimal (an average) | 100.0 |

For whole-unit stock these give the same trigger and the same order as the exact figures:
IP ≤ 146.52 exactly when IP ≤ 146, and ⌈246.52 − IP⌉ = 247 − IP. The export keeps the
exact raw quantity as *Order before rounding (working figure)*.
