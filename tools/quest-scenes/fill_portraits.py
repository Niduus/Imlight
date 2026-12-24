r"""
Talk steps show their person's portrait (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The talk steps made from the quest arrows (story_scenes.new_step) and some rebuilt from Wizard404 had no picture, so the
quest book showed a bare "?" (Mothly Hospitality, LM-MAND-MAIN-003). A talk step names its person (m_personaName), and
that person's picture is known two ways, in this order:
  1. the picture the person's other talk steps use (the game's and Wizard404's quests): one person keeps one picture
     in 99.4% of steps;
  2. the portrait in the person's own object file (ObjectData\...\<persona without _Persona>.xml in Root.wad), which
     equals the steps' picture for 249 of 281 people that have both (the rest are other art of the same person);
  3. the portrait the person's dialog lines show most (m_picture of lines naming them), which is their talk steps'
     picture for 1374 of 1413 people that have both (NV-CON-NPC41 in NV-PostWL-MAIN-004).
A step whose person has neither is reported and left. "Go to" steps are left: their pictures follow no rule found in
the game's data (not the zone, not the next step).

Usage: python fill_portraits.py <Server folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place; back them up first.
"""
import collections
import glob
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402
import fill_creatures as F  # noqa: E402


def stem(persona):
    return re.sub(r"_Persona$", "", persona or "", flags=re.I).lower()


def pick(persona, known, files, lines=None):
    """The person's picture: the one their other steps use, else their own file's, else the one their lines show most;
    "" when none is certain."""
    if len(known.get(persona, ())) == 1:
        return next(iter(known[persona]))
    own = files.get(stem(persona), set())
    if len(own) == 1:
        return next(iter(own))
    shown = (lines or {}).get(stem(persona))
    return shown.most_common(1)[0][0] if shown else ""


def line_pictures(o, out):
    """Persona stem -> Counter of the pictures its dialog lines show (as GUI/... paths, the way steps name them)."""
    if isinstance(o, dict):
        if o.get("m_personaName") and o.get("m_picture") and "m_dialog" in o:
            pic = o["m_picture"]
            pic = pic[pic.index("GUI/"):] if "GUI/" in pic else pic
            out[stem(o["m_personaName"])][pic] += 1
        for v in o.values():
            line_pictures(v, out)
    elif isinstance(o, list):
        for v in o:
            line_pictures(v, out)


def self_check():
    known = {"A_Persona": {"a.dds"}, "B_Persona": {"b1.dds", "b2.dds"}}
    files = {"a": {"x.dds"}, "b": {"bf.dds"}, "c": {"c1.dds", "c2.dds"}}
    assert pick("A_Persona", known, files) == "a.dds"  # known first
    assert pick("B_Persona", known, files) == "bf.dds"  # known is ambiguous, the file decides
    assert pick("C_Persona", known, files) == ""  # nothing certain
    assert pick("C_Persona", known, files, {"c": collections.Counter({"l1.dds": 3, "l2.dds": 1})}) == "l1.dds"  # lines last
    assert stem("LM-Mandoria-NPC04_Persona") == "lm-mandoria-npc04"


def main():
    self_check()
    server, folders = sys.argv[1], sys.argv[2:]
    quests = lambda folder: sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json")))
    known = collections.defaultdict(set)
    lines = collections.defaultdict(collections.Counter)
    for folder in [os.path.join(server, "spiraldb"), *folders]:
        for path in quests(folder):
            quest = json.load(open(path, encoding="utf-8-sig"))
            line_pictures(quest, lines)
            for g in quest.get("m_goals") or []:
                if g.get("m_goalType") == "GOAL_TYPE_PERSONA" and g.get("m_personaName") and g.get("m_displayImage1"):
                    known[g["m_personaName"].strip()].add(g["m_displayImage1"])
    files = collections.defaultdict(set)
    for name, data in M.wad_entries(os.path.join(M.GAME, "Root.wad"), lambda n: n.startswith("ObjectData/") and n.endswith(".xml")):
        portrait = F.facts(data)[2]
        if portrait:
            files[os.path.basename(name)[:-4].lower()].add(portrait)
    for folder in folders:
        changed, left = 0, []
        for path in quests(folder):
            quest = json.load(open(path, encoding="utf-8-sig"))
            touched = False
            for g in quest.get("m_goals") or []:
                persona = (g.get("m_personaName") or "").strip()
                if g.get("m_goalType") != "GOAL_TYPE_PERSONA" or not persona or g.get("m_displayImage1"):
                    continue
                picture = pick(persona, known, files, lines)
                if picture:
                    g["m_displayImage1"], touched = picture, True
                else:
                    left.append(f"{quest.get('m_questName')} {g.get('m_goalName')} ({persona})")
            if touched:
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                changed += 1
        print(f"{folder}: {changed} quests got their talk steps' portraits; {len(left)} steps left (no picture known)")
        for x in left:
            print(f"  left: {x}")


if __name__ == "__main__":
    main()
