r"""
A quest ends on a talk with the person who says its closing lines, as live (Copyright (C) 2026 Niduus, AGPL like the
rest of Imlight).

Every one of the 69 Wizard404 records read from the game's files ends on a talk step, in 62 with a person who says the
quest's closing lines. The newer worlds' records were only watched being played: many name a quest's first step alone
(Runa's The Broken Branch, DM-HOWL-MAIN-004, has one "go to" step), so the quest ended where that step did and its
closing talk (Runa's lines) played in the middle of nowhere. fix_step_order.py moves a hand-in that is there to the
end; this adds the one that is missing.

A quest whose step chain ends on a step that is not a talk, and whose closing talk ("Complete" dialog) names its first
speaker's form, gets a last talk step with that form, in the zone where the live game places it
(spiraldb-extra/Shops/npc-zones.json): the last step's zone when the form stands there, else its one zone. The closing
lines move onto that step, said when the wizard talks to the person. A form standing in several zones, none of them the
last step's, is reported and left.

Usage: python add_hand_ins.py <Server folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place; back them up first.
"""
import csv
import glob
import json
import os
import re
import sys

import fix_step_order as F

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "quest-scenes"))
import make_scenes as M  # noqa: E402


def hand_in_zone(form_zones, last_zone):
    """Where the hand-in talk is: the last step's zone if the person stands there, else their one zone, else None."""
    if last_zone in form_zones:
        return last_zone
    return next(iter(form_zones)) if len(form_zones) == 1 else None


def add(quest, persona, zone, name, picture):
    """Adds the talk step and moves the closing lines onto it."""
    goals = quest["m_goals"]
    dialogs = quest["m_dialogList"]["m_dialogs"]
    closing = next(d for d in dialogs if d.get("m_dialogTag") == "Complete" and d.get("m_dialogEntries"))
    step_name = next(f"Goal {n}" for n in range(len(goals) + 1, len(goals) + 50) if all(g["m_goalName"] != f"Goal {n}" for g in goals))
    goals.append({
        "$type": "Imcodec.ObjectProperty.TypeCache.PersonaGoalTemplate, Imcodec.ObjectProperty",
        "m_goalNameID": 0, "m_goalUnderway": None, "m_hyperlink": None, "m_completeText": None,
        "m_completeResults": {"m_results": []}, "m_goalRequirements": None,
        "m_displayImage1": picture, "m_displayImage2": "", "m_clientTags": [], "m_genericEvents": [],
        "m_autoQualify": False, "m_autoComplete": False,
        "m_dialogList": {"m_dialogs": [{"m_dialogTag": "Completion", "m_dialogEntries": closing["m_dialogEntries"]}]},
        "m_noQuestHelper": False, "m_destinationZone": zone, "m_locationName": zone.split("/")[-1],
        "m_goalName": step_name, "m_goalTitle": "WizardQuestGoals_TalkNPC", "m_goalType": "GOAL_TYPE_PERSONA",
        "m_personaName": persona, "m_usePatron": False,
        "m_tallyCounter": {"m_percentChance": 1.0, "m_descriptor": name, "m_descriptor2": "", "m_count": 0,
                           "m_tallyResults": {"m_results": []}},
    })
    dialogs.remove(closing)
    return step_name


def self_check():
    assert hand_in_zone({"A", "B"}, "B") == "B" and hand_in_zone({"A"}, "B") == "A" and hand_in_zone({"A", "C"}, "B") is None
    q = {"m_startGoals": ["s"], "m_goals": [{"m_goalName": "s", "m_goalType": "GOAL_TYPE_WAYPOINT"}],
         "m_goalLogic": F.logic(["s"]),
         "m_dialogList": {"m_dialogs": [{"m_dialogTag": "Complete", "m_dialogEntries": [{"m_dialog": "bye"}]}]}}
    assert add(q, "X_Persona", "W/Z", "X", "p") == "Goal 2"
    q["m_goalLogic"] = F.logic(["s", "Goal 2"])
    assert F.chain(q) == ["s", "Goal 2"] and q["m_dialogList"]["m_dialogs"] == []
    assert q["m_goals"][1]["m_dialogList"]["m_dialogs"][0]["m_dialogEntries"] == [{"m_dialog": "bye"}]


def main():
    self_check()
    server, folders = sys.argv[1], sys.argv[2:]
    nz = json.load(open(os.path.join(server, "spiraldb-extra", "Shops", "npc-zones.json"), encoding="utf-8-sig"))
    zone_list = [z[0] for z in nz["Zones"]]
    at = {int(t): {zone_list[i] for i in v} for t, v in nz["Npcs"].items()}
    by_stem, name = {}, {}
    with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore") as f:
        for row in csv.DictReader(f):
            if row.get("Kind") == "Npc" and row.get("Id", "").isdigit():
                stem = os.path.basename(row["Path"])[:-4]
                by_stem[stem.lower()], name[stem.lower()] = int(row["Id"]), row["Name"].strip()
    game = M.game_quest_names()  # the game's own quests are left as they are
    for folder in folders:
        added, left = [], []
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            code = quest.get("m_questName") or ""
            order = F.chain(quest)
            goals = {g["m_goalName"]: g for g in quest.get("m_goals") or []}
            if "-W404-" in code or code in game or not order or goals[order[-1]].get("m_goalType") == "GOAL_TYPE_PERSONA":
                continue
            closing = next((d for d in (quest.get("m_dialogList") or {}).get("m_dialogs") or []
                            if d.get("m_dialogTag") == "Complete" and d.get("m_dialogEntries")), None)
            if closing is None:
                continue
            first = closing["m_dialogEntries"][0]
            persona = first.get("m_personaName") or ""
            stem = re.sub(r"_persona$", "", persona.lower())
            if stem not in by_stem:
                left.append(f"{code}: closing speaker {persona or '(none)'} is no known NPC")
                continue
            zone = hand_in_zone(at.get(by_stem[stem], set()), goals[order[-1]].get("m_destinationZone"))
            if zone is None:
                left.append(f"{code}: {name[stem]} stands in {len(at.get(by_stem[stem], set()))} zones, none the last step's")
                continue
            step = add(quest, persona, zone, name[stem], first.get("m_picture") or "")
            quest["m_goalLogic"] = F.logic(order + [step])
            with open(path, "w", encoding="utf-8") as f:
                json.dump(quest, f, indent=2, ensure_ascii=False)
            added.append(f"{code}: {step} talk to {name[stem]} in {zone.split('/')[-1]}")
        print(f"{folder}: {len(added)} quests got their hand-in talk; {len(left)} left")
        for x in added + left:
            print("  " + x)


if __name__ == "__main__":
    main()
