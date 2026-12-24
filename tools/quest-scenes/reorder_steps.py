r"""
Puts rebuilt quests' steps back in the game's order (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The game's quest arrow file (poi.dat) lists a quest's steps by their name hash, not in play order. Steps named "Goal N"
hash in number order, but a quest whose first step is "Goal" and whose others are bare numbers ("2" ... "10") lists
the numbers first: rebuild_steps.py gave Detective Mission (LM-HEAP-MAIN-011) its Wellspring fight ("5") before its
first step ("Goal", go to Tamarin House), so the quest ended back in the Heap instead of in the Tamarin Cellar, where
the Golden Lion offers the next quest.

The steps Wizard404 recorded keep their order (it watched them played); the added ones ("Goal", "Goal N", "N") go in
by number, before the first recorded step whose game ID says it comes later. Only quests whose steps run one after another (m_goalLogic is a
plain chain) are changed; the chain is rebuilt for the new order.

Usage: python reorder_steps.py <QuestTemplates folder> [--write] [--also <QuestTemplates folder>]
Without --write it only reports. Back the files up first.
"""
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from story_scenes import chain, code_hash  # noqa: E402

WORLDS = ("KM-", "LM-", "NV-", "WL-", "AH-")  # the worlds rebuild_steps.py worked on
# "Goal" and "Goal N" by their IDs too: large hashes no other step ID has. A bare number only by its name: Wizard404's
# own step IDs are small numbers that would read as one.
ID_NUMBER = {code_hash("Goal"): 0, **{code_hash(f"Goal {i}"): i for i in range(60)}}


def added_number(goal):
    """The number of a step rebuild_steps.py added ("Goal" 0, "Goal 3" 3, "5" 5), else None."""
    m = re.fullmatch(r"(?:Goal ?)?(\d*)", goal.get("m_goalName") or "")
    return int(m.group(1) or 0) if m and (goal["m_goalName"] == "Goal" or m.group(1)) else None


def in_order(goals):
    """The recorded steps keep their order (Wizard404 watched them played); the added ones go in by number, each before
    the first recorded step whose game ID ("Goal N") says it comes later. A recorded step with no such ID counts as
    coming where the recorded step before it does. An added step the game names nowhere ("Step 755670418") stays right
    after the step before it."""
    units = []
    for g in goals:
        if re.fullmatch(r"Step \d+", g.get("m_goalName") or "") and units:
            units[-1].append(g)
        else:
            units.append([g])
    recorded, added = [], sorted((u for u in units if added_number(u[0]) is not None), key=lambda u: added_number(u[0]))
    key = -1
    for u in units:
        if added_number(u[0]) is None:
            key = ID_NUMBER.get(u[0].get("m_goalNameID") or -1, key)
            recorded.append((key, u))
    out = []
    while recorded or added:
        if added and (not recorded or added_number(added[0][0]) < recorded[0][0]):
            out += added.pop(0)
        else:
            out += recorded.pop(0)[1]
    return out


def plain_chain(quest):
    logic = quest.get("m_goalLogic") or []
    want = chain(quest.get("m_goals") or [])
    strip = lambda ls: [{k: v for k, v in x.items() if k in want[0]} for x in ls] if want else ls  # noqa: E731
    return strip(logic) == want


def self_check():
    goals = [{"m_goalName": "5", "m_goalNameID": 21}, {"m_goalName": "1_WizardQuestGoalsExplore", "m_goalNameID": 2559431}]
    assert [g["m_goalName"] for g in in_order(goals)] == ["1_WizardQuestGoalsExplore", "5"]
    goals = [{"m_goalName": "Goal 10"}, {"m_goalName": "1_WizardQuestGoalsTalkNPC", "m_goalNameID": code_hash("Goal 1")},
             {"m_goalName": "Goal 2"}]
    assert [g["m_goalName"] for g in in_order(goals)] == ["1_WizardQuestGoalsTalkNPC", "Goal 2", "Goal 10"]
    goals = [{"m_goalName": "2_WizardQuestGoalsKill", "m_goalNameID": 17}, {"m_goalName": "1_WizardQuestGoalsTalkNPC", "m_goalNameID": 18}]
    assert in_order(goals) == goals
    goals = [{"m_goalName": "1_WizardQuestGoalsExplore"}, {"m_goalName": "Goal 3"}, {"m_goalName": "Goal 1"},
             {"m_goalName": "Step 755670418"}]
    assert [g["m_goalName"] for g in in_order(goals)] == ["1_WizardQuestGoalsExplore", "Goal 1", "Step 755670418", "Goal 3"]


def main():
    self_check()
    folder = sys.argv[1]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    changed, skipped = 0, []
    for fn in sorted(os.listdir(folder)):
        path = os.path.join(folder, fn)
        quest = json.load(open(path, encoding="utf-8-sig"))
        if not fn[15:].startswith(WORLDS):
            continue
        goals = quest.get("m_goals") or []
        new = in_order(goals)
        if [g["m_goalName"] for g in new] == [g["m_goalName"] for g in goals]:
            continue
        code = fn[15:-5]
        if not code.startswith(WORLDS):
            continue
        if not plain_chain(quest):
            skipped.append(code)
            continue
        changed += 1
        print(f"{code}: {[g['m_goalName'] for g in goals]} -> {[g['m_goalName'] for g in new]}")
        if not write:
            continue
        quest["m_goals"] = new
        quest["m_goalLogic"] = chain(new)
        quest["m_startGoals"] = [new[0]["m_goalName"]]
        for target in [path] + ([os.path.join(also, fn)] if also and os.path.exists(os.path.join(also, fn)) else []):
            with open(target, "w", encoding="utf-8") as f:
                json.dump(quest, f, indent=2, ensure_ascii=False)
    print(f"{changed} quests {'reordered' if write else 'to reorder'}; {len(skipped)} left (steps not a plain chain): {skipped[:20]}")


if __name__ == "__main__":
    main()
