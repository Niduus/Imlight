r"""
"Go to" steps whose arrow points at an object are the game's "use" steps (Copyright (C) 2026 Niduus, AGPL like the rest
of Imlight).

rebuild_steps.py made a "go to" step for every arrow that is not at a creature or an NPC, so a step whose arrow points
at a lever, a cage door or an attunement stone ended on reaching its zone, and the object was never used. The game's
own quests use such objects with use steps, teleporters (boats, rockets, autogyros) included. A "go to" step whose arrow
(poi.dat) targets an object template placed in the arrow's zone becomes a use step on the placed objects of that
template: title "Use", counter the object's display name (else its object name in words), one use. Its name, ID,
dialogs and results stay. An arrow at a spot or a volume (template 0 or 1700) stays a "go to".

Usage: python arrow_use_steps.py <Server folder> <zone dump> <templates.json> <quest regex> [--write <QuestTemplates folder>...]
zone dump: TeleportCheck.exe zone <filter>; templates.json: TeleportCheck.exe templates (object and display name of each
arrow target). Without --write it only reports.
"""
import collections, glob, json, os, re, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402
import story_scenes as St  # noqa: E402
import fill_use_tags as U  # noqa: E402

T = "Imcodec.ObjectProperty.TypeCache.{}, Imcodec.ObjectProperty"
WAYPOINT_ONLY = ("m_zoneEntry", "m_zoneTag", "m_proximityTag", "m_zoneExit")


def words(object_name):
    """ "LM_SecretPanel" -> "Secret Panel", "NV-PUERT-CageDoor" -> "Cage Door"."""
    last = re.split(r"[-_]", re.sub(r"(?i) instance$", "", object_name))
    last = [w for w in last if w and not re.fullmatch(r"[A-Z]{2,5}|\d+|[A-Z]?\d+", w)]
    return " ".join(re.sub(r"(?<=[a-z])(?=[A-Z])", " ", w) for w in last).strip()


assert words("LM_SecretPanel") == "Secret Panel"
assert words("NV-PUERT-CageDoor") == "Cage Door"
assert words("LM_AttunementStone-4-Myth") == "Attunement Stone Myth"


def texts():
    """Display-name keys ("WizItems_00002089") -> text, from every game text file."""
    out = {}
    for n, d in M.wad_entries(os.path.join(M.GAME, "Root.wad"), lambda n: n.startswith("Locale/en-US/") and n.endswith(".lang")):
        prefix, lines = n.split("/")[-1][:-5], d.decode("utf-16-le", errors="ignore").splitlines()
        for i in range(len(lines) - 2):
            if re.fullmatch(r"\w+", lines[i].strip()) and not lines[i + 1].strip():
                out.setdefault(f"{prefix}_{lines[i].strip()}", lines[i + 2].strip())
    return out


def use_step(g, tags, counter):
    u = {k: v for k, v in g.items() if k not in WAYPOINT_ONLY}
    u.update({"$type": T.format("ScavengeGoalTemplate"), "m_goalType": "GOAL_TYPE_USAGE", "m_goalTitle": "WizardQuestGoals_UseItem",
              "m_clientTags": tags, "m_itemAdjectives": [], "m_itemTotal": 1, "m_autoQualify": True,
              "m_tallyCounter": dict(g.get("m_tallyCounter") or {}, m_descriptor=counter, m_count=1, m_percentChance=1.0,
                                     m_descriptor2="", m_tallyResults={"m_results": []})})
    return u


assert use_step({"m_goalType": "GOAL_TYPE_WAYPOINT", "m_zoneEntry": True, "m_goalName": "Goal 3"}, ["X"], "Lever") == {
    "$type": T.format("ScavengeGoalTemplate"), "m_goalType": "GOAL_TYPE_USAGE", "m_goalName": "Goal 3",
    "m_goalTitle": "WizardQuestGoals_UseItem", "m_clientTags": ["X"], "m_itemAdjectives": [], "m_itemTotal": 1,
    "m_autoQualify": True, "m_tallyCounter": {"m_descriptor": "Lever", "m_count": 1, "m_percentChance": 1.0,
                                              "m_descriptor2": "", "m_tallyResults": {"m_results": []}}}


def main():
    server, dump, templates_path, only = sys.argv[1:5]
    targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
    zones, arrow_of = U.read_zones(dump), St.arrows()
    kind_of, templates, text = St.kinds(server), json.load(open(templates_path, encoding="utf-8")), texts()
    done, left = collections.Counter(), []
    for f in sorted(glob.glob(os.path.join(server, "spiraldb-extra", "QuestTemplates", "*.json"))):
        q = json.load(open(f, encoding="utf-8"))
        code = q.get("m_questName") or ""
        if not re.match(only, code) or "-W404-" in code:
            continue
        arrows = {a[0]: a for a in arrow_of.get(St.code_hash(code), [])}
        goals, n = q.get("m_goals") or [], 0
        for i, g in enumerate(goals):
            a = arrows.get(g.get("m_goalNameID")) if g.get("m_goalType") == "GOAL_TYPE_WAYPOINT" else None
            if not a or a[2] in U.NO_TEMPLATE or a[2] in kind_of:
                continue
            tags = sorted({t for t, tid in zones.get(U.wad(a[1]), []) if tid == a[2]})
            t = templates.get(str(a[2])) or {}
            if not tags or not t:
                left.append(f"{code} {g.get('m_goalName')}: template {a[2]} not placed in {a[1]} or unknown")
                continue
            counter = text.get(t.get("Display", "")) or words(t["Object"])
            goals[i] = use_step(dict(g, m_destinationZone=g.get("m_destinationZone") or a[1]), tags, counter)
            n += 1
            print(f"{code} {g.get('m_goalName')}: use {counter} ({', '.join(tags)})")
        if not n:
            continue
        done["steps"] += n; done["quests"] += 1
        for folder in targets:
            dest = os.path.join(folder, os.path.basename(f))
            if os.path.exists(dest):
                json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
    print(f"{done['steps']} go-to steps made use steps in {done['quests']} quests")
    for x in left:
        print("  left:", x)


if __name__ == "__main__":
    main()
