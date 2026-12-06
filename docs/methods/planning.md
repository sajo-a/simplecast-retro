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
