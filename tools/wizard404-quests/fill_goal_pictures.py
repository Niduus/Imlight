r"""
Every step shows the picture live shows for it (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The quest book shows a step's picture (m_displayImage1). The steps rebuilt from the quest arrows had none, so "Go To
Dungeon Chamber" showed a question mark. Wizard404's records give each step they saw its picture (display_image1) and
its game ID (goal_name_id), which our step keeps as m_goalNameID: a step with no picture gets the one its quest's record
gives under the same ID. The ID is a hash of the step's name ("Goal 5"), the same in many quests, so only the quest's
own record counts. The game's own quests (CSR.wad) are left: a blank picture there is the game's. (9 steps in 7 quests, 2026-12-04: most
records were watched and name only a quest's first steps.)

Usage: python fill_goal_pictures.py <backup folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place, after copying each one it changes into <backup folder>\<n>\.
"""
import glob
import json
import os
import shutil
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "quest-scenes"))
import make_scenes as M  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))


def fill(quest, pictures):
    """Fills the steps' missing pictures; returns how many."""
    n = 0
    for g in quest.get("m_goals") or []:
        picture = pictures.get(g.get("m_goalNameID")) if g.get("m_goalNameID") else None
        if not g.get("m_displayImage1") and picture:
            g["m_displayImage1"], n = picture, n + 1
    return n


def self_check():
    q = {"m_goals": [{"m_goalNameID": 7, "m_displayImage1": ""}, {"m_goalNameID": 8, "m_displayImage1": "x"}, {"m_goalNameID": 0}]}
    assert fill(q, {7: "a", 8: "b", 0: "c"}) == 1 and [g.get("m_displayImage1") for g in q["m_goals"]] == ["a", "x", None]


def main():
    self_check()
    backup, folders = sys.argv[1], sys.argv[2:]
    codes = json.load(open(os.path.join(HERE, "codes.json"), encoding="utf-8"))
    pictures = {}
    for path in glob.glob(os.path.join(HERE, "raw", "*.json")):
        try:
            pd = json.load(open(path, encoding="utf-8"))["data"]["quest"]["parsed_data"]
        except (KeyError, TypeError, ValueError):
            continue
        tid = os.path.basename(path)[:-5]
        for name in {pd.get("quest_name") or codes.get(tid), f"{(pd.get('quest_name') or codes.get(tid) or 'XX').split('-')[0]}-W404-{tid}"} - {None}:
            own = pictures.setdefault(name, {})
            for g in pd.get("goals") or []:
                if g.get("goal_name_id") and g.get("display_image1"):
                    own[g["goal_name_id"]] = g["display_image1"]
    game = M.game_quest_names()
    for i, folder in enumerate(folders):
        quests, steps = 0, 0
        os.makedirs(os.path.join(backup, str(i)), exist_ok=True)
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            if quest.get("m_questName") in game:
                continue
            n = fill(quest, pictures.get(quest.get("m_questName"), {}))
            if n:
                shutil.copy2(path, os.path.join(backup, str(i)))
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                quests, steps = quests + 1, steps + n
        print(f"{folder}: {steps} steps in {quests} quests got their picture (backup: {os.path.join(backup, str(i))})")


if __name__ == "__main__":
    main()
