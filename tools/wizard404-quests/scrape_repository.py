r"""
Imlight
Copyright (C) 2026 Niduus

Download every quest page of The Repository wiki (therepository.fandom.com) and turn it into data: each quest's steps
in order, its dialog in order with the situation each part is spoken in, its characters, the quest before and after,
and its string table (WizQst...). It changes no quest file.

It lists the pages through the wiki's own API (every page that uses the Quest template) and reads them 50 at a time,
a few requests in parallel. Pages are saved into repository\ (kept on this PC only, see .gitignore); a page saved
already is read again only with --refresh or when the wiki has a newer version of it.

Usage (from this folder):
  python scrape_repository.py [--refresh] [--workers 4] [--only "Stakes and Stones|I Loathe Lucy"]
Output: out\repository\quests.json   one record per quest (see parse())
        out\repository\matched.txt   our quest code for each page (by title and world), and the pages we have no quest for
"""
import argparse
import concurrent.futures
import glob
import json
import os
import re
import threading
import time
import urllib.parse
import urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
API = "https://therepository.fandom.com/api.php"
PAGES = os.path.join(HERE, "repository")
OUT = os.path.join(HERE, "out", "repository")
GUIDE = os.path.join(HERE, "..", "..", "..", "Server", "id-lookup", "quest-guide.txt")
HEADERS = {"User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) quest-data-reader"}
_log_lock = threading.Lock()


def log(msg):
    with _log_lock:
        print(f"[{time.strftime('%H:%M:%S')}] {msg}", flush=True)


def api(params, tries=4):
    url = API + "?" + urllib.parse.urlencode({**params, "format": "json", "formatversion": "2"})
    for attempt in range(tries):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers=HEADERS), timeout=60) as r:
                return json.loads(r.read().decode("utf-8"))
        except Exception as e:  # a busy wiki: wait and try again, then give up on this request only
            if attempt == tries - 1:
                raise
            log(f"  request failed ({e}); retrying")
            time.sleep(2 * (attempt + 1))


def list_quest_pages():
    """{title: last revision id} of every article that uses Template:Quest."""
    pages, cont = {}, {}
    while True:
        d = api({"action": "query", "generator": "embeddedin", "geititle": "Template:Quest", "geinamespace": 0,
                 "geilimit": 500, "prop": "info", **cont})
        for p in d.get("query", {}).get("pages", []):
            pages[p["title"]] = p.get("lastrevid", 0)
        log(f"  listed {len(pages)} quest pages")
        if "continue" not in d:
            return pages
        cont = d["continue"]


def page_file(title):
    return os.path.join(PAGES, re.sub(r'[\\/:*?"<>|]', "_", title) + ".json")


def fetch_batch(titles):
    d = api({"action": "query", "prop": "revisions", "rvprop": "content|ids", "rvslots": "main",
             "titles": "|".join(titles)})
    saved = 0
    for p in d.get("query", {}).get("pages", []):
        rev = (p.get("revisions") or [{}])[0]
        text = rev.get("slots", {}).get("main", {}).get("content")
        if text is None:
            continue
        with open(page_file(p["title"]), "w", encoding="utf-8") as fh:
            json.dump({"title": p["title"], "revid": rev.get("revid", 0), "wikitext": text}, fh, ensure_ascii=False)
        saved += 1
    return saved


# ---- wikitext to data ----

FILE = re.compile(r"\[\[File:([^|\]]+)(?:\|[^\]]*)?\]\]")
LINK = re.compile(r"\[\[(?:[^|\]]*\|)?([^\]]*)\]\]")


def plain(s):
    """Wikitext to text: files dropped, links to their label, templates, bold/italics and tags removed."""
    s = FILE.sub("", s)
    s = LINK.sub(r"\1", s)
    s = re.sub(r"\{\{[^{}]*\}\}", "", s)
    s = re.sub(r"<br\s*/?>", " ", s)
    s = re.sub(r"<[^>]+>", "", s)
    s = s.replace("'''", "").replace("''", "").replace("&mdash;", "-").replace("&nbsp;", " ")
    return re.sub(r"\s+", " ", s).strip()


def section(text, name):
    m = re.search(r"^==\s*" + re.escape(name) + r"\s*==\s*$(.*?)(?=^==[^=]|\Z)", text, re.M | re.S)
    return m.group(1) if m else ""


def infobox(text):
    m = re.search(r"\{\{Quest\s*(.*?)\n\}\}", text, re.S)
    out = {}
    for line in (m.group(1) if m else "").split("\n"):
        k = re.match(r"\s*\|\s*(\w+)\s*=\s*(.*)", line)
        if k:
            out[k.group(1)] = k.group(2).strip()
    return out


def parse_goal(line):
    """'#Defeat [[File:X.png|28px|middle|Bauk]] Bauk' -> {verb, target, count, icon, text}."""
    raw = line.lstrip("#*: ").strip()
    icons = FILE.findall(raw)
    before = plain(raw.split("[[File:")[0]) if "[[File:" in raw else ""
    after = plain(FILE.split(raw, maxsplit=1)[-1]) if icons else plain(raw)
    text = plain(raw)
    verb = before or text.split(" ")[0]
    count = None
    m = re.match(r"(.*?)\s*(\d+)$", verb)
    if m and m.group(1):
        verb, count = m.group(1), int(m.group(2))
    m = re.match(r"(\d+)\s+(.*)", after)
    if m:
        count, after = int(m.group(1)), m.group(2)
    return {"verb": verb.strip(), "target": after.strip(), "count": count, "icon": icons[0].strip() if icons else "",
            "text": text, "sub": line.startswith("##")}


SOUND_TPL = re.compile(r"\{\{D\|([^}|]+)[^}]*\}\}")
SOUND_NOTE = re.compile(r"<!--\s*([^>]*?)\s*-->")
SPEAKER = re.compile(r"'''(.*?)'''\s*:?")


def parse_line(s, note):
    """':[[File:P.png|..]] {{D|X 001.mp3}} '''[[Who]]''': text' (the colon in or after the bold) ->
    {speaker, text, portrait, sound}; sound is the game's sound file name without .mp3 (Sandiago_AR-PreWL_001)."""
    body = s.lstrip(":").strip()
    portrait = (FILE.findall(body) or [""])[0].strip()
    m = SOUND_TPL.search(body)
    sound = m.group(1).strip() if m else note
    sound = re.sub(r"\.mp3$", "", sound or "", flags=re.I).replace(" ", "_")
    body = SOUND_TPL.sub("", FILE.sub("", body)).strip()
    sp = SPEAKER.match(body)
    speaker = plain(sp.group(1)).rstrip(":") if sp else ""
    text = plain(body[sp.end():] if sp else body).lstrip(": ").strip()
    return {"speaker": speaker, "text": text, "portrait": portrait, "sound": sound}


def parse_dialogue(sec):
    """[{context, lines: [{speaker, text, portrait, sound}]}] in page order; a context is the wiki's '(''After ...'')'
    line. A line's sound file comes from its {{D|..mp3}} or the <!--..--> note above it."""
    parts, cur, note = [], None, ""
    for line in sec.split("\n"):
        s = line.strip()
        n = SOUND_NOTE.fullmatch(s)
        if n:
            note = n.group(1)
            continue
        s = SOUND_NOTE.sub("", s).strip()
        if not s or s.startswith("<center>") or s.startswith("{{"):
            continue
        ctx = re.match(r"^\(''(.*)''\)(?:<br>)?(.*)$", s)
        if ctx:
            cur = {"context": plain(ctx.group(1)), "lines": []}
            if plain(ctx.group(2)):
                cur["note"] = plain(ctx.group(2))
            parts.append(cur)
            continue
        if s.startswith(":"):
            if cur is None:
                cur = {"context": "", "lines": []}
                parts.append(cur)
            cur["lines"].append(parse_line(s, note))
            note = ""
    return parts


_t = parse_line(":[[File:P A.png|28px|S]] {{D|Sandiago AR-PreWL 001.mp3}} '''[[Sandiago]]''': Wizard, go!", "")
assert _t == {"speaker": "Sandiago", "text": "Wizard, go!", "portrait": "P A.png", "sound": "Sandiago_AR-PreWL_001"}, _t
_t = parse_line(":[[File:P.png|28px|middle|C]] '''[[Commander Ahk'To]]:''' Silence! Your [[Lucy|fumbling]].", "C_DM_076")
assert _t == {"speaker": "Commander Ahk'To", "text": "Silence! Your fumbling.", "portrait": "P.png", "sound": "C_DM_076"}, _t


def parse(page):
    text = page["wikitext"]
    box = infobox(text)
    goals = [parse_goal(l) for l in section(text, "Quest Goals").split("\n") if l.strip().startswith("#")]
    chars = []
    for l in section(text, "Characters").split("\n"):
        m = re.match(r"\*\s*'''(.*?)'''(?:\s*\(?([A-Z])\)?)?\s*(?:<small>\((.*?)\)</small>)?\s*(?:&mdash;|-)?\s*(.*)", l.strip())
        if m:
            chars.append({"name": plain(m.group(1)), "sound": m.group(3) or "", "voice": plain(m.group(4))})
    return {
        "title": page["title"],
        "revid": page.get("revid", 0),
        "world": plain(box.get("world", "")),
        "type": plain(box.get("type", "")),
        "level": plain(box.get("level", "")),
        "prev": [plain(x) for x in re.split(r"<br\s*/?>|,(?![^\[]*\]\])", box.get("prev", "")) if plain(x)],
        "next": [plain(x) for x in re.split(r"<br\s*/?>|,(?![^\[]*\]\])", box.get("next", "")) if plain(x)],
        "strings": plain(box.get("id", "")),
        "goals": goals,
        "characters": chars,
        "dialogue": parse_dialogue(section(text, "Dialogue")),
        "incomplete": sorted(set(re.findall(r"\{\{(Missing\w*)", text))),
    }


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower().replace("&", "and"))


def our_quests():
    out = {}
    if os.path.exists(GUIDE):
        for line in open(GUIDE, encoding="utf-8"):
            c = line.rstrip("\n").split("\t")
            if len(c) > 6 and c[0]:
                out.setdefault(norm(c[1]), []).append((c[0], c[6].split("/")[0]))
    return out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--refresh", action="store_true")
    ap.add_argument("--workers", type=int, default=4)
    ap.add_argument("--only", default="", help="page titles separated by |")
    args = ap.parse_args()
    os.makedirs(PAGES, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    t0 = time.time()

    if args.only:
        wanted = {t.strip(): 0 for t in args.only.split("|") if t.strip()}
    else:
        log("Listing the wiki's quest pages ...")
        wanted = list_quest_pages()
    todo = []
    for title, rev in wanted.items():
        path = page_file(title)
        if args.refresh or args.only or not os.path.exists(path):
            todo.append(title)
            continue
        try:
            if rev and json.load(open(path, encoding="utf-8")).get("revid", 0) != rev:
                todo.append(title)
        except (OSError, ValueError):
            todo.append(title)
    log(f"{len(wanted)} quest pages, {len(wanted) - len(todo)} saved already, {len(todo)} to download")

    batches = [todo[i:i + 50] for i in range(0, len(todo), 50)]
    done = 0
    with concurrent.futures.ThreadPoolExecutor(max(1, args.workers)) as pool:
        futures = {pool.submit(fetch_batch, b): b for b in batches}
        for f in concurrent.futures.as_completed(futures):
            try:
                done += f.result()
            except Exception as e:
                log(f"  a batch failed ({e}): {', '.join(futures[f][:3])} ...")
            log(f"  downloaded {done}/{len(todo)} pages")

    log("Reading pages ...")
    quests, bad = [], []
    files = [page_file(t) for t in wanted if os.path.exists(page_file(t)) or log(f"  {t}: not on the wiki")]         if args.only else [os.path.join(PAGES, f) for f in os.listdir(PAGES) if f.endswith(".json")]  # glob skips "...Is Hard to Find.json"
    for path in files:
        try:
            page = json.load(open(path, encoding="utf-8"))
            quests.append(parse(page))
        except Exception as e:  # one odd page is listed, the rest go on
            bad.append(f"{os.path.basename(path)}: {e}")
    quests.sort(key=lambda q: (q["world"], q["title"]))

    ours = our_quests()
    lines, unmatched = [], 0
    for q in quests:
        cands = ours.get(norm(q["title"]), [])
        code = cands[0][0] if len(cands) == 1 else next((c for c, w in cands if norm(w) == norm(q["world"])),
                                                        cands[0][0] if cands else "")
        q["code"] = code
        unmatched += not code
        lines.append(f"{code or '(none)':24} {q['world'][:14]:14} {q['title']}  ({len(q['goals'])} steps, "
                     f"{sum(len(p['lines']) for p in q['dialogue'])} lines{', ' + ', '.join(q['incomplete']) if q['incomplete'] else ''})")
    json.dump(quests, open(os.path.join(OUT, "quests.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    with open(os.path.join(OUT, "matched.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"{len(quests)} pages, {len(quests) - unmatched} matched to our quests, {unmatched} not.\n\n")
        fh.write("\n".join(lines) + "\n")
        if bad:
            fh.write(f"\nCould not read {len(bad)} pages:\n" + "\n".join(bad) + "\n")
    for b in bad[:10]:
        log(f"  could not read {b}")
    log(f"Done in {time.time() - t0:.0f}s: {len(quests)} quests ({len(quests) - unmatched} matched to ours, "
        f"{len(bad)} unreadable). Data: {os.path.join(OUT, 'quests.json')}")


if __name__ == "__main__":
    main()
