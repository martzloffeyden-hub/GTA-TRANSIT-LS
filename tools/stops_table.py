# Dedupes the extracted shelters and prints id, position, shelter heading and the served travel heading
# (road lies behind the shelter's +Y axis: three opposite-side pairs agree; the mod re-checks on the road network).
import csv, math, os, sys
D = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data")
rows = list(csv.DictReader(open(os.path.join(D, "stops_raw.csv"))))
u = []
for r in rows:
    x, y = float(r["x"]), float(r["y"])
    if any(math.hypot(x - a[1], y - a[2]) < 3 for a in u): continue
    u.append([r["model"], x, y, float(r["z"]), float(r["heading"])])
u.sort(key=lambda a: (round(a[2] / 400), a[1]))
def norm(h): return (h + 180) % 360 - 180
for i, a in enumerate(u):
    a.append(norm(a[4] + 90))
    print("%2d %-18s %8.1f %8.1f %6.1f h=%7.1f serve=%7.1f" % (i, a[0], a[1], a[2], a[3], a[4], a[5]))
