r"""
Steps with no zone get the zone the game's quest arrow points into (Copyright (C) 2026 Niduus, AGPL like the rest of
Imlight).

A step's zone (m_destinationZone) is where its arrow leads, where its place name in the book comes from, and where its
fights and things are counted. Some rebuilt quests have steps with none: the Arcanum's Power Core encounters
(AR-PreLM-ENC-101), the Haunted Cave in Halloween 2013 (HO-Halloween_2013-C02-001). The game's arrow file (poi.dat)
names, for each step of a quest (by the hash of the step's name), the zone its arrow points into. A step with no zone
gets that zone; a step with no arrow is left and listed.

Usage: python fill_step_zones.py <QuestTemplates folder> [--write] [--also <QuestTemplates folder>]
"""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import story_scenes as St  # noqa: E402


def main():
    folder = sys.argv[1]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    arrows = St.arrows()
    given, left = [], []
    for fn in sorted(os.listdir(folder)):
        if not fn.endswith(".json"):
            continue
        quest = json.load(open(os.path.join(folder, fn), encoding="utf-8-sig"))
        code = quest.get("m_questName") or ""
        changed = False
        for goal in quest.get("m_goals") or []:
            if goal.get("m_destinationZone"):
                continue
            ids = {goal.get("m_goalNameID"), St.code_hash(goal.get("m_goalName") or "")}
            zone = next((a[1] for a in arrows.get(St.code_hash(code), []) if a[0] in ids and a[1]), None)
            if zone:
                goal["m_destinationZone"] = zone
                given.append(f"{code} {goal.get('m_goalName')}: {zone}")
                changed = True
            else:
                left.append(f"{code} {goal.get('m_goalName')}")
        if changed and write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
    print(f"{len(given)} steps {'given' if write else 'to give'} their arrow's zone; {len(left)} left (no arrow)")
    for line in given:
        print("  " + line)
    for line in left:
        print("  left: " + line)


if __name__ == "__main__":
    main()
