r"""
Scenes for the step-end lines that play as plain dialog boxes (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The game plays a step's end lines as a scene: the speaker's editor stand-in shown where the zone file places it, with a
close-up camera on it. The quests rebuilt from Wizard404 records (Novus, Lemuria, Wallaru) carry no camera for most such
lines, so they show a dialog box only. For each Hyperlink line without a camera this finds the speaker's stand-in in the
line's zone (its camera zone, else its step's) and stages the line on it as the other scenes are (make_scenes.stage):
  * the speaker's name is the name key's text, or the NPC's name in Server\id-lookup\ids.csv;
  * a stand-in is the speaker's when its template's display name is that name, else when its tag holds one of the
    name's words of 4 letters or more ("Mario di Mario": NV_Standin_Mario_Arrest) and its template names no one else;
  * of several, the one nearest the stand-ins of the scene's other lines, else the one listed first;
  * the camera looks from the zone's Start spot's side; a line whose speaker has no stand-in there is left as it is.

Usage: python stage_speakers.py <Server folder> <standins.json> <stand-in templates.json> <quest regex>
       [--write <QuestTemplates folder>...]
standins.json and the templates: tools\teleport-check "standins" and "templates" output. Without --write it only reports.
"""
import csv, glob, json, math, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402

norm = lambda s: re.sub(r"[^a-z0-9]", "", (s or "").lower())


def pick(name, standins, templates, texts):
    """The stand-ins that show the speaker called <name>."""
    if not norm(name):
        return []
    exact = [s for s in standins if norm(texts.get(templates.get(str(s["Template"]), {}).get("Display", ""), "")) == norm(name)]
    if exact:
        return exact
    words = [norm(w) for w in re.findall(r"[A-Za-z']+", name) if len(norm(w)) >= 4]
    # A stand-in whose template names someone else is not the speaker's ("Judge Veg" is not WL-StandIn-JudgeJudi).
    return [s for s in standins if any(w in norm(s["Name"]) for w in words)
            and not texts.get(templates.get(str(s["Template"]), {}).get("Display", ""))]


assert [s["Name"] for s in pick("Mario di Mario", [{"Name": "NV_Standin_Mario_Arrest", "Template": 1}, {"Name": "NV_Standin_Fuzhi", "Template": 2}], {}, {})] == ["NV_Standin_Mario_Arrest"]
assert pick("Fuzhi", [{"Name": "X", "Template": 2}], {"2": {"Display": "K"}}, {"K": "Fuzhi"})[0]["Name"] == "X"
assert pick("Judge Veg", [{"Name": "WL-StandIn-JudgeJudi", "Template": 2}], {"2": {"Display": "K"}}, {"K": "Judge Judi"}) == []
assert pick("", [{"Name": "X", "Template": 2}], {}, {}) == []


def main():
    server, standins_path, templates_path, only = sys.argv[1:5]
    targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
    zones = json.load(open(standins_path, encoding="utf-8"))
    templates = json.load(open(templates_path, encoding="utf-8"))
    texts = M.name_texts()
    npc_name = {}
    for row in csv.DictReader(open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore")):
        if row.get("Kind") == "Npc" and row.get("Name"):
            npc_name.setdefault(os.path.splitext(os.path.basename(row.get("Path") or ""))[0].lower(), row["Name"])

    def speaker(e):
        if e.get("m_nameOverride"):
            return texts.get(e["m_nameOverride"], e["m_nameOverride"])
        p = (e.get("m_personaName") or "").removesuffix("_Persona").lower()
        return npc_name.get(p) or npc_name.get(re.sub(r"[-_][a-z0-9]{1,2}$", "", p), "")

    staged = quests = 0
    for f in sorted(glob.glob(os.path.join(server, "spiraldb-extra", "QuestTemplates", "*.json"))):
        code = os.path.basename(f)[15:-5]
        if not re.match(only, code):
            continue
        q = json.load(open(f, encoding="utf-8"))
        n = 0
        for g in q.get("m_goals") or []:
            for r in (g.get("m_completeResults") or {}).get("m_results") or []:
                d = r.get("m_dialog") if isinstance(r, dict) else None
                if not d or d.get("m_dialogTag") != "Hyperlink":
                    continue
                zone = None
                todo = []
                for e in d.get("m_dialogEntries") or []:
                    zone = e.get("m_cameraZoneName") or g.get("m_destinationZone") or ""
                    if e.get("m_cameraName"):
                        continue
                    found = pick(speaker(e), (zones.get(zone) or {}).get("StandIns") or [], templates, texts)
                    if found:
                        todo.append((e, found, zone))
                sure = [c[0] for _, c, _ in todo if len(c) == 1]
                for e, found, zone in todo:
                    near = lambda s: min((math.hypot(s["X"] - t["X"], s["Y"] - t["Y"]) for t in sure), default=0)
                    stand = min(found, key=near) if sure else found[0]
                    start = next((p for p in (zones[zone].get("Spots") or []) if p["Name"] == "Start"), None)
                    M.stage(e, stand, (start["X"], start["Y"]) if start else (stand["X"] - 1, stand["Y"] - 1))
                    e["m_cameraZoneName"] = zone
                    n += 1
        if not n:
            continue
        staged += n; quests += 1
        print(f"{code}: {n} lines staged")
        for folder in targets:
            dest = os.path.join(folder, os.path.basename(f))
            if os.path.exists(dest):
                json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
    print(f"{staged} lines staged in {quests} quests")


if __name__ == "__main__":
    main()
