r"""
Imlight
Copyright (C) 2026 Niduus

Where dungeon exits lead, from Wizard404's zone API, for the dungeons whose exits the server only guesses.

The game's zone files never say where a dungeon's exit goes; SpiralDB has it only for zones someone captured, and
make_dungeon_teleports.py pairs the rest by name (DungeonTeleports/GameFiles.json). Wizard404's zone records say which
zones each zone connects to ("connected_to") and where each sigil leads ("sigil_entries"). This reads them and, for each
dungeon, writes the zone its exit leads to and the spot to land on there: the outside zone's spot named for the dungeon
("From DM_Z05_I04_Staircase"), else the spot nearest the sigil that leads in. It changes no server file.

Reads only the documented JSON API (https://wizard404.com/api/v1), as llms.txt asks: under its limit (60 calls a minute
without a key, more with one: set WIZARD404_API_KEY), honoring Retry-After, stopping on 401/403. Answers are kept in
out\w404-zones\, so a second run is instant and an interrupted run carries on where it stopped.

Usage (from this folder):
  python wizard404_exits.py              the dungeons with no captured exit (SpiralDB ZoneTransfer)
  python wizard404_exits.py --all        every indoor zone Wizard404 lists
  python wizard404_exits.py --only G14_DM/Interiors/DM_Z05_I04_Staircase
Output: out\wizard404-exits.json   [{Dungeon, ExitZone, Spot, How, Ours}]   (for DungeonTeleports, after review)
        out\wizard404-exits.txt    the same as a report: agreed, differs, new, not found
        out\wizard404-exits.log    what the run did
"""
import argparse
import glob
import json
import math
import os
import re
import sys
import threading
import traceback
import time
import urllib.error
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", "..", ".."))
SERVER = os.path.join(ROOT, "Server")
ZONES = os.path.join(HERE, "..", "wizard404-quests", "out", "repository", "zones.json")
OUT = os.path.join(HERE, "out")
CACHE = os.path.join(OUT, "w404-zones")
BASE = "https://wizard404.com/api/v1"
KEY = os.environ.get("WIZARD404_API_KEY", "")
PER_MINUTE = 110 if KEY else 58  # just under the site's limit
WORKERS = 4

_log_file = None
_lock = threading.Lock()


def log(msg):
    line = f"[{time.strftime('%H:%M:%S')}] {msg}"
    with _lock:
        print(line, flush=True)
        if _log_file:
            _log_file.write(line + "\n")
            _log_file.flush()


class Limiter:
    """At most PER_MINUTE calls a minute across all threads, spaced evenly."""

    def __init__(self, per_minute):
        self.gap, self.next, self.lock = 60.0 / per_minute, time.monotonic(), threading.Lock()

    def wait(self):
        with self.lock:
            now = time.monotonic()
            at = max(now, self.next)
            self.next = at + self.gap
        if at > now:
            time.sleep(at - now)


limiter = Limiter(PER_MINUTE)


def get(path, params=None, tries=6):
    url = BASE + path + ("?" + urllib.parse.urlencode(params) if params else "")
    headers = {"Accept": "application/json", "User-Agent": "dungeon-exits-reader/1.0 (python urllib)"}
    if KEY:
        headers["Authorization"] = "Bearer " + KEY
    for attempt in range(tries):
        limiter.wait()
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as r:
                return json.loads(r.read().decode("utf-8"))
        except urllib.error.HTTPError as e:
            if e.code == 404:
                return None
            if e.code in (401, 403):
                log(f"Access refused ({e.code}) for {url}. Stopping: the site's rules say not to work around this.")
                os._exit(2)
            if e.code in (429, 503):
                retry = e.headers.get("Retry-After")
                delay = float(retry) if retry and retry.replace(".", "").isdigit() else 20.0 * (attempt + 1)
                log(f"  {e.code} on {path}: waiting {delay:.0f}s (Retry-After)")
                time.sleep(delay)
                continue
            log(f"  HTTP {e.code} on {path}; retrying")
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            log(f"  network error on {path} ({e}); retrying in 10s")
            time.sleep(10)
    log(f"  gave up on {path}")
    return None


def save(name, data):
    """Writes one cache file. Threads can save the same zone at once (two searches return it): each writes its own
    temporary file, and a file already there is kept."""
    path = os.path.join(CACHE, name + ".json")
    if os.path.exists(path):
        return False
    tmp = f"{path}.{threading.get_ident()}.tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(data, fh)
    try:
        os.replace(tmp, path)
    except OSError:  # another thread saved it first (Windows refuses to replace a file another one has open)
        try:
            os.remove(tmp)
        except OSError:
            pass
        return False
    return True


def cached(name, fetch):
    path = os.path.join(CACHE, name + ".json")
    if os.path.exists(path):
        try:
            with open(path, encoding="utf-8") as fh:
                return json.load(fh)
        except (OSError, ValueError) as e:
            log(f"  cache file {name}.json unreadable ({e}); reading it again")
    data = fetch()
    if data is not None:
        save(name, data)
    return data


def zone_index():
    """Wizard404's zone list: template id -> zone path (its object name)."""
    out, page = {}, 1
    while True:
        d = cached(f"index-{page}", lambda: get("/zones", {"page": page, "per_page": 500}))
        data = (d or {}).get("data") or {}
        for z in data.get("items") or []:
            if z.get("objectName") and z.get("templateId"):
                out[int(z["templateId"])] = z["objectName"]
        if not (data.get("pagination") or {}).get("has_next"):
            return out
        page += 1


def zone_detail(tid):
    d = cached(str(tid), lambda: get(f"/zones/{tid}"))
    return (((d or {}).get("data") or {}).get("zone") or {}).get("parsed_data") or {}


def have(tid):
    return os.path.exists(os.path.join(CACHE, f"{tid}.json"))


def search(q):
    """One search call: every zone record it returns is kept (up to 100 full records a call). Returns how many were new."""
    try:
        d = get("/zones/search", {"q": q, "limit": 100})
        items = ((d or {}).get("data") or {}).get("zones") or []
        new = 0
        for item in items:
            tid = (item.get("parsed_data") or {}).get("template_id")
            if tid and save(str(tid), {"data": {"zone": item}}):
                new += 1
        log(f"    search '{q}': {len(items)} records, {new} new")
        return new
    except Exception as e:  # one bad search must not end the run; its zones are read one by one later
        log(f"    search '{q}' failed: {e!r}\n{traceback.format_exc()}")
        return 0


def prefetch(wanted, label):
    """Many records per call: search by each zone's folder ("Wallaru/Interiors"), then by its name's start ("WL_Z03"), then
    its whole name, each round only for zones still missing. What no search brings is read one by one afterwards."""
    rounds = (lambda p: p.rsplit("/", 1)[0], lambda p: "_".join(p.rsplit("/", 1)[-1].split("_")[:2]), lambda p: p.rsplit("/", 1)[-1])
    for n, key in enumerate(rounds, 1):
        missing = [p for p, t in wanted if not have(t)]
        if not missing:
            break
        queries = sorted({key(p) for p in missing})
        log(f"  {label}: {len(missing)} missing; search round {n}, {len(queries)} searches")
        with ThreadPoolExecutor(WORKERS) as pool:
            got = sum(pool.map(search, queries))
        log(f"  {label}: round {n} kept {got} new zone records")
    left = sum(not have(t) for _, t in wanted)
    log(f"  {label}: {left} left to read one by one")


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def known_exits():
    """Zone -> {destination zones} from the server's teleport data; and the zones SpiralDB captured."""
    ours, captured = {}, set()
    for folder, is_capture in ((os.path.join(SERVER, "spiraldb-cache", "ZoneTransfer"), True),
                               (os.path.join(SERVER, "spiraldb-extra", "ZoneTransfer"), True),
                               (os.path.join(SERVER, "spiraldb-extra", "DungeonTeleports"), False)):
        for f in glob.glob(os.path.join(folder, "*.json")):
            try:
                with open(f, encoding="utf-8-sig") as fh:
                    d = json.load(fh)
            except (OSError, ValueError):
                continue
            for z in d if isinstance(d, list) else [d]:
                name = z.get("ZoneName") or ""
                for t in z.get("Teleports") or []:
                    dz = (t.get("Teleport") or {}).get("m_destinationZone")
                    if dz and dz.lower() != name.lower():
                        ours.setdefault(name.lower(), set()).add(dz)
                        if is_capture:
                            captured.add(name.lower())
    return ours, captured


def landing(zone_rec, dungeon, sigil_tags):
    """The spot to land on in the outside zone: one named for the dungeon, else the one nearest its sigil."""
    if not zone_rec:
        return None, "outside zone not in zones.json"
    stem = norm(dungeon.split("/")[-1])
    words = [w for w in re.split(r"[_\W]+", dungeon.split("/")[-1]) if len(w) >= 4 and not re.match(r"^[A-Z]{2}$|^Z\d", w)]
    spots = zone_rec.get("SpotAt") or {}
    for name in spots:
        n = norm(name)
        if "from" in n and (stem in n or (words and all(norm(w) in n for w in words))):
            return name, f"spot '{name}' is named for the dungeon"
    sigils = [o for o in zone_rec.get("Objects") or []
              if any(norm(t) and norm(t) in norm(o.get("Tag")) for t in sigil_tags)]
    if sigils and spots:
        at = sigils[0]["At"]
        name, p = min(spots.items(), key=lambda kv: math.dist(kv[1][:2], at[:2]))
        if math.dist(p[:2], at[:2]) <= 1500:
            return name, f"spot '{name}' is nearest the sigil {sigils[0]['Tag']} ({math.dist(p[:2], at[:2]):.0f} away)"
    if sigils:
        at = sigils[0]["At"]
        return ",".join(f"{v:.1f}" for v in at[:3]) + ",0", f"beside the sigil {sigils[0]['Tag']} (no named spot near it)"
    return "Start", "no spot named for it and no sigil found; the zone's start"


def main():
    global _log_file
    ap = argparse.ArgumentParser()
    ap.add_argument("--all", action="store_true", help="every indoor zone, not only those with no captured exit")
    ap.add_argument("--only", default="", help="zone paths separated by |")
    args = ap.parse_args()
    os.makedirs(CACHE, exist_ok=True)
    _log_file = open(os.path.join(OUT, "wizard404-exits.log"), "w", encoding="utf-8")
    started = time.monotonic()
    log(f"Wizard404 zone API, {PER_MINUTE} calls a minute{' (with API key)' if KEY else ''}; cache {CACHE}")

    with open(ZONES, encoding="utf-8") as fh:
        our_zones = {z["Zone"].lower(): z for z in json.load(fh) if z.get("Zone")}
    ours, captured = known_exits()
    log(f"Our data: {len(our_zones)} zones, exits for {len(ours)} zones ({len(captured)} captured by SpiralDB).")

    index = zone_index()
    by_path = {p.lower(): t for t, p in index.items()}
    log(f"Wizard404 lists {len(index)} zones.")

    if args.only:
        wanted = [p for p in args.only.split("|") if p]
    else:
        wanted = [p for p in index.values() if "/Interiors/" in p and p.lower() in our_zones
                  and (args.all or p.lower() not in captured)]
        # And our own indoor zones Wizard404's list leaves out: looked up by path.
        wanted += [z["Zone"] for k, z in our_zones.items() if "/interiors/" in k and k not in by_path
                   and (args.all or k not in captured)]
    wanted = sorted(set(wanted), key=str.lower)
    unlisted = [p for p in wanted if p.lower() not in by_path]
    if unlisted:
        log(f"{len(unlisted)} of them are not in Wizard404's zone list; looking them up by path "
            f"({sum(not os.path.exists(os.path.join(CACHE, 'lookup-' + norm(p) + '.json')) for p in unlisted)} not cached).")

        def lookup(path):
            try:
                d = cached("lookup-" + norm(path), lambda: get("/zones/lookup", {"object_name": path}) or {"data": None})
            except Exception as e:
                log(f"    lookup {path} failed: {e!r}")
                return
            tid = ((d or {}).get("data") or {}).get("template_id")
            if tid:
                by_path[path.lower()] = int(tid)
            else:
                log(f"    {path}: Wizard404 has no zone with this path")

        with ThreadPoolExecutor(WORKERS) as pool:
            list(pool.map(lookup, unlisted))
        log(f"  found {sum(p.lower() in by_path for p in unlisted)} of {len(unlisted)} by path.")
    todo = [p for p in wanted if not os.path.exists(os.path.join(CACHE, f"{by_path.get(p.lower(), 0)}.json"))]
    log(f"{len(wanted)} dungeons to read, {len(wanted) - len(todo)} cached already; "
        f"searches fetch up to 100 at a time first; at worst {len(todo) * 60 / PER_MINUTE / 60:.0f} min.")

    prefetch([(p, by_path[p.lower()]) for p in wanted if p.lower() in by_path], "dungeons")
    details, done = {}, [0]

    def read(path):
        tid = by_path.get(path.lower())
        if not tid:
            log(f"    {path}: not in Wizard404's zone list; skipped")
            return
        fetched = not have(tid)
        try:
            details[path] = zone_detail(tid)
        except Exception as e:
            log(f"    {path} ({tid}) failed: {e!r}\n{traceback.format_exc()}")
            return
        if fetched:
            log(f"    read {path} ({tid}) on its own: {'ok' if details[path] else 'no record'}")
        done[0] += 1
        if done[0] % 25 == 0 or done[0] == len(wanted):
            log(f"  read {done[0]}/{len(wanted)}")

    with ThreadPoolExecutor(WORKERS) as pool:
        list(pool.map(read, wanted))

    # The zones they connect to: their sigils say which one is the way in, and so the way back out.
    # Wizard404's list leaves some zones out (Castle Darkmoor's G14_DM/DM_Z04_LandingZone2); their records have the name.
    around = sorted({t for rec in details.values() for t in (rec.get("relationships") or {}).get("connected_to") or []}
                    - {by_path.get(p.lower()) for p in wanted})
    log(f"Reading the {len(around)} zones they connect to, for their sigils "
        f"({sum(not os.path.exists(os.path.join(CACHE, f'{t}.json')) for t in around)} not cached).")
    prefetch([(index[t], t) for t in around if t in index], "connected zones")

    def read_around(tid):
        fetched = not have(tid)
        try:
            rec = zone_detail(tid)
        except Exception as e:
            log(f"    connected zone {tid} failed: {e!r}\n{traceback.format_exc()}")
            return
        if fetched:
            log(f"    read connected zone {index.get(tid) or rec.get('object_name') or tid} ({tid}) on its own: {'ok' if rec else 'no record'}")

    with ThreadPoolExecutor(WORKERS) as pool:
        list(pool.map(read_around, around))

    # Every sigil Wizard404 knows: dungeon -> [(outside zone, sigil tag)], from the outside zones we read or have cached.
    sigils_into, name_of = {}, dict(index)
    for f in glob.glob(os.path.join(CACHE, "*.json")):
        if os.path.basename(f).startswith("index-"):
            continue
        with open(f, encoding="utf-8") as fh:
            rec = (((json.load(fh) or {}).get("data") or {}).get("zone") or {}).get("parsed_data") or {}
        if rec.get("template_id") and rec.get("object_name"):
            name_of[int(rec["template_id"])] = rec["object_name"]
        for s in rec.get("sigil_entries") or []:
            if s.get("success_zone"):
                sigils_into.setdefault(s["success_zone"].lower(), []).append((rec.get("object_name"), s.get("sigil_tag") or ""))

    rows, report = [], {"agrees": [], "differs": [], "new": [], "unknown": []}
    for path in wanted:
        rec = details.get(path)
        if rec is None:
            report["unknown"].append(f"{path}: Wizard404 has no record")
            continue
        exits = [name_of[t] for t in (rec.get("relationships") or {}).get("connected_to") or [] if t in name_of]
        exits = [e for e in exits if e.lower() != path.lower()]
        mine = sorted(ours.get(path.lower(), set()))
        # The way out: a connected zone that has a sigil into this dungeon, else the one connected zone.
        into = [z for z, _ in sigils_into.get(path.lower(), []) if z]
        out = next((e for e in exits if e in into), None) or (exits[0] if len(exits) == 1 else None)
        if out is None:
            report["unknown"].append(f"{path}: connects to {', '.join(exits) or 'nothing'}; no single way out")
            continue
        tags = [t for z, t in sigils_into.get(path.lower(), []) if z == out]
        spot, how = landing(our_zones.get(out.lower()), path, tags)
        rows.append({"Dungeon": path, "ExitZone": out, "Spot": spot, "How": how, "Ours": mine})
        line = f"{path} -> {out} at {spot} ({how}); ours: {', '.join(mine) or 'none'}"
        if not mine:
            report["new"].append(line)
        elif out.lower() in (m.lower() for m in mine):
            report["agrees"].append(line)
        else:
            report["differs"].append(line)

    with open(os.path.join(OUT, "wizard404-exits.json"), "w", encoding="utf-8") as fh:
        json.dump(rows, fh, indent=1)
    # The server's file (spiraldb-extra/DungeonExits.json, read by DungeonExits.cs): the way out of each dungeon. A spot
    # only where the outside zone has one for it (named for the dungeon, or by its sigil); else the zone alone.
    server = [{"Zone": r["Dungeon"], "ExitZone": r["ExitZone"],
               "Spot": "" if r["Spot"] in (None, "Start") else r["Spot"], "How": r["How"]} for r in rows]
    with open(os.path.join(OUT, "DungeonExits.json"), "w", encoding="utf-8") as fh:
        json.dump(sorted(server, key=lambda x: x["Zone"].lower()), fh, indent=1)
    log(f"Server file: {os.path.join(OUT, 'DungeonExits.json')} ({len(server)} dungeons, "
        f"{sum(1 for x in server if x['Spot'])} with a spot). Copy it to Server\spiraldb-extra and data\imlight.")
    with open(os.path.join(OUT, "wizard404-exits.txt"), "w", encoding="utf-8") as fh:
        for kind, title in (("differs", "OUR EXIT GOES ELSEWHERE"), ("new", "WE HAVE NO EXIT"),
                            ("unknown", "WIZARD404 CANNOT SAY"), ("agrees", "AGREES WITH OURS")):
            fh.write(f"== {title} ({len(report[kind])})\n" + "".join(l + "\n" for l in sorted(report[kind])) + "\n")
    for kind in ("differs", "new", "unknown"):
        for line in sorted(report[kind]):
            log(f"  {kind}: {line}")
    log(f"Done in {time.monotonic() - started:.0f}s: {len(report['agrees'])} agree, {len(report['differs'])} differ, "
        f"{len(report['new'])} new, {len(report['unknown'])} unknown. Report: {os.path.join(OUT, 'wizard404-exits.txt')}")


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        log("Stopped; run again to carry on (answers so far are cached).")
        sys.exit(1)
    except Exception:
        log("Failed:\n" + traceback.format_exc() + "Run again to carry on (answers so far are cached).")
        sys.exit(1)
