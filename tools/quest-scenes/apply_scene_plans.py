r"""
Encounter lines placed by reading, from a plan file (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

Nothing in the game files says reliably which step plays an encounter's line or who says it: the order of the text keys
places a line right about a third of the time, and a speaker's name follows only some of their lines. These encounters
were read instead: the lines, the steps, and the story part's unused voice files (each speaker's files run in script
order and their lengths follow the lines'). scene-plans.json holds the result, per quest:

  "who": {"mb": {"voice": "Moo_Bu_MS-CAT", "files": [21, 22]},        a speaker known from other quests' lines
          "cap": {"name": 26, "voice": "Golden_Horde_Captain_MS-CAT", "files": [1]},   named by a line of the text file
          "beast": {"name": "WizardMobs_00004119", "picture": "Portrait_Dog_Bankhar_B_MOB.dds"},
          "lucy": {"persona": "DM-GRAVE-NPC16C_Persona", "voice": "Lucy_Easton_DM-GRAVE", "files": [16]}},  persona of this story part
  "at":  {"start": [[0, "sa"], [1, "sb"]], "2": [[13, "mb"]]}           quest start / end of step 2 (0-based)
         "2^": ...                                                     end of step 2, before the lines it plays already
         "4c": ...                                                     what talk step 4's NPC says, if it says nothing yet
         "after:64": ...                                               right after line 64, wherever that plays
  "table": "WizQst1A0049"                                              the text file, when the quest names none of it

A speaker's files go to their lines in order ("mb!" marks a line of theirs with no file of its own); a speaker with no files is shown without a voice. A speaker "voice" also
gives name and portrait as other quests show them; a "name" line or key gives the name, and the portrait is the named
creature's ("mob": its name in Server\id-lookup\ids.csv, its template's icon) unless "picture" says otherwise.

Usage: python apply_scene_plans.py <Server folder> <scene-plans.json> <voices.json> <out folder> [--write <QuestTemplates folder>...]
voices.json: {sound path: bytes} of every file in the game's Sound_Dialogue wads.
"""
import copy, csv, glob, json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_scenes import wad_entries, GAME

server, plans_path, voices_path, out = sys.argv[1:5]
targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
qdir = os.path.join(server, "spiraldb-extra", "QuestTemplates")
plans = json.load(open(plans_path, encoding="utf-8"))
voices = json.load(open(voices_path))
os.makedirs(os.path.join(out, "QuestTemplates"), exist_ok=True)
T = "Imcodec.ObjectProperty.TypeCache.{}, Imcodec.ObjectProperty"
SHARED = "|_Shared|WorldData|GUI/NpcPortraits/"

# Who other quests show for a voice's speaker: (persona, name override, portrait), the most used.
known = {}
for f in glob.glob(os.path.join(qdir, "*.json")):
    for e in re.finditer(r'\{[^{}]*"m_soundFile":\s*"[^"]*/([A-Za-z_\-]+?)_[A-Za-z0-9\-]+_\d+\.mp3"[^{}]*\}', open(f, encoding="utf-8").read()):
        try:
            x = json.loads(e.group(0))
        except ValueError:
            continue
        if x.get("m_personaName") or x.get("m_nameOverride"):
            key = (x.get("m_personaName") or "", x.get("m_nameOverride") or "", x.get("m_picture") or "")
            known.setdefault(e.group(1), {}).setdefault(key, 0)
            known[e.group(1)][key] += 1

# The portrait other quests show for a persona, the most used.
faces = {}
for f in glob.glob(os.path.join(qdir, "*.json")):
    for m in re.finditer(r'"m_personaName":\s*"([^"]+)"[^{}]*?"m_picture":\s*"([^"]+)"', open(f, encoding="utf-8").read()):
        faces.setdefault(m.group(1), {}).setdefault(m.group(2), 0)
        faces[m.group(1)][m.group(2)] += 1

ids = {}
for row in csv.reader(open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8")):
    if len(row) > 5 and row[1] in ("Creature", "Npc") and row[2]:
        ids.setdefault(row[2].lower(), row[5])
icons = {}


def icon_of(name):
    path = ids.get((name or "").strip().lower())
    if not path:
        return ""
    if path not in icons:
        icons[path] = ""
        for _, d in wad_entries(os.path.join(GAME, "Root.wad"), lambda n: n == path):
            m = re.search(rb"\|[^|\x00]*\|WorldData\|GUI/[^\x00-\x1f]*?\.dds", d)
            icons[path] = m.group(0).decode() if m else ""
    return icons[path]


sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "quest-rebuild"))
import rebuild
texts = rebuild.lang_tables()
norm = lambda s: re.sub(r"#-?\d+:[^#]*#|[^a-z0-9]", "", (s or "").lower())[:50]


def text_of(dialog):
    m = re.match(r"^(WizQst[0-9A-F]+)_(\d+)$", dialog or "")
    return texts.get(m.group(1), {}).get(int(m.group(2)), "") if m else dialog


def voice_path(prefix, n):
    return next((v for v in voices if re.search(rf"/{re.escape(prefix)}_0*{n}\.mp3$", v)), "")  # older parts number with two digits


template_entry = json.load(open(os.path.join(qdir, "questtemplates_MS-CAT-ENC-002.json"), encoding="utf-8"))
template_entry = next(r for g in template_entry["m_goals"] for r in g["m_completeResults"]["m_results"]
                      if "m_dialog" in r)["m_dialog"]["m_dialogEntries"][0]

total = 0
for quest, plan in plans.items():
    if quest.startswith("_"):
        continue
    path = os.path.join(qdir, f"questtemplates_{quest}.json")
    q = json.load(open(path, encoding="utf-8"))
    raw = json.dumps(q)
    table = plan.get("table") or max(set(re.findall(r"(WizQst[0-9A-F]+)_\d+", raw)), key=raw.count)
    first = f"{table}_{next(iter(plan['at'].values()))[0][0]:08d}"
    if first in raw:  # applied before: running again must not add the lines twice
        print(f"{quest}: already has its lines"); continue
    who, queue = {}, {}
    for tag, spec in plan["who"].items():
        persona, name, picture = "", "", ""
        if spec.get("voice"):
            speaker = re.sub(r"_[A-Za-z0-9\-]+$", "", spec["voice"])
            if known.get(speaker):
                persona, name, picture = max(known[speaker].items(), key=lambda kv: kv[1])[0]
        if "name" in spec:
            persona, name = "", spec["name"] if isinstance(spec["name"], str) else f"{table}_{spec['name']:08d}"
            picture = icon_of(spec.get("mob") or "") or picture
        if spec.get("persona"):
            persona, name = spec["persona"], ""
            picture = max(faces.get(persona, {"": 0}).items(), key=lambda kv: kv[1])[0] if persona in faces else picture
        if spec.get("picture"):
            picture = spec["picture"] if spec["picture"].startswith("|") else SHARED + spec["picture"]
        if not (persona or name):
            sys.exit(f"{quest}: speaker {tag} has no name")
        who[tag] = (persona, name, picture)
        queue[tag] = [voice_path(spec["voice"], n) for n in spec.get("files", [])]
        if not all(queue[tag]):
            sys.exit(f"{quest}: a voice file of {tag} is not in the game")

    def entry(n, tag):
        e = copy.deepcopy(template_entry)
        silent = tag.endswith("!")
        tag = tag.rstrip("!")
        persona, name, picture = who[tag]
        sound = queue[tag].pop(0) if queue[tag] and not silent else ""
        e.update(m_personaName=persona, m_nameOverride=name, m_nameSTKey="", m_picture=picture, m_soundFile=sound,
                 m_dialog=f"{table}_{n:08d}", m_actorTemplateID=0,
                 m_cameraZoneName=(q["m_goals"][0].get("m_destinationZone") or ""))
        return e

    placed = 0
    for where, lines in plan["at"].items():
        if where.endswith("c"):  # "4c": what the NPC of talk step 4 says, when the step has no conversation of its own
            g = q["m_goals"][int(where[:-1])]
            g["m_dialogList"] = g.get("m_dialogList") or {"$type": T.format("ActorDialogList"), "m_dialogs": []}
            talk = next((d for d in g["m_dialogList"]["m_dialogs"] if d.get("m_dialogTag") == "Completion"), None)
            if talk is None:
                talk = {"m_dialogTag": "Completion", "m_dialogEntries": []}
                g["m_dialogList"]["m_dialogs"].append(talk)
            talk["m_dialogEntries"] = (talk.get("m_dialogEntries") or []) + [entry(n, tag) for n, tag in lines]
            placed += len(lines)
            continue
        if where.startswith("after:"):  # "after:64": right after that line, in whatever conversation plays it
            n0 = int(where[6:])
            said = norm(text_of(f"{table}_{n0:08d}"))
            lists = []
            def walk(o):
                if isinstance(o, dict):
                    if isinstance(o.get("m_dialogEntries"), list):
                        lists.append(o["m_dialogEntries"])
                    for v in o.values():
                        walk(v)
                elif isinstance(o, list):
                    for v in o:
                        walk(v)
            walk(q)
            hit = next(((es, i) for es in lists for i, e in enumerate(es) if norm(text_of(e.get("m_dialog"))) == said), None)
            if not hit:
                sys.exit(f"{quest}: line {n0} is not played anywhere to follow")
            es, i = hit
            new = []
            for n, tag in lines:  # keep the neighbour's own entry shape (Prep entries differ from scene ones)
                e = copy.deepcopy(es[i])
                e.update({k: v for k, v in entry(n, tag).items() if k in ("m_personaName", "m_nameOverride", "m_nameSTKey",
                          "m_picture", "m_soundFile", "m_dialog", "m_actorTemplateID")})
                new.append(e)
            es[i + 1:i + 1] = new
            placed += len(lines)
            continue
        results = q.setdefault("m_startResults", {"m_results": []}) if where == "start" else \
            q["m_goals"][int(where.rstrip("^"))].setdefault("m_completeResults", {"m_results": []})
        results["m_results"] = results.get("m_results") or []
        at = 0 if where.endswith("^") else len(results["m_results"])  # "3^": before the lines step 3 plays already
        results["m_results"][at:at] = [
            {"$type": T.format("ResWait"), "m_secondsToWait": 1},
            {"$type": T.format("ResActorDialog"), "m_dialogPrefix": "", "m_activePersona": "", "m_registryEntry": "",
             "m_dialog": {"m_dialogTag": "Hyperlink", "m_dialogEntries": [entry(n, tag) for n, tag in lines]}}]
        placed += len(lines)
    left = {t: len(v) for t, v in queue.items() if v}
    total += placed
    print(f"{quest}: {placed} lines" + (f"; voices left over {left}" if left else ""))
    for folder in [os.path.join(out, "QuestTemplates")] + targets:
        dest = os.path.join(folder, f"questtemplates_{quest}.json")
        if folder == os.path.join(out, "QuestTemplates") or os.path.exists(dest):
            json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
print(f"{total} lines placed")
