r"""
Quests end on their hand-in, as live (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The steps rebuilt from the quest arrows run in the order of the game's step names ("Goal 1" ... "Goal 7"), which is the
order they were made, not always the order they are played. Mandar the Boarbarian (LM-MAND-MAIN-007) ended on its
"Goal 7" battle, after the talks with Krull and the Duck Savage, so the quest finished in the Chief's Tent and the
Duck Savage never took it in or offered the next one.

What the data says: every one of the 69 Wizard404 records read from the game's files (Karamelle, Arcanum, ...) ends on
a talk step, and in 62 the last one is with a person who says the quest's closing lines (stage "completion"). The
records of the newer worlds were only observed and do not list their steps, but they do have the closing lines.

So a quest whose step chain ends on steps that are not talks, right after talk steps with the people who say its
closing lines, has those talk steps moved to the end, in their own order. Nothing else moves; a quest that does not
fit is reported and left. Only the chain (m_startGoals, m_goalLogic) changes: the step list keeps its order, as the
zones' objects and triggers ask for steps by the game's names.

Usage: python fix_step_order.py <Server folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place; back them up first.
"""
import csv
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def form(p):
    """One NPC whichever of its forms (convert.same_npc): LM-Mandoria-NPC05-02_Persona is LM-Mandoria-NPC05."""
    return re.sub(r"(npc\d+)(?:[^_]*|_[a-z0-9]{1,2})_persona$", r"\1", (p or "").lower())


def chain(quest):
    """The steps in play order when the chain is one straight line, else None."""
    start, links = quest.get("m_startGoals") or [], quest.get("m_goalLogic") or []
    if len(start) != 1:
        return None
    nxt = {}
    for link in links:
        after, add = link.get("m_goalsAND") or [], link.get("m_goalsToAdd") or []
        if link.get("m_goalsOR") or len(after) != 1 or len(add) > 1:
            return None
        if add:
            nxt[after[0]] = add[0]
    order = [start[0]]
    while order[-1] in nxt and len(order) <= len(quest.get("m_goals") or []):
        order.append(nxt[order[-1]])
    return order if len(order) == len(quest.get("m_goals") or []) == len(set(order)) else None


def reorder(order, is_talk, closes):
    """The new order, or None: the trailing non-talk steps go before the run of closing speakers' talks before them."""
    end = len(order)
    while end and not is_talk(order[end - 1]):
        end -= 1
    if end == len(order) or end == 0:
        return None
    run = end
    while run and is_talk(order[run - 1]) and closes(order[run - 1]):
        run -= 1
    if run == end or run == 0:  # nothing to move, or the first step would move (its start would change too)
        return None
    return order[:run] + order[end:] + order[run:end]


def logic(order):
    links = [{"m_goalsAND": [a], "m_goalsOR": [], "m_goalsToAdd": [b], "m_completeQuest": False, "m_requiredORCount": 1}
             for a, b in zip(order, order[1:])]
    links.append({"m_goalsAND": [order[-1]], "m_goalsOR": [], "m_goalsToAdd": [], "m_completeQuest": True, "m_requiredORCount": 1})
    return links


def self_check():
    talk = {"G5", "G6"}
    new = reorder(["S", "G1", "G2", "G3", "G4", "G5", "G6", "G7"], lambda g: g in talk, lambda g: g in talk)
    assert new == ["S", "G1", "G2", "G3", "G4", "G7", "G5", "G6"], new
    assert reorder(["S", "G5", "G6"], lambda g: g in talk, lambda g: True) is None  # already ends on a talk
    assert reorder(["S", "G5", "G7"], lambda g: g == "G5", lambda g: False) is None  # talk before is not a closer
    assert form("LM-Mandoria-NPC05-02_Persona") == form("LM-Mandoria-NPC05_Persona")
    q = {"m_startGoals": ["a"], "m_goals": [{}, {}, {}], "m_goalLogic": logic(["a", "b", "c"])}
    assert chain(q) == ["a", "b", "c"]


def main():
    self_check()
    server, folders = sys.argv[1], sys.argv[2:]
    names = {}
    with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore") as f:
        for row in csv.DictReader(f):
            if row.get("Kind") == "Npc":
                names[os.path.basename(row["Path"])[:-4].lower()] = row["Name"].strip().lower()
    codes = json.load(open(os.path.join(HERE, "codes.json"), encoding="utf-8")) if os.path.exists(os.path.join(HERE, "codes.json")) else {}
    closers = {}
    for path in glob.glob(os.path.join(HERE, "raw", "*.json")):
        try:
            pd = json.load(open(path, encoding="utf-8"))["data"]["quest"]["parsed_data"]
        except (KeyError, TypeError, ValueError):
            continue
        name = pd.get("quest_name") or codes.get(os.path.basename(path)[:-5])
        who = {(e.get("persona") or "").strip().lower() for e in pd.get("dialog_list") or [] if e.get("stage") == "completion"}
        if name and who - {""}:
            closers[name] = who - {""}
    for folder in folders:
        changed, left = [], []
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            code = quest.get("m_questName") or ""
            if "-W404-" in code or code not in closers:
                continue
            order = chain(quest)
            goals = {g.get("m_goalName"): g for g in quest.get("m_goals") or []}
            if not order or goals[order[-1]].get("m_goalType") == "GOAL_TYPE_PERSONA":
                continue
            who = closers[code]
            is_talk = lambda n: goals[n].get("m_goalType") == "GOAL_TYPE_PERSONA"
            persona = lambda n: (goals[n].get("m_personaName") or "")
            closes = lambda n: (form(persona(n)) in {form(w) for w in who}
                                or names.get(re.sub(r"_persona$", "", persona(n).lower()), "\0") in who)
            new = reorder(order, is_talk, closes)
            if new is None:
                left.append(f"{code}: ends on {goals[order[-1]].get('m_goalType', '')[10:]}, no closing speaker's talk right before")
                continue
            quest["m_goalLogic"] = logic(new)
            with open(path, "w", encoding="utf-8") as f:
                json.dump(quest, f, indent=2, ensure_ascii=False)
            changed.append(f"{code}: {' > '.join(new)}")
        print(f"{folder}: {len(changed)} quests now end on their hand-in; {len(left)} end on another step and were left")
        for x in changed:
            print(f"  moved: {x}")
        for x in left:
            print(f"  left: {x}")


if __name__ == "__main__":
    main()
