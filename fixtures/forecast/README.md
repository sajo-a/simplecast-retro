# Forecast golden fixtures

`forecast-cases.json` holds synthetic monthly series, made up for testing, and the
tournament result expected for each. No real business data is used.

The expected values come from `generate_forecast_cases.py`, a separate Python
implementation of `docs/methods/forecasting.md` written with plain loops and no shared
code with the C# engine. The C# tests require the same class, method, parameters,
metric and flags, and scores, forecasts and sigma within 1e-6.

| Case | What it checks |
| --- | --- |
| stable-36 | Flat demand: SES wins over Naive, Holt and Holt-Winters |
| trend-up-30 | Rising demand: damped Holt wins |
| seasonal-36 | Summer peak: Holt-Winters wins |
| intermittent-24 | Mostly zero months: Croston and SBA compete, WAPE scoring |
| lumpy-18 | Rare large orders |
| short-8 | 8 months: 3-month holdout, Holt not yet allowed (5 training months) |
| limited-4 | 4 months: SES only, no holdout |
| volatile-20 | Swinging demand |
| zero-holdout-12 | Discontinued SKU: every holdout month 0, scored by MAE |
| one-zero-holdout-15 | One zero holdout month: WAPE instead of MAPE |
| stable-36-previous-runner-up | Stability rule keeps last run's method (within 10%) |
| stable-36-previous-worst | Stability rule lets a much better method replace it |
| stable-36-override-worst | Override forces a method and records it |

To regenerate after a deliberate method change:

```powershell
python -I fixtures/forecast/generate_forecast_cases.py fixtures/forecast/forecast-cases.json
```
