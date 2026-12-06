"""Independent oracle for RetroPlanner forecast fixtures.

Implements docs/methods/forecasting.md from scratch in Python (no numpy, no shared
code with the C# engine) and writes the expected tournament results for a set of
synthetic monthly series. The series are made up; the random generator is seeded so
the file is the same on every run.

Usage: python -I generate_forecast_cases.py forecast-cases.json
"""
import json
import math
import random
import sys

ALPHA = [0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9]
BETA = [0.05, 0.1, 0.2, 0.3]
GAMMA = [0.05, 0.1, 0.2, 0.3]
PHI = [0.8, 0.9, 0.98]
CROSTON_ALPHA = [0.05, 0.1, 0.15, 0.2, 0.3]
M = 12
TOL = 1e-9
NAN = float("nan")


def less(a, b):
    return a < b - TOL * max(1.0, abs(b))


# ---------------------------------------------------------------- methods

def naive(y, h):
    f = [NAN] + [y[t - 1] for t in range(1, len(y))]
    return f, [y[-1]] * h


def ses(y, h, alpha):
    f = [NAN] * len(y)
    level = y[0]
    for t in range(1, len(y)):
        f[t] = level
        level = level + alpha * (y[t] - level)
    return f, [level] * h


def ls_line(y, k):
    if k < 2:
        return y[0], 0.0
    xm = (k - 1) / 2.0
    ym = 0.0
    for i in range(k):
        ym += y[i]
    ym /= k
    sxy = 0.0
    sxx = 0.0
    for i in range(k):
        sxy += (i - xm) * (y[i] - ym)
        sxx += (i - xm) * (i - xm)
    slope = sxy / sxx
    return ym - slope * xm, slope


def damped_holt(y, h, alpha, beta, phi):
    level, trend = ls_line(y, min(4, len(y)))
    f = [NAN] * len(y)
    for t in range(1, len(y)):
        f[t] = level + phi * trend
        new_level = alpha * y[t] + (1 - alpha) * (level + phi * trend)
        trend = beta * (new_level - level) + (1 - beta) * phi * trend
        level = new_level
    ahead = []
    damp = 0.0
    power = 1.0
    for _ in range(h):
        power *= phi
        damp += power
        ahead.append(level + damp * trend)
    return f, ahead


def holt_winters(y, h, alpha, beta, gamma):
    n = len(y)
    assert n >= 2 * M
    mean1 = 0.0
    mean2 = 0.0
    for i in range(M):
        mean1 += y[i]
        mean2 += y[M + i]
    mean1 /= M
    mean2 /= M
    trend = (mean2 - mean1) / M
    level = mean1 + 5.5 * trend
    season = [0.0] * n
    for i in range(M):
        season[i] = y[i] - mean1
    f = [NAN] * n
    for t in range(M, n):
        f[t] = level + trend + season[t - M]
        new_level = alpha * (y[t] - season[t - M]) + (1 - alpha) * (level + trend)
        trend = beta * (new_level - level) + (1 - beta) * trend
        season[t] = gamma * (y[t] - new_level) + (1 - gamma) * season[t - M]
        level = new_level
    ahead = [level + k * trend + season[n - M + ((k - 1) % M)] for k in range(1, h + 1)]
    return f, ahead


def croston(y, h, alpha, sba):
    f = [NAN] * len(y)
    first = next((i for i, v in enumerate(y) if v > 0), None)
    if first is None:
        for t in range(1, len(y)):
            f[t] = 0.0
        return f, [0.0] * h
    factor = 1 - alpha / 2 if sba else 1.0
    size = y[first]
    interval = float(first + 1)
    last = first
    for t in range(first + 1, len(y)):
        f[t] = factor * size / interval
        if y[t] > 0:
            size = size + alpha * (y[t] - size)
            interval = interval + alpha * ((t - last) - interval)
            last = t
    return f, [factor * size / interval] * h


def fit(method, y, p, h):
    if method == "Naive":
        return naive(y, h)
    if method == "Ses":
        return ses(y, h, p[0])
    if method == "DampedHolt":
        return damped_holt(y, h, p[0], p[1], p[2])
    if method == "HoltWinters":
        return holt_winters(y, h, p[0], p[1], p[2])
    if method == "Croston":
        return croston(y, h, p[0], False)
    if method == "Sba":
        return croston(y, h, p[0], True)
    raise ValueError(method)


def grid(method):
    if method == "Naive":
        return [[]]
    if method == "Ses":
        return [[a] for a in ALPHA]
    if method == "DampedHolt":
        return [[a, b, f] for a in ALPHA for b in BETA for f in PHI]
    if method == "HoltWinters":
        return [[a, b, g] for a in ALPHA for b in BETA for g in GAMMA]
    return [[a] for a in CROSTON_ALPHA]


def mse(y, f):
    s = 0.0
    n = 0
    for t in range(len(y)):
        if not math.isnan(f[t]):
            e = y[t] - f[t]
            s += e * e
            n += 1
    return 0.0 if n == 0 else s / n


def tune(method, y):
    best = None
    best_mse = math.inf
    for p in grid(method):
        v = mse(y, fit(method, y, p, 1)[0])
        if best is None or less(v, best_mse):
            best, best_mse = p, v
    return best


def sigma(y, f):
    s = 0.0
    n = 0
    t = len(y) - 1
    while t >= 0 and n < 12:
        if not math.isnan(f[t]):
            e = y[t] - f[t]
            s += e * e
            n += 1
        t -= 1
    if n == 0:
        total = 0.0
        for v in y:
            total += v
        return total / len(y)
    return math.sqrt(s / n)


# ---------------------------------------------------------------- tournament

def classify(y):
    if len(y) < 6:
        return "Limited"
    zeros = sum(1 for v in y if v == 0)
    if zeros >= 0.3 * len(y):
        return "Intermittent"
    mean = 0.0
    for v in y:
        mean += v
    mean /= len(y)
    ss = 0.0
    for v in y:
        ss += (v - mean) * (v - mean)
    cv = math.sqrt(ss / len(y)) / mean
    return "Stable" if cv < 0.5 else "Variable" if cv <= 1.0 else "Volatile"


def candidates(cls, train_len):
    if cls == "Limited":
        return ["Ses"]
    if cls == "Intermittent":
        return ["Naive", "Ses", "Croston", "Sba"]
    out = ["Naive", "Ses"]
    if train_len >= 6:
        out.append("DampedHolt")
    if train_len >= 24:
        out.append("HoltWinters")
    return out


def metric_for(actual):
    if all(a == 0 for a in actual):
        return "Mae"
    if any(a == 0 for a in actual):
        return "Wape"
    return "Mape"


def score(metric, actual, fc):
    abs_err = 0.0
    ape = 0.0
    total = 0.0
    for a, f in zip(actual, fc):
        e = abs(a - f)
        abs_err += e
        total += a
        if metric == "Mape":
            ape += e / a
    if metric == "Mape":
        return ape / len(actual)
    if metric == "Wape":
        return abs_err / total
    return abs_err / len(actual)


def floor0(v):
    return [max(0.0, x) for x in v]


def tournament(y, horizon, previous=None, override=None):
    cls = classify(y)
    if cls == "Limited":
        p = tune("Ses", y)
        f, ahead = fit("Ses", y, p, horizon)
        return {"class": cls, "method": "Ses", "parameters": p, "metric": "None", "score": None,
                "holdout": 0, "candidates": [], "forecast": floor0(ahead), "sigma": sigma(y, f),
                "keptPrevious": False, "overridden": False}
    hold = 6 if len(y) >= 24 else 3
    train, actual = y[:-hold], y[-hold:]
    metric = metric_for(actual)
    scores = []
    for m in candidates(cls, len(train)):
        p = tune(m, train)
        fc = floor0(fit(m, train, p, hold)[1])
        scores.append({"method": m, "parameters": p, "score": score(metric, actual, fc), "holdoutForecast": fc})
    winner = scores[0]
    for s in scores[1:]:
        if less(s["score"], winner["score"]):
            winner = s
    chosen, kept, forced = winner, False, False
    by_method = {s["method"]: s for s in scores}
    if override is not None and override in by_method:
        chosen, forced = by_method[override], True
    elif previous is not None and previous != winner["method"] and previous in by_method \
            and not less(winner["score"], by_method[previous]["score"] * 0.9):
        chosen, kept = by_method[previous], True
    p = tune(chosen["method"], y)
    f, ahead = fit(chosen["method"], y, p, horizon)
    return {"class": cls, "method": chosen["method"], "parameters": p, "metric": metric,
            "score": chosen["score"], "holdout": hold, "candidates": scores,
            "forecast": floor0(ahead), "sigma": sigma(y, f), "keptPrevious": kept, "overridden": forced}


# ---------------------------------------------------------------- synthetic series

def series():
    rng = random.Random(20261206)

    def noisy(base, sd):
        return max(0.0, round(base + rng.gauss(0, sd)))

    cases = []
    cases.append(("stable-36", "Flat demand near 100 with small noise", [noisy(100, 8) for _ in range(36)]))
    cases.append(("trend-up-30", "Rising demand, 30 months", [noisy(40 + 3 * t, 5) for t in range(30)]))
    cases.append(("seasonal-36", "Summer peak, 36 months, so Holt-Winters competes",
                  [noisy(80 + 45 * math.cos(2 * math.pi * ((t % 12) - 6) / 12) + 0.8 * t, 6) for t in range(36)]))
    cases.append(("intermittent-24", "Spare part: mostly zero months",
                  [float(rng.choice([0, 0, 0, 1, 2, 3, 5])) for _ in range(24)]))
    cases.append(("lumpy-18", "Rare large orders",
                  [float(rng.choice([0, 0, 0, 0, 40, 75])) for _ in range(18)]))
    cases.append(("short-8", "New product, 8 months", [noisy(20 + 4 * t, 3) for t in range(8)]))
    cases.append(("limited-4", "Only 4 months: SES, no holdout", [12.0, 15.0, 11.0, 14.0]))
    cases.append(("volatile-20", "Swinging demand", [noisy(rng.choice([10, 60, 150]), 5) for _ in range(20)]))
    cases.append(("zero-holdout-12", "Discontinued: last 3 months zero, scored by MAE",
                  [30.0, 28.0, 35.0, 31.0, 29.0, 33.0, 30.0, 27.0, 32.0, 0.0, 0.0, 0.0]))
    cases.append(("one-zero-holdout-15", "A zero month inside the holdout, scored by WAPE",
                  [50.0, 55.0, 48.0, 52.0, 60.0, 58.0, 54.0, 49.0, 57.0, 61.0, 53.0, 56.0, 59.0, 0.0, 62.0]))
    return cases


def main(path):
    out = {"description": "Synthetic monthly series and the tournament result expected for each. "
                          "Generated by generate_forecast_cases.py; do not edit by hand.",
           "horizon": 12, "cases": []}
    for cid, desc, y in series():
        out["cases"].append({"id": cid, "description": desc, "history": y, "expected": tournament(y, 12)})
    # Stability rule and override, on the stable series.
    stable = next(c for c in out["cases"] if c["id"] == "stable-36")
    y = stable["history"]
    loser = max(stable["expected"]["candidates"], key=lambda s: s["score"])["method"]
    runner_up = sorted(stable["expected"]["candidates"], key=lambda s: s["score"])[1]["method"]
    for cid, prev, ovr in (("stable-36-previous-runner-up", runner_up, None),
                           ("stable-36-previous-worst", loser, None),
                           ("stable-36-override-worst", None, loser)):
        out["cases"].append({"id": cid, "description": f"Stable series with previous={prev}, override={ovr}",
                             "history": y, "previous": prev, "override": ovr,
                             "expected": tournament(y, 12, prev, ovr)})
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(out, fh, indent=1)
        fh.write("\n")


if __name__ == "__main__":
    main(sys.argv[1])
