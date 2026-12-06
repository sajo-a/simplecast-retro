"""Independent oracle for RetroPlanner planning fixtures.

Implements docs/methods/planning.md from scratch in Python, with the exact inverse
normal from the standard library (statistics.NormalDist), so the expected values do
not depend on the C# engine or on Acklam's approximation.
"""
import json
import math
import sys
from statistics import NormalDist

DPM = 30.0


def demand_over_days(fc, days):
    months = days / DPM
    whole = math.floor(months)
    part = months - whole
    total = sum(fc[:whole])
    if part > 0:
        total += part * fc[whole]
    return total


def round_order(q, moq, pack):
    if q == 0:
        return 0.0
    q = max(q, moq or 0)
    p = pack if pack else 1
    return math.ceil(round(q / p, 9)) * p


def plan(c):
    z = NormalDist().inv_cdf(c["serviceLevel"])
    prot = c["leadTimeDays"] + c.get("reviewPeriodMonths", 1) * DPM
    ss = z * c["sigma"] * math.sqrt(prot / DPM)
    ltd = demand_over_days(c["forecast"], c["leadTimeDays"])
    pd = demand_over_days(c["forecast"], prot)
    rop = ltd + ss
    s = pd + ss
    ip = c.get("onHand", 0) + c.get("onOrder", 0)
    due = ip <= rop
    raw = max(0.0, s - ip) if due else 0.0
    return {
        "z": round(z, 6),
        "protectionDays": prot,
        "safetyStock": round(ss, 4),
        "leadTimeDemand": round(ltd, 4),
        "reorderPoint": round(rop, 4),
        "orderUpToLevel": round(s, 4),
        "inventoryPosition": ip,
        "atOrBelowReorderPoint": due,
        "rawOrderQuantity": round(raw, 4),
        "suggestedOrder": round_order(raw, c.get("moq"), c.get("packSize")),
    }


def planning_range(fc, sigma, sl, months):
    z = NormalDist().inv_cdf(sl)
    out = []
    for h in range(1, months + 1):
        w = z * sigma * math.sqrt(h)
        f = fc[h - 1]
        out.append({"month": h, "low": round(max(0.0, f - w), 4), "high": round(f + w, 4)})
    return out


flat = [100.0] * 12
trend = [80.0 + 20 * i for i in range(12)]          # 80, 100, 120, ...
seasonal = [60, 55, 70, 90, 120, 160, 180, 170, 130, 95, 75, 65]

cases = [
    dict(id="A-stable-basic", sku="DHC-BOLT-M8", note="Flat demand, 30-day lead time, 95%, nothing on order",
         forecast=flat, sigma=20, leadTimeDays=30, serviceLevel=0.95, onHand=50),
    dict(id="B-trend-45-day-lead", sku="DHC-HINGE-75", note="Rising forecast, 45-day lead time pro-rated, pack of 12, stock on order",
         forecast=trend, sigma=15, leadTimeDays=45, serviceLevel=0.95, onHand=60, onOrder=40, packSize=12),
    dict(id="C-above-reorder-point", sku="DHC-GLUE-500", note="Plenty of stock: no order even though the order-up-to level is higher",
         forecast=flat, sigma=20, leadTimeDays=30, serviceLevel=0.95, onHand=150, onOrder=0),
    dict(id="D-moq-binding", sku="DHC-WASHER-10", note="Small need raised to a 500-unit MOQ",
         forecast=[40.0] * 6, sigma=8, leadTimeDays=14, serviceLevel=0.9, onHand=30, moq=500),
    dict(id="E-moq-and-pack", sku="DHC-SCREW-4X40", note="76.5 needed: raised to MOQ 100, then rounded up to packs of 24 = 120",
         forecast=[60.0] * 6, sigma=10, leadTimeDays=20, serviceLevel=0.9, onHand=40, moq=100, packSize=24),
    dict(id="F-zero-lead-time", sku="DHC-TAPE-48", note="Collected locally: lead time 0, safety stock covers the review period only",
         forecast=[30.0] * 6, sigma=6, leadTimeDays=0, serviceLevel=0.95, onHand=5),
    dict(id="G-high-service-99_5", sku="DHC-FUSE-13A", note="99.5% service uses the upper-tail branch of the inverse normal",
         forecast=[25.0] * 6, sigma=9, leadTimeDays=21, serviceLevel=0.995, onHand=12),
    dict(id="H-zero-sigma", sku="DHC-CONTRACT-KIT", note="Contracted fixed demand: no forecast error, so no safety stock",
         forecast=[50.0] * 6, sigma=0, leadTimeDays=30, serviceLevel=0.95, onHand=40),
    dict(id="I-intermittent-low", sku="DHC-PUMP-SPARE", note="Slow mover with fractional forecast, 60-day lead time",
         forecast=[0.6] * 12, sigma=1.1, leadTimeDays=60, serviceLevel=0.9, onHand=0),
    dict(id="J-two-month-review", sku="DHC-PAINT-WHT", note="Ordered every 2 months: protection period is lead time + 60 days",
         forecast=seasonal, sigma=22, leadTimeDays=35, serviceLevel=0.95, onHand=90, onOrder=0, reviewPeriodMonths=2),
    dict(id="K-exactly-at-reorder-point", sku="DHC-CHAIN-6MM", note="Inventory position equals the reorder point (sigma 0): an order is due",
         forecast=[100.0] * 6, sigma=0, leadTimeDays=30, serviceLevel=0.95, onHand=60, onOrder=40),
]

out = {
    "description": "Synthetic planning cases for a made-up company, Demo Hardware Co. "
                   "Expected values come from an independent Python implementation of docs/methods/planning.md "
                   "using the exact inverse normal (statistics.NormalDist). Compare to 0.01.",
    "tolerance": 0.01,
    "cases": [],
}
for c in cases:
    inp = {k: v for k, v in c.items() if k not in ("id", "sku", "note")}
    inp.setdefault("reviewPeriodMonths", 1)
    inp.setdefault("onHand", 0)
    inp.setdefault("onOrder", 0)
    inp.setdefault("moq", None)
    inp.setdefault("packSize", None)
    out["cases"].append({"id": c["id"], "sku": c["sku"], "note": c["note"], "input": inp, "expected": plan(c)})

out["ranges"] = [
    {"id": "A-stable-basic-range", "forecast": flat[:6], "sigma": 20, "serviceLevel": 0.95,
     "expected": planning_range(flat, 20, 0.95, 6)},
    {"id": "I-intermittent-range-floor", "forecast": [0.6] * 4, "sigma": 1.1, "serviceLevel": 0.9,
     "expected": planning_range([0.6] * 4, 1.1, 0.9, 4)},
]

json.dump(out, open(sys.argv[1], "w", encoding="utf-8"), indent=2)
for c in out["cases"]:
    e = c["expected"]
    print(f'{c["id"]:28} z={e["z"]:.4f} SS={e["safetyStock"]:8.2f} ROP={e["reorderPoint"]:8.2f} '
          f'S={e["orderUpToLevel"]:8.2f} IP={e["inventoryPosition"]:6.1f} due={e["atOrBelowReorderPoint"]!s:5} '
          f'raw={e["rawOrderQuantity"]:8.2f} order={e["suggestedOrder"]:6.0f}')
