# Forecasting method

Code: `src/RetroPlanner.Engine/Forecasting` (`SeriesPreparer`, `Models`, `Tournament`)
Tests: `tests/RetroPlanner.Tests/Forecasting`, golden cases in `fixtures/forecast/forecast-cases.json`

The engine is deterministic: the same history always gives the same forecast, and every
number comes from a named textbook method with the parameters shown on screen.

## 1. Prepare the series

- Sales are stored per SKU per calendar month, with returns netted in.
- The series runs from the **first month with a positive sale** to the **last closed
  month** (the month before today). Months in between with no sales are **0**: a SKU
  sold only in January and April has 0 for February and March.
- A negative month (returns larger than sales) is **0** for forecasting. The raw value
  stays in the database.
- Months after the last closed month are ignored, because they are not finished.

## 2. Classify demand

| Class | Rule | Candidates |
| --- | --- | --- |
| Limited | Fewer than 6 months | SES only, no holdout, low confidence |
| Intermittent | 30% or more of months are 0 | Naive, SES, Croston, SBA |
| Stable | Coefficient of variation (population SD / mean) below 0.5 | Naive, SES, Holt¹, Holt-Winters² |
| Variable | CV 0.5 to 1.0 | as Stable |
| Volatile | CV above 1.0 | as Stable |

¹ Damped Holt needs 6 or more training months. ² Holt-Winters needs 24 or more
training months, so 30 months of history with the 6-month holdout.

## 3. Methods

Notation: yₜ is month t (t = 0 is the first month), ŷₜ the one-step-ahead forecast of
yₜ made at t − 1.

| Method | Start | Each month | Forecast h months ahead |
| --- | --- | --- | --- |
| Naive | — | ŷₜ = yₜ₋₁ | y_last |
| SES | ℓ = y₀ | ŷₜ = ℓ; ℓ ← ℓ + α(yₜ − ℓ) | ℓ |
| Damped Holt | ℓ, b = intercept and slope of a least-squares line through the first 4 months (x = 0..3) | ŷₜ = ℓ + φb; ℓ' = αyₜ + (1−α)(ℓ+φb); b ← β(ℓ'−ℓ) + (1−β)φb | ℓ + (φ + φ² + … + φʰ)·b |
| Holt-Winters (additive, period 12) | b = (mean of year 2 − mean of year 1) / 12; ℓ = mean of year 1 + 5.5b (moved to month 11); sᵢ = yᵢ − mean of year 1 | from t = 12: ŷₜ = ℓ + b + sₜ₋₁₂; ℓ' = α(yₜ − sₜ₋₁₂) + (1−α)(ℓ+b); b ← β(ℓ'−ℓ) + (1−β)b; sₜ = γ(yₜ − ℓ') + (1−γ)sₜ₋₁₂ | ℓ + hb + s for the same calendar month in the last year |
| Croston | z = first non-zero demand, p = its month number (1-based) | ŷₜ = z/p; after a non-zero month: z ← z + α(yₜ − z), p ← p + α(q − p), q = months since the last demand | z/p |
| SBA | as Croston | ŷₜ = (1 − α/2)·z/p | (1 − α/2)·z/p |

Holt's starting trend uses the first four months, not the first two points, so one odd
month at the start cannot set the trend. Forecasts are floored at 0.

## 4. Choose the method

1. **Holdout.** The last 3 months are held out, or 6 when the SKU has 24 or more months.
   The months before are the *training* months.
2. **Tune.** Each candidate's parameters are chosen on the training months by the
   lowest mean squared one-step-ahead error over this grid (first point wins a tie):

   | Parameter | Grid |
   | --- | --- |
   | α (SES, Holt, Holt-Winters) | 0.1, 0.2, …, 0.9 |
   | β (trend) | 0.05, 0.1, 0.2, 0.3 |
   | γ (season) | 0.05, 0.1, 0.2, 0.3 |
   | φ (damping) | 0.8, 0.9, 0.98 |
   | α (Croston, SBA) | 0.05, 0.1, 0.15, 0.2, 0.3 |

3. **Score.** Each tuned candidate forecasts the held-out months from the end of the
   training months. The score is **MAPE**, the mean of |actual − forecast| / actual. If
   any held-out month is 0, MAPE is undefined, so **WAPE** is used: total absolute error
   / total actual. If every held-out month is 0, **MAE** is used. The screen says which.
4. **Pick.** The lowest score wins. A tie goes to the simpler method, in the order
   Naive, SES, Holt, Holt-Winters (Naive, SES, Croston, SBA for intermittent demand).
5. **Stability rule.** If the SKU's method in the previous run is still a candidate, it
   is kept unless the new winner's score is more than 10% lower than its score. This
   stops the method flipping between runs on small differences.
6. **Override.** A method chosen for the SKU (Forecast → detail → Method override)
   replaces the winner, if it can run for that SKU. The explanation names the best
   method it replaced.
7. **Refit.** The chosen method's parameters are tuned again on the whole history,
   which then forecasts 1 to 24 months ahead.

Tuning in-sample and selecting on the holdout keeps the holdout months unseen while
parameters are chosen, so the score is an honest test of each method.

## 5. Forecast error and range

- **σ** is the RMSE of the chosen method's one-step-ahead errors over the last 12
  months that have one, from the final fit on the whole history. It feeds safety stock
  (see `planning.md`). If a series is too short to have any one-step error, σ is the
  series mean.
- **Planning range** for month h ahead: forecast ± z × σ × √h, floored at 0, with z
  from the SKU's service level. The range widens the further out the month is.

## 6. Confidence

| Confidence | Rule |
| --- | --- |
| High | Score below 20% |
| Medium | 20% to 50%, or High for a Volatile SKU |
| Low | Above 50%, limited history, or scored by MAE (holdout all zero) |

## Example

The `seasonal-36` golden case (a made-up summer-peak SKU, 36 months) holds out 6
months. Tuned on the first 30, the candidates score MAPE: Holt-Winters 10.3%, SES 47.7%,
Naive 50.0%, damped Holt 81.1%. Holt-Winters wins, is re-tuned on all 36 months and
forecasts the next 12. The screen reads:

> Holt-Winters chosen; MAPE 10.3% vs SES 47.7% vs Naive 50.0% vs Holt 81.1%; holdout 6 months.
