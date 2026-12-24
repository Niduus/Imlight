r"""
What the giver says while the quest runs is said by the giver, not at a step (Copyright (C) 2026 Niduus, AGPL like the
rest of Imlight).

Wizard404 tags a quest's offer lines "quest_info" and gives each line the game object (mobile_id) that said it. A line
said by the same object as the offer, tagged neither as the offer nor as a step's hand-in ("ambient"), was heard from
the giver after the offer: what the giver says when talked to while the quest runs (the "Underway" talk). The scene
tools put such lines on a step by order: Stoolie's "get to the Honeybee Diner and find Bumbles" (Prune Disgrace,
LM-HEAP-MAIN-004) played as the player reached the diner, where Stoolie is not (MoMisGrand, 2026-12-04).

Each such line leaves the step it was put on and becomes the quest's Underway talk, said by the offer's speaker. A quest
that already has an Underway talk is reported and left.

Usage: python fix_giver_lines.py <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place; back them up first.
"""
import copy
import glob
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))


def giver_lines(dialog_list):
    """The record's ambient lines said by the object that said the offer, in order."""
    givers = {e.get("mobile_id") for e in dialog_list if e.get("stage") == "quest_info" and e.get("mobile_id")}
    return [e for e in dialog_list if e.get("stage") == "ambient" and e.get("mobile_id") in givers and e.get("dialog_key")]


def move(quest, keys):
    """Takes the lines with these keys off the steps and makes them the Underway talk. Returns the number moved."""
    dialogs = (quest.get("m_dialogList") or {}).get("m_dialogs")
    prep = next((d for d in dialogs or [] if d.get("m_dialogTag") == "Prep" and d.get("m_dialogEntries")), None)
    if prep is None or any(d.get("m_dialogTag") == "Underway" and d.get("m_dialogEntries") for d in dialogs):
        return 0
    taken = []
    for g in quest.get("m_goals") or []:
        results = (g.get("m_completeResults") or {}).get("m_results") or []
        for r in list(results):
            entries = (r.get("m_dialog") or {}).get("m_dialogEntries")
            if not entries:
                continue
            keep = [e for e in entries if e.get("m_dialog") not in keys]
            taken += [e for e in entries if e.get("m_dialog") in keys]
            if len(keep) != len(entries):
                r["m_dialog"]["m_dialogEntries"] = keep
                if not keep:
                    results.remove(r)
    if not taken:
        return 0
    lines = []
    for e in sorted(taken, key=lambda e: keys.index(e["m_dialog"])):
        line = copy.deepcopy(prep["m_dialogEntries"][0])
        line["m_dialog"], line["m_soundFile"] = e["m_dialog"], e.get("m_soundFile", "")
        line["m_picture"] = e.get("m_picture") or line.get("m_picture", "")
        lines.append(line)
    dialogs.append({"m_dialogTag": "Underway", "m_dialogEntries": lines})
    return len(lines)


def self_check():
    rec = [{"stage": "quest_info", "mobile_id": "1"}, {"stage": "ambient", "mobile_id": "1", "dialog_key": "K0"},
           {"stage": "ambient", "mobile_id": "2", "dialog_key": "K3"}]
    assert [e["dialog_key"] for e in giver_lines(rec)] == ["K0"]
    q = {"m_dialogList": {"m_dialogs": [{"m_dialogTag": "Prep", "m_dialogEntries": [{"m_personaName": "G", "m_dialog": "hi"}]}]},
         "m_goals": [{"m_completeResults": {"m_results": [{"m_dialog": {"m_dialogEntries": [{"m_dialog": "K0", "m_soundFile": "s"}]}}]}}]}
    assert move(q, ["K0"]) == 1 and q["m_goals"][0]["m_completeResults"]["m_results"] == []
    assert q["m_dialogList"]["m_dialogs"][1]["m_dialogEntries"][0] == {"m_personaName": "G", "m_dialog": "K0", "m_soundFile": "s", "m_picture": ""}


def main():
    self_check()
    codes = json.load(open(os.path.join(HERE, "codes.json"), encoding="utf-8"))
    wanted = {}
    for path in glob.glob(os.path.join(HERE, "raw", "*.json")):
        try:
            pd = json.load(open(path, encoding="utf-8"))["data"]["quest"]["parsed_data"]
        except (KeyError, TypeError, ValueError):
            continue
        name = pd.get("quest_name") or codes.get(os.path.basename(path)[:-5])
        lines = giver_lines(pd.get("dialog_list") or [])
        if name and lines:
            wanted[name] = [e["dialog_key"] for e in lines]
    for folder in sys.argv[1:]:
        moved, left = [], []
        for name, keys in sorted(wanted.items()):
            path = os.path.join(folder, "QuestTemplates", f"questtemplates_{name}.json")
            if not os.path.exists(path):
                continue
            quest = json.load(open(path, encoding="utf-8-sig"))
            n = move(quest, keys)
            if n:
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                moved.append(f"{name}: {n}")
            else:
                left.append(name)
        print(f"{folder}: giver's lines moved to the Underway talk in {len(moved)} quests: {moved}; left: {left}")


if __name__ == "__main__":
    main()
