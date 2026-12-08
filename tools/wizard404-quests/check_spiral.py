r"""
Imlight
Copyright (C) 2026 Niduus

Compare the steps of every quest with Spiral Tracker (spiraltracker.com) and list quests that look short of a step.
It changes no quest file.

The world pages are downloaded in parallel into spiral\ (kept on this PC only, see .gitignore); a page saved already
is used again unless --refresh. Our quests are read from the server's quest guide (Server\id-lookup\quest-guide.txt,
written when the server starts), so the game's own quests are checked too. Restart the server after changing quests
before checking again.

A tracker quest is matched to ours by its Wizard404 id, else by title. Two lists:
  FIGHTS  the tracker has more fight steps (mob, boss, elite, defeat-and-collect; "defeat 3" is one step) than our
          "Defeat" steps: the likeliest
          missing steps (Pingouin Some, Lose Some lacked its Megraine fight).
  STEPS   the tracker has more steps than ours (a step shown "x3" counts 3). Noisier: the tracker merges and splits
          steps differently, and talks that end in a forced fight show as one step on one side.
Tracker quests in dungeons are listed too; their fights are often the dungeon's, not a quest step.

Usage (from this folder):
  python check_spiral.py [--refresh] [--worlds novus,wallaru] [--guide ..\..\..\Server\id-lookup\quest-guide.txt]
Output: out\spiral\check-steps.txt
"""
import argparse
import html
import json
import os
import re
import time
import urllib.request
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
PAGES = os.path.join(HERE, "spiral")
ALIASES = os.path.join(HERE, "..", "..", "data", "imlight", "QuestCodeAliases.json")
WORLDS = ("wizardcity krokotopia marleybone mooshu dragonspyre grizzleheim celestia wysteria zafaria wintertusk avalon "
          "azteca aquila khrysalis polaris mirage empyrea karamelle lemuria darkmoor novus wallaru selenopolis "
          "ahmarra catacombs").split()
FIGHTS = {"mob", "boss", "elite", "d_and_c", "challenge_boss"}
NOT_STEPS = {"cheat"}  # notes on a fight, not a step of their own
PUSH = re.compile(r'self\.__next_f\.push\(\[1,"((?:[^"\\]|\\.)*)"\]\)')


def log(msg):
    print(f"[{time.strftime('%H:%M:%S')}] {msg}", flush=True)


def fetch(world, refresh):
    path = os.path.join(PAGES, world + ".html")
    if os.path.exists(path) and not refresh:
        return world, path, "saved"
    req = urllib.request.Request(f"https://spiraltracker.com/{world}", headers={"User-Agent": "Mozilla/5.0"})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            data = r.read()
    except Exception as e:  # one world failing leaves the rest to check
        return world, path if os.path.exists(path) else None, f"download failed ({e})"
    with open(path, "wb") as fh:
        fh.write(data)
    return world, path, f"downloaded {len(data) // 1024} KB"


def records(path):
    """The quest records the page embeds (Next.js flight data)."""
    text = open(path, encoding="utf-8").read()
    flight = "".join(json.loads('"' + m + '"') for m in PUSH.findall(text))
    out, dec = {}, json.JSONDecoder()
    for m in re.finditer(r'\{"_id":"', flight):
        try:
            obj, _ = dec.raw_decode(flight, m.start())
        except ValueError:
            continue
        if "steps" in obj and "name" in obj:
            out.setdefault(obj.get("uuid") or obj["_id"], obj)
    dungeon = {m.group(1) for part in text.split('<div id="quest-')[1:]
               if "instance-pill" in part and (m := re.match(r"(\d+)", part))}
    return list(out.values()), dungeon


def norm(s):
    return re.sub(r"[^a-z0-9]", "", html.unescape(s).lower().replace("(novus)", "").replace("&", "and"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--refresh", action="store_true")
    ap.add_argument("--worlds", default=",".join(WORLDS))
    ap.add_argument("--guide", default=os.path.join(HERE, "..", "..", "..", "Server", "id-lookup", "quest-guide.txt"))
    args = ap.parse_args()
    worlds = [w.strip() for w in args.worlds.split(",") if w.strip()]

    os.makedirs(PAGES, exist_ok=True)
    log(f"Getting {len(worlds)} Spiral Tracker pages ...")
    with ThreadPoolExecutor(8) as pool:
        pages = list(pool.map(lambda w: fetch(w, args.refresh), worlds))
    for world, _, how in pages:
        log(f"  {world}: {how}")

    ours, by_title = {}, {}
    with open(args.guide, encoding="utf-8") as fh:
        for line in fh:
            c = line.rstrip("\n").split("\t")
            if len(c) < 11 or not c[0]:
                continue
            labels = [x.strip() for x in c[10].split("|") if x.strip()]
            ours[c[0]] = dict(title=c[1], steps=len(labels), fights=sum(x.lower().startswith("defeat") for x in labels),
                              labels=labels)
            by_title.setdefault(norm(c[1]), []).append(c[0])
    aliases = {}
    if os.path.exists(ALIASES):
        a = json.load(open(ALIASES, encoding="utf-8"))
        aliases = a if isinstance(a, dict) else {}
    by_w404 = {}
    for code in ours:
        m = re.search(r"-W404-(\d+)$", code)
        if m:
            by_w404[m.group(1)] = code
    for k, v in aliases.items():
        m = re.search(r"-W404-(\d+)$", k)
        if m and v in ours:
            by_w404[m.group(1)] = v
    log(f"Read {len(ours)} of our quests from {os.path.abspath(args.guide)}")

    def match(rec):
        if str(rec.get("w404") or "") in by_w404:
            return by_w404[str(rec["w404"])]
        cands = by_title.get(norm(rec.get("name") or ""), [])
        return ([c for c in cands if "-W404-" not in c] or cands or [None])[0]

    fights, steps, unmatched, checked = [], [], [], 0
    for world, path, _ in pages:
        if not path:
            continue
        recs, dungeon_rows = records(path)
        for rec in recs:
            code = match(rec)
            if code is None:
                unmatched.append(f"{world:12} {rec.get('name')} (wizard404 {rec.get('w404')})")
                continue
            checked += 1
            st = [s for s in rec["steps"] if s.get("type") not in NOT_STEPS]
            n = lambda s: max(int(s.get("count") or 1), 1)
            t_steps = sum(n(s) for s in st)
            t_fights = [s for s in st if s.get("type") in FIGHTS]
            o = ours[code]
            where = " [dungeon]" if str(rec.get("id")) in dungeon_rows else ""
            head = f"{world:12} {code:22} {o['title'][:34]:34}{where}"
            if len(t_fights) > o["fights"]:
                foes = "; ".join(f"{s['type']} {re.sub(r'<[^>]+>', '', html.unescape(str(s.get('description') or '?')))[:40]}"
                                 for s in t_fights)
                fights.append(f"{head} fights ours {o['fights']} / tracker {len(t_fights)}: {foes}")
            if t_steps > o["steps"]:
                steps.append(f"{head} steps ours {o['steps']} / tracker {t_steps}\n"
                             f"{'':36} ours:    {' | '.join(o['labels'])}\n"
                             f"{'':36} tracker: {' | '.join(s['type'] + (f' x{n(s)}' if n(s) > 1 else '') for s in st)}")
        log(f"  {world}: {len(recs)} tracker quests")

    out_dir = os.path.join(HERE, "out", "spiral")
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, "check-steps.txt")
    with open(out, "w", encoding="utf-8") as fh:
        fh.write(f"{checked} tracker quests matched to ours, {len(unmatched)} not matched.\n\n")
        fh.write(f"FIGHTS: {len(fights)} quests where the tracker has more fights than ours\n")
        fh.write("".join(f"  {x}\n" for x in sorted(fights)))
        fh.write(f"\nSTEPS: {len(steps)} quests where the tracker has more steps than ours\n")
        fh.write("".join(f"  {x}\n" for x in sorted(steps)))
        fh.write(f"\nNOT MATCHED: {len(unmatched)}\n")
        fh.write("".join(f"  {x}\n" for x in sorted(unmatched)))
    log(f"Done: {checked} quests checked, {len(fights)} short of fights, {len(steps)} short of steps, "
        f"{len(unmatched)} not matched. Details: {out}")


if __name__ == "__main__":
    main()
