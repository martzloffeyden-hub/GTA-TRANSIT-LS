# Orders each line's stops into the loop that best respects the served travel direction
# (Held-Karp over: distance x direction mismatch on leaving and on arriving). Prints hops for review.
import csv, math, os, itertools
D = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data")
rows = list(csv.DictReader(open(os.path.join(D, "stops_raw.csv"))))
u = []
for r in rows:
    x, y = float(r["x"]), float(r["y"])
    if any(math.hypot(x - a[1], y - a[2]) < 3 for a in u): continue
    u.append([r["model"], x, y, float(r["z"]), float(r["heading"])])
u.sort(key=lambda a: (round(a[2] / 400), a[1]))
def Dir(h): r = math.radians(h); return (-math.sin(r), math.cos(r))
S = [(a[1], a[2], Dir(a[4] + 90)) for a in u]
def hop(i, j):
    xi, yi, ti = S[i]; xj, yj, tj = S[j]
    dx, dy = xj - xi, yj - yi; d = math.hypot(dx, dy); v = (dx / d, dy / d)
    c1 = ti[0] * v[0] + ti[1] * v[1]; c2 = v[0] * tj[0] + v[1] * tj[1]
    pen = d * (0.8 * (1 - c1) + 0.8 * (1 - c2)) + (400 if c1 < -0.34 else 0) + (400 if c2 < -0.34 else 0)
    return d + pen, d, math.degrees(math.acos(max(-1, min(1, c1)))), math.degrees(math.acos(max(-1, min(1, c2))))
def loop(ids):
    n = len(ids); best = {}
    for k in range(1, n): best[(1 | (1 << k), k)] = (hop(ids[0], ids[k])[0], 0)
    for size in range(3, n + 1):
        for sub in itertools.combinations(range(1, n), size - 1):
            m = 1
            for s in sub: m |= 1 << s
            for k in sub:
                pm = m & ~(1 << k)
                best[(m, k)] = min((best[(pm, p)][0] + hop(ids[p], ids[k])[0], p) for p in sub if p != k and (pm, p) in best)
    full = (1 << n) - 1
    cost, last = min((best[(full, k)][0] + hop(ids[k], ids[0])[0], k) for k in range(1, n))
    order, m, k = [], full, last
    while k != 0:
        order.append(k); pk = best[(m, k)][1]; m &= ~(1 << k); k = pk
    return [ids[0]] + [ids[i] for i in reversed(order)], cost
# Final networks (reviewed): one shelter per arena bay, opposite-side twins kept apart.
LINES = {
    "1": [45, 43, 44, 39, 42, 41, 36, 17, 9, 22, 38, 40],
    "2": [23, 25, 27, 29, 19, 18, 32, 31, 24],
    "3": [35, 34, 20, 14, 12, 13, 15, 16, 21],
    "4": [11, 10, 6, 8, 12],
}
FINAL = {}
for name, ids in LINES.items():
    order, cost = loop(ids)
    FINAL[name] = order
    tot = sum(hop(a, b)[1] for a, b in zip(order, order[1:] + order[:1]))
    bad = sum((hop(a, b)[2] > 110) + (hop(a, b)[3] > 110) for a, b in zip(order, order[1:] + order[:1]))
    print("FINAL", name, order, "straight %.0f m mismatches %d" % (tot, bad))
import json
json.dump({"stops": [[a[0], round(a[1], 2), round(a[2], 2), round(a[3], 2), round(a[4], 2)] for a in u], "lines": FINAL},
          open(os.path.join(D, "network.json"), "w"), indent=1)
