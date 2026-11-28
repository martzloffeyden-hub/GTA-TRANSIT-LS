# Extracts every bus shelter / bus stop sign placed in the map, plus bus car generators (depots),
# straight from the game archives the game really loads (OpenIV "mods" copy wins over the original).
# Read-only. Output: data/stops_raw.csv, data/cargens_raw.csv, data/extract_log.txt
# Needs PyMateria (the Python RPF reader bundled with the Sollumz Blender add-on). The archives are opened
# through its own key handling at runtime: this script and this repository contain no key material.
# Usage:  python extract_stops.py "<GTA V folder>"      (or set GTAV_DIR)
#         set PYMATERIA_SITE=<site-packages folder containing pymateria> if it is not importable already.
import io, math, os, site, struct, sys, zlib
if os.environ.get("PYMATERIA_SITE"): site.addsitedir(os.environ["PYMATERIA_SITE"])
from pymateria.rpf7 import PackFile

G = sys.argv[1] if len(sys.argv) > 1 else os.environ.get("GTAV_DIR")
if not G or not os.path.isdir(G): sys.exit("Pass the GTA V folder as argument or set GTAV_DIR")
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data")

def joaat(s):
    h = 0
    for c in s.lower().encode():
        h = (h + c) & 0xFFFFFFFF; h = (h + (h << 10)) & 0xFFFFFFFF; h ^= h >> 6
    h = (h + (h << 3)) & 0xFFFFFFFF; h ^= h >> 11; h = (h + (h << 15)) & 0xFFFFFFFF
    return h

STOPS = ["prop_busstop_02", "prop_busstop_04", "prop_busstop_05", "prop_bus_stop_sign"]
BUSES = ["bus", "coach", "airbus", "rentalbus", "tourbus", "pbus", "pbus2"]
# Cross-check against Map Editor's ObjectList.ini values (signed int32).
assert joaat("prop_busstop_02") == 2142033519 and joaat("prop_bus_stop_sign") == (-1022684418) & 0xFFFFFFFF
assert joaat("bus") == (-713569950) & 0xFFFFFFFF and joaat("airbus") == 1283517198
STOP_H = {struct.pack("<I", joaat(n)): n for n in STOPS}
BUS_H = {struct.pack("<I", joaat(n)): n for n in BUSES}

def archives():
    """(priority, label, path) of every archive that can hold ymaps, mods copy replacing the original."""
    res = []
    def pick(rel):
        m = os.path.join(G, "mods", rel)
        return m if os.path.isfile(m) else os.path.join(G, rel)
    for n in sorted(os.listdir(G)):
        if n.lower().startswith("x64") and n.lower().endswith(".rpf"):
            res.append((0, n, pick(n)))
    res.append((1, "update.rpf", pick(os.path.join("update", "update.rpf"))))
    seen = set()
    for base, pr in ((os.path.join(G, "update", "x64", "dlcpacks"), 2), (os.path.join(G, "mods", "update", "x64", "dlcpacks"), 2)):
        for d in sorted(os.listdir(base)):
            if d.lower() in seen: continue
            rel = os.path.join("update", "x64", "dlcpacks", d, "dlc.rpf")
            p = pick(rel)
            if os.path.isfile(p):
                seen.add(d.lower())
                res.append((pr + (1 if d.lower().startswith("patchday") else 0), d, p))
    return res

def ok(v, lo, hi): return lo <= v <= hi and v == v

def scan_entities(data, ymap, label, out):
    for key, model in STOP_H.items():
        i = data.find(key)
        while i >= 0:
            s = i - 8
            if s >= 0 and s + 0x48 <= len(data):
                x, y, z = struct.unpack_from("<3f", data, s + 0x20)
                qx, qy, qz, qw = struct.unpack_from("<4f", data, s + 0x30)
                sxy, sz = struct.unpack_from("<2f", data, s + 0x40)
                qn = math.sqrt(qx*qx + qy*qy + qz*qz + qw*qw)
                if ok(x, -4500, 4500) and ok(y, -4500, 8500) and ok(z, -200, 1500) and abs(qn - 1) < 0.01 and ok(sxy, .5, 2) and ok(sz, .5, 2):
                    # ymap stores the inverse rotation for world entities; yaw of the real orientation:
                    yaw = math.degrees(math.atan2(2*(qw*qz + qx*qy), 1 - 2*(qy*qy + qz*qz)))
                    tilt = math.degrees(math.acos(max(-1, min(1, 1 - 2*(qx*qx + qy*qy)))))
                    out.append((model, x, y, z, -yaw, tilt, ymap, label))
            i = data.find(key, i + 1)

def scan_cargens(data, ymap, label, out):
    for key, model in BUS_H.items():
        i = data.find(key)
        while i >= 0:
            # CCarGen: position(vec3)+pad, orientX, orientY, perpendicularLength, carModel @0x1C
            s = i - 0x1C
            if s >= 0:
                x, y, z = struct.unpack_from("<3f", data, s)
                ox, oy, pl = struct.unpack_from("<3f", data, s + 0x10)
                if ok(x, -4500, 4500) and ok(y, -4500, 8500) and ok(z, -200, 1500) and ok(math.hypot(ox, oy), .5, 20) and ok(pl, .5, 20):
                    out.append((model, x, y, z, math.degrees(math.atan2(-ox, oy)), ymap, label))
            i = data.find(key, i + 1)

def main():
    log = open(os.path.join(OUT, "extract_log.txt"), "w", encoding="utf-8")
    best = {}  # ymap name -> (priority, label, stops, cargens)
    for pr, label, path in archives():
        try:
            pf = PackFile.import_rpf(path)
            alle = pf.get_all_entries()
        except Exception as ex:
            log.write("FAIL_ARCHIVE %s %s\n" % (path, ex)); continue
        n = 0
        for a in alle:
            fp = str(a.full_path).lower()
            if not fp.endswith(".ymap"): continue
            name = fp.rsplit("/", 1)[-1]
            try:
                b = io.BytesIO(); a.entry.export(b); raw = b.getvalue()
                data = zlib.decompress(raw[16:], -15) if raw[:4] == b"RSC7" else raw
            except Exception as ex:
                log.write("FAIL_YMAP %s/%s %s\n" % (label, fp, ex)); continue
            n += 1
            st, cg = [], []
            scan_entities(data, name, label, st); scan_cargens(data, name, label, cg)
            prev = best.get(name)
            if prev is None or pr >= prev[0]:
                best[name] = (pr, label, st, cg)
        log.write("ARCHIVE %s prio=%d ymaps=%d\n" % (path, pr, n)); log.flush()
        print(label, n, flush=True)
    stops, cars = [], []
    for name, (pr, label, st, cg) in best.items():
        stops += st; cars += cg
    with open(os.path.join(OUT, "stops_raw.csv"), "w", encoding="utf-8") as f:
        f.write("model,x,y,z,heading,tilt,ymap,source\n")
        for r in sorted(stops, key=lambda r: (r[2], r[1])):
            f.write("%s,%.3f,%.3f,%.3f,%.2f,%.2f,%s,%s\n" % r)
    with open(os.path.join(OUT, "cargens_raw.csv"), "w", encoding="utf-8") as f:
        f.write("model,x,y,z,heading,ymap,source\n")
        for r in cars:
            f.write("%s,%.3f,%.3f,%.3f,%.2f,%s,%s\n" % r)
    log.write("STOPS %d CARGENS %d YMAPS %d\n" % (len(stops), len(cars), len(best)))
    print("STOPS", len(stops), "CARGENS", len(cars), "YMAPS", len(best))

main()
