r"""
Use steps name the object they are done at (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

A "use" step counts when the wizard uses an object whose tag the step lists (m_clientTags). The game-named quests of the
newer worlds came without those tags, so their objects offered nothing: Telos's six-fold door took none of its six
attunement stones ("The More You Hero", LM-TELOS-MAIN-009, place the Ice stone), and each stone step was only ever ended
by the overlay's "quest completegoal". A tagless use step of a game-named quest gets:
  1. the tags its Wizard404 twin (LM-W404-<hash of the quest code>) lists for the same step (same step name, else the
     same picture, else the twin's only tagged use step), keeping only the tags of objects placed in the step's zone:
     the twin also lists the stones picked up elsewhere, which must not count here;
  2. else the tags of the objects the game's quest arrow (poi.dat) points at for that step: placed in the arrow's zone
     with the arrow's target template.
Steps neither reaches are reported and left.

Usage: python fill_use_tags.py <QuestTemplates folder> <zone dump> [--write] [--also <QuestTemplates folder>]
zone dump: TeleportCheck.exe zone - <GameData folder> (tools/teleport-check), every zone's placed objects.
"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import story_scenes as St  # noqa: E402

OBJECT = re.compile(r"object '(.*)' template (\d+) ")
NO_TEMPLATE = {0, 1700}  # an arrow at a spot or a volume, not at an object


def read_zones(dump):
    """Zone wad name ("lemuria-lm_z00_hub") -> [(tag, template)] of its placed objects."""
    zones, zone = collections.defaultdict(list), None
    for line in open(dump, encoding="utf-8", errors="replace"):
        if line.startswith("==== "):
            zone = line[5:].strip()[:-4].lower()
        elif zone and (m := OBJECT.match(line)) and m.group(1):
            zones[zone].append((m.group(1), int(m.group(2))))
    return zones


def wad(zone):
    return (zone or "").strip().replace("/", "-").lower()


def plain(tag):
    return re.sub(r" instance$", "", tag, flags=re.I).lower()


def twin_step(goal, twin):
    used = [g for g in (twin or {}).get("m_goals") or [] if g.get("m_goalType") == "GOAL_TYPE_USAGE" and g.get("m_clientTags")]
    picture = goal.get("m_displayImage1")
    same = ([g for g in used if g["m_goalName"] == goal["m_goalName"]]
            or [g for g in used if picture and g.get("m_displayImage1") == picture]
            or (used if len(used) == 1 else []))
    return same[0] if same else None


def main():
    folder, dump = sys.argv[1], sys.argv[2]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    zones, arrow_of = read_zones(dump), St.arrows()
    quests = {fn: json.load(open(os.path.join(folder, fn), encoding="utf-8-sig")) for fn in os.listdir(folder) if fn.endswith(".json")}
    by_code = {q.get("m_questName"): q for q in quests.values()}

    how, left = collections.Counter(), []
    for fn, quest in sorted(quests.items()):
        code = quest.get("m_questName") or ""
        if "-W404-" in code:
            continue
        twin = by_code.get(f"{code.split('-')[0]}-W404-{St.code_hash(code)}")
        changed = False
        for g in quest.get("m_goals") or []:
            if g.get("m_goalType") != "GOAL_TYPE_USAGE" or g.get("m_clientTags"):
                continue
            tags, rule = [], None
            if (step := twin_step(g, twin)) is not None:
                placed = {plain(t) for t, _ in zones.get(wad(g.get("m_destinationZone") or step.get("m_destinationZone")), [])}
                tags, rule = [t for t in step["m_clientTags"] if plain(t) in placed], "twin"
            if not tags:
                ids = {g.get("m_goalNameID"), St.code_hash(g["m_goalName"])}
                for _, zone, target, *_ in (a for a in arrow_of.get(St.code_hash(code), []) if a[0] in ids):
                    if target not in NO_TEMPLATE:
                        tags = sorted({t for t, tid in zones.get(wad(zone), []) if tid == target})
                        rule = "arrow"
                        break
            if tags:
                g["m_clientTags"], changed = tags, True
                how[rule] += 1
            else:
                left.append(f"{code} {g['m_goalName']} ({(g.get('m_tallyCounter') or {}).get('m_descriptor')})")
        if changed and write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
        if code == "LM-TELOS-MAIN-009":
            print(code, [(g["m_goalName"], g.get("m_clientTags")) for g in quest["m_goals"] if g.get("m_goalType") == "GOAL_TYPE_USAGE"])
    print(f"{sum(how.values())} use steps {'given' if write else 'to give'} their objects ({dict(how)}); {len(left)} left")
    for x in left:
        print("  left:", x)


if __name__ == "__main__":
    main()
