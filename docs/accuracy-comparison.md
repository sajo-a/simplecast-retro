# Accuracy: RetroPlanner v1.0 vs the earlier web tool

RetroPlanner replaces a browser-based forecasting tool. This page compares how accurately
the two forecast the same made-up sales history, and explains where the difference comes
from. The numbers come from [accuracy-results.md](accuracy-results.md), which
`tools/RetroPlanner.Compare` generates; a test fails if the published numbers and the code
disagree.

## Headline

| Data | RetroPlanner WAPE | Web tool WAPE | Less error |
| --- | ---: | ---: | ---: |
| Demo company, 30 SKUs | 24.8% | 34.2% | 28% |
| Synthetic portfolio, 500 SKUs | 30.7% | 54.6% | 44% |

WAPE is total absolute forecast error divided by total demand, over every SKU and month
forecast. Lower is better. RetroPlanner is more accurate for 24 of 30 demo SKUs and 349 of
500 synthetic SKUs.

## The two methods

| | Web tool | RetroPlanner |
| --- | --- | --- |
| History | One value per month that has a sales record; months with no sales are left out | Every month from the first sale, 0 where there were no sales |
| Methods | SES, Holt (fixed β 0.1) or a 3-month moving average | Naive, SES, damped Holt, Holt-Winters, Croston, SBA |
| Choice | A rule: Holt if stable and trending, moving average if CV above 1, otherwise SES | Holdout test on the last 3 or 6 months; the lowest error wins |
| Parameters | One alpha for every SKU from a slider (default 0.5) | Tuned per SKU and method |

The web tool's method is ported line for line in `tools/RetroPlanner.Compare/WebToolMethod.cs`,
including its JavaScript quirks, and checked by hand-worked tests. It is never part of the
RetroPlanner exe.

## How it was tested

- **Rolling origin.** For each SKU, 6 cut-off months, one month apart. At each cut-off both
  methods see only the months up to it and forecast the next 3 months (the web tool's
  default horizon). That gives 18 scored forecasts per SKU.
- **Each method sees the data as its own import did.** RetroPlanner gets months without
  sales as 0. The web tool gets only the months with a sales record, and its forecasts are
  dated from its last month with a record, as its screen did.
- **Same truth.** Both are scored against the real monthly demand, 0 months included.
- **No hand-picking.** The demo company is the one built into the app. The synthetic
  portfolio is 500 SKUs from a fixed seed, about 55 of each of 9 patterns: stable, trend,
  seasonal, seasonal with trend, random walk, intermittent, lumpy, new product and
  discontinued. Levels, noise, trends, seasons, sparsity and launch or stop months vary
  per SKU.

## Where the difference comes from

The synthetic portfolio, in steps:

| Step | WAPE |
| --- | ---: |
| Web tool as it was | 54.6% |
| Web tool with the best single alpha in hindsight (0.9) | 53.0% |
| Web tool method, given months without sales as 0 | 38.4% |
| RetroPlanner | 30.7% |

1. **Counting months without sales as 0 is the biggest gain** (54.6% to 38.4%). Leaving
   them out made the web tool treat a SKU that sells 10 every other month as one that sells
   10 every month, so it over-forecast sparse SKUs by a wide margin (bias +28.8%).
2. **Choosing and tuning the method per SKU does the rest** (38.4% to 30.7%). Seasonal
   SKUs gain most (56.2% to 34.2%), because the web tool has no seasonal method.
3. **Moving the alpha slider would not have closed the gap.** Even the best single alpha,
   chosen after seeing the answers, only reaches 53.0%.

## Where the web tool does as well or better

- On **stable** and **steadily trending** synthetic SKUs the web tool is slightly more
  accurate (22.2% vs 23.1%, 17.1% vs 18.0%). A fixed SES or Holt suits clean series, and
  RetroPlanner's holdout of a few months sometimes picks a method that fits noise.
- On **random walk** SKUs the two are level (13.0%).
- RetroPlanner forecasts slightly high on the synthetic portfolio (bias +5.1%) and slightly
  low on the demo company (−4.4%).

## Limits of this comparison

- **All the data is made up.** The demo company and the synthetic portfolio were written by
  the same project that wrote the methods, and their patterns are ones RetroPlanner was
  designed to handle, which favours it. Results on real sales history will differ; this is
  evidence of the direction, not a promise of the size.
- **WAPE is high for intermittent, lumpy and discontinued SKUs** under both methods
  (well above 100%), because a few units forecast every month against mostly-zero months
  is a large error relative to tiny demand. Those groups are where the web tool's
  over-forecasting was worst.
- **Forecast accuracy only.** Safety stock and reorder points are not compared here; the
  web tool worked out safety stock from the history's standard deviation, not forecast
  error.

## Run it again

```powershell
dotnet run --project tools/RetroPlanner.Compare -- docs/accuracy-results.md
```

It takes about a second and gives the same numbers every time.
