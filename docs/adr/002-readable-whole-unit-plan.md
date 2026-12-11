# ADR-002: Show the plan in whole units

Status: accepted · Date: 2026-12-11

## Context

Up to 1.1.0, RetroPlanner showed the working figures of the plan as the maths produced
them: the export and the AI request carried safety stock, reorder point and order-up-to
level to two decimals, such as a reorder point of 31.35 or an order-up-to level of 134.19.
The order itself was always whole, but a reader sees "134.19 toys" and an AI repeats it
back in its advice. Nobody can buy 0.19 of a toy.

The owner chose, deliberately, to move from making the maths transparent to making the
maths readable.

## Decision

The calculation is unchanged and keeps full precision until the order is rounded up to the
MOQ and pack size. Only the figures people read are rounded, by one rule in the engine
(`ReadableFigures`), used by the screens, the Excel export and the AI request:

| Figure | Shown as | Why |
| --- | --- | --- |
| Safety stock | rounded up | never show less protection than the maths asks for |
| Lead-time demand | nearest whole unit | it is an average |
| Reorder point | the highest whole stock position that still orders | the rule is "order when position ≤ reorder point", so 31.35 is shown as 31: order at 31 or below |
| Order-up-to level | rounded up | so an order up to it never falls short |
| Days of cover | whole days, rounded down | never claim more cover than there is |
| AI suggested order and extra safety stock | rounded up | the AI is asked for whole units; a reply of 25.5 becomes 26 |
| Monthly forecast and range | one decimal, labelled as an average | an average month can be 34.1; rounding each month would lose small sellers (0.4 a month rounds to 0 every month, but is about 5 a year) |

The export keeps one working figure, **Order before rounding (working figure)**, so the
step from the maths to the order can still be checked.

## Consequences

- No order quantity or status changes. For stock counted in whole units the shown figures
  give exactly the same trigger and the same order as the exact maths; a test walks every
  whole stock position from 0 to 250 to prove it.
- The shown figures no longer add up exactly: reorder point 31 is not always lead-time
  demand 14 plus safety stock 18. The README and docs/methods/planning.md keep the exact
  formulas and worked examples for anyone checking the maths.
- When stock is entered with decimals, for example 31.2 kg, the shown reorder point is a
  close reading rather than the exact trigger. Orders are still whole units or whole packs,
  as before.
- In rare cases with very short lead times the shown reorder point can sit below the shown
  safety stock (safety 3.2 shown as 4, reorder point 3.5 shown as 3).
