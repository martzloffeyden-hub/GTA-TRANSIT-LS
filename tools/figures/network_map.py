# Draws docs/media/network.svg: schematic map of the real shelter coordinates and the lines in data/network.json.
# Dependency-free (standard library only).  Usage: python tools/figures/network_map.py [out.svg]
import json, math, os, sys
from xml.sax.saxutils import escape

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "docs", "media", "network.svg")
net = json.load(open(os.path.join(ROOT, "data", "network.json")))
stops = [(s[1], s[2]) for s in net["stops"]]            # world x, y of the 49 shelters (index = stop id)
DEPOT_ID, DEPOT = len(stops), (462.03, -611.67)          # same constants as tools/gen_network.py
COACH = [DEPOT_ID, 47, 48, 46]                           # coach D: depot -> Paleto Bay -> depot
pos = lambda i: DEPOT if i == DEPOT_ID else stops[i]
assert len(stops) == 49 and all(0 <= i <= DEPOT_ID for l in net["lines"].values() for i in l)

COL = {"1": "#F5B83D", "2": "#4FC3F7", "3": "#66D9A0", "4": "#F06292", "D": "#B388FF"}
BG, FG, DIM = "#0B1220", "#E6EDF7", "#5B6B85"
W, M = 1200, 40
city = [i for i in range(49) if pos(i)[1] < 1000]
XMIN, XMAX, YMIN, YMAX = -1650, 1050, -2150, 150
S = (W - 2 * M) / (XMAX - XMIN)
TOP = 80
H = int(TOP + (YMAX - YMIN) * S + M)
px = lambda x: M + (x - XMIN) * S
py = lambda y: TOP + (YMAX - y) * S

out = []
w = out.append
w('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d" width="%d" height="%d" font-family="Segoe UI, Arial, sans-serif">' % (W, H, W, H))
w('<rect width="%d" height="%d" fill="%s"/>' % (W, H, BG))
w('<text x="%d" y="44" font-size="26" font-weight="600" fill="%s">Transit LS network</text>' % (M, FG))
w('<text x="%d" y="66" font-size="14" fill="%s">49 shelters placed by the game (world coordinates, north up) - 4 city lines and the Dashound coach D</text>' % (M, DIM))

# grid every 500 m
for gx in range(-1500, 1001, 500):
    w('<line x1="%.1f" y1="%.1f" x2="%.1f" y2="%.1f" stroke="#16213A" stroke-width="1"/>' % (px(gx), py(YMAX), px(gx), py(YMIN)))
for gy in range(-2000, 101, 500):
    w('<line x1="%.1f" y1="%.1f" x2="%.1f" y2="%.1f" stroke="#16213A" stroke-width="1"/>' % (px(XMIN), py(gy), px(XMAX), py(gy)))

# lines (closed loops), drawn under the stops
for code in sorted(net["lines"]):
    pts = " ".join("%.1f,%.1f" % (px(pos(i)[0]), py(pos(i)[1])) for i in net["lines"][code] + net["lines"][code][:1])
    w('<polyline points="%s" fill="none" stroke="%s" stroke-width="3.2" stroke-linejoin="round" opacity="0.9"/>' % (pts, COL[code]))

served = {i for l in net["lines"].values() for i in l}
for i in city:
    x, y = px(pos(i)[0]), py(pos(i)[1])
    if i in served: w('<circle cx="%.1f" cy="%.1f" r="5" fill="%s" stroke="%s" stroke-width="1.5"/>' % (x, y, BG, FG))
    else: w('<circle cx="%.1f" cy="%.1f" r="2.8" fill="%s"/>' % (x, y, DIM))

# depot
dx, dy = px(DEPOT[0]), py(DEPOT[1])
w('<rect x="%.1f" y="%.1f" width="12" height="12" fill="%s" stroke="%s" stroke-width="2"/>' % (dx - 6, dy - 6, COL["D"], FG))
w('<text x="%.1f" y="%.1f" font-size="13" font-weight="600" fill="%s">Depot (LS Transit yard)</text>' % (dx + 12, dy + 5, FG))

# labels of served stops: greedy placement away from dots and earlier labels
boxes = [(px(pos(i)[0]) - 7, py(pos(i)[1]) - 7, px(pos(i)[0]) + 7, py(pos(i)[1]) + 7) for i in city] + [(dx - 8, dy - 8, dx + 150, dy + 10)]
def hit(b): return any(not (b[2] < o[0] or b[0] > o[2] or b[3] < o[1] or b[1] > o[3]) for o in boxes)
for i in sorted(served - {DEPOT_ID}, key=lambda i: (pos(i)[1], pos(i)[0])):
    x, y = px(pos(i)[0]), py(pos(i)[1])
    t = str(i); tw = 8 * len(t) + 2
    best = None
    for ddx, ddy in ((9, -6), (9, 14), (-9 - tw, -6), (-9 - tw, 14), (-tw / 2, -12), (-tw / 2, 22), (16, 4), (-16 - tw, 4)):
        b = (x + ddx, y + ddy - 11, x + ddx + tw, y + ddy + 2)
        if not hit(b): best = (ddx, ddy, b); break
    if best is None: best = (9, -6, (x + 9, y - 17, x + 9 + tw, y - 4))
    boxes.append(best[2])
    w('<text x="%.1f" y="%.1f" font-size="12" fill="%s">%s</text>' % (x + best[0], y + best[1], FG, t))

# Paleto Bay inset (coach stops 46-48, 6.8 km north of the depot, own scale)
bx0, by0, bw, bh = px(150), py(150), px(1050) - px(150), py(-500) - py(150)
w('<rect x="%.1f" y="%.1f" width="%.1f" height="%.1f" rx="8" fill="#0F1A30" stroke="%s" stroke-width="1.5"/>' % (bx0, by0, bw, bh, COL["D"]))
w('<text x="%.1f" y="%.1f" font-size="14" font-weight="600" fill="%s">Paleto Bay (inset, own scale)</text>' % (bx0 + 14, by0 + 24, FG))
ps = [stops[i] for i in COACH[1:]]
ix0, ix1 = min(p[0] for p in ps), max(p[0] for p in ps)
iy0, iy1 = min(p[1] for p in ps), max(p[1] for p in ps)
k = (bw - 150) / (ix1 - ix0)
ipx = lambda x: bx0 + 75 + (x - ix0) * k
ipy = lambda y: by0 + bh - 70 - (y - iy0) * k
ipts = " ".join("%.1f,%.1f" % (ipx(p[0]), ipy(p[1])) for p in ps)
w('<polyline points="%s" fill="none" stroke="%s" stroke-width="3.2" stroke-linejoin="round"/>' % (ipts, COL["D"]))
for i in COACH[1:]:
    x, y = ipx(stops[i][0]), ipy(stops[i][1])
    w('<circle cx="%.1f" cy="%.1f" r="5.5" fill="%s" stroke="%s" stroke-width="1.5"/>' % (x, y, BG, FG))
    w('<text x="%.1f" y="%.1f" font-size="12" fill="%s">%d</text>' % (x + 9, y - 8, FG, i))
w('<text x="%.1f" y="%.1f" font-size="12" fill="%s">stops 47, 48 (southbound), 46 (northbound), then back</text>' % (bx0 + 14, by0 + bh - 14, DIM))

# link depot -> inset
km = (stops[46][1] - DEPOT[1]) / 1000.0
w('<line x1="%.1f" y1="%.1f" x2="%.1f" y2="%.1f" stroke="%s" stroke-width="2.4" stroke-dasharray="6 5"/>' % (dx, dy - 8, dx, by0 + bh, COL["D"]))
w('<text x="%.1f" y="%.1f" font-size="12" fill="%s">coach D, %.1f km north</text>' % (dx + 8, (dy + by0 + bh) / 2 + 4, COL["D"], km))

# legend + scale bar (bottom left, empty sea/hills area of the map)
lx, ly = M + 14, py(-1560)
w('<rect x="%d" y="%.1f" width="250" height="%d" rx="8" fill="#0F1A30" stroke="#22304D"/>' % (M, ly - 22, 30 + 22 * 6 + 38))
for n, code in enumerate(["1", "2", "3", "4", "D"]):
    yy = ly + 22 * n
    cnt = len(net["lines"][code]) if code in net["lines"] else len(COACH)
    w('<line x1="%d" y1="%.1f" x2="%d" y2="%.1f" stroke="%s" stroke-width="4"/>' % (lx, yy, lx + 28, yy, COL[code]))
    label = "Coach D (Dashound), %d stops" % len(COACH) if code == "D" else "City line %s, %d stops" % (code, cnt)
    w('<text x="%d" y="%.1f" font-size="13" fill="%s">%s</text>' % (lx + 38, yy + 4, FG, escape(label)))
yy = ly + 22 * 5
w('<circle cx="%d" cy="%.1f" r="2.8" fill="%s"/><text x="%d" y="%.1f" font-size="13" fill="%s">shelter not on any line</text>' % (lx + 14, yy, DIM, lx + 38, yy + 4, FG))
sx0, sy = lx, yy + 26
w('<line x1="%.1f" y1="%.1f" x2="%.1f" y2="%.1f" stroke="%s" stroke-width="2"/>' % (sx0, sy, sx0 + 500 * S, sy, FG))
w('<text x="%.1f" y="%.1f" font-size="12" fill="%s">500 m</text>' % (sx0 + 500 * S + 8, sy + 4, FG))
w('</svg>')

os.makedirs(os.path.dirname(OUT), exist_ok=True)
open(OUT, "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")
assert os.path.getsize(OUT) > 2000 and "".join(out).count("<circle") >= 49
print("wrote", os.path.relpath(OUT, ROOT), "stops", len(stops) + 1, "lines", len(net["lines"]) + 1)
