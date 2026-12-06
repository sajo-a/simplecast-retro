# Planning golden fixtures

`planning-cases.json` holds synthetic planning cases for a made-up company,
Demo Hardware Co. No real business data is used.

The expected values come from `generate_planning_cases.py`. That script is a
separate Python implementation of `docs/methods/planning.md` and uses the exact
inverse normal from Python's standard library (`statistics.NormalDist`), so the
expected values depend neither on the C# engine nor on its inverse-normal
approximation. Results must match to 0.01.

| Case | What it checks |
| --- | --- |
| A | Basic flat demand (the worked example in the method doc) |
| B | 45-day lead time pro-rated over a rising forecast, pack size, stock on order |
| C | Stock above the reorder point: no order |
| D | Small need raised to the MOQ |
| E | MOQ then pack rounding |
| F | Zero lead time |
| G | 99.5% service level (upper-tail branch of the inverse normal) |
| H | Zero forecast error: no safety stock |
| I | Slow mover with fractional demand |
| J | Two-month review period over a seasonal forecast |
| K | Inventory position exactly at the reorder point |

To regenerate after a deliberate method change:

```powershell
python -I fixtures/planning/generate_planning_cases.py fixtures/planning/planning-cases.json
```
