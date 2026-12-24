r"""
Defeat steps name their creature the game's way (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The steps made from the quest arrows (story_scenes.new_step) kept only the creature's English name, in the first tally
text: the quest book showed a bare "Defeat" (The Search Continues, LM-MAND-MAIN-002), and with no creature named the
server counted any creature beaten in the step's zone. The game's own defeat steps (CSR.wad) name the creature by its
adjective (AZ-Raptor-Warrior-F.AdjRef), its name key in the second tally text (WizardMobs_00001397) and its portrait,
as do the Karamelle steps that work. All three are in the creature's own file (ObjectData\...\<object>.xml in Root.wad),
and the step's arrow (poi.dat) names that creature.

Each defeat step with no adjectives gets its creature's: the creature its arrow points at; with no arrow, the one
creature of the step's name in its world. A step whose creature cannot be told is reported and left.

Usage: python fill_creatures.py <Server folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place (the server's spiraldb-extra and the repo's data/spiraldb); back them up first.
"""
import csv
import glob
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402
import story_scenes as St  # noqa: E402

ADJ = re.compile(rb"([\w\-]+\.AdjRef)")
NAME = re.compile(rb"((?:WizardMobs|WC-ActorDialog|WizardNPC|NPCs)_\d{8})")
PORTRAIT = re.compile(rb"(\|[\w\-]+\|WorldData\|GUI/NpcPortraits/[\w\-./ ]+?\.dds)")


def adjective(data):
    """The creature's adjective. A file's strings follow their length times two in one byte, which can itself be a
    letter or digit ("2LM_Lemur_Wild_B_01.AdjRef" is LM_Lemur_Wild_B_01.AdjRef, 25 long)."""
    for m in ADJ.finditer(data):
        for start in range(m.start(), m.end() - len(".AdjRef")):
            if start and data[start - 1] == 2 * (m.end() - start):
                return data[start:m.end()].decode("latin1")
    return ""


def facts(data):
    """(adjective, name key, portrait) from a creature's file; "" for what it lacks."""
    pick = lambda rx: (rx.search(data).group(1).decode("latin1") if rx.search(data) else "")
    return adjective(data), pick(NAME), pick(PORTRAIT)


def fill(goal, fact):
    """Gives a defeat step its creature; True when it changed."""
    adj, key, portrait = fact
    if not adj or goal.get("m_npcAdjectives"):
        return False
    goal["m_npcAdjectives"] = [adj]
    tally = goal.setdefault("m_tallyCounter", {"m_percentChance": 1.0, "m_count": 1, "m_tallyResults": {"m_results": []}})
    if key:
        tally["m_descriptor"], tally["m_descriptor2"] = "", key
    elif tally.get("m_descriptor") and not tally.get("m_descriptor2"):
        tally["m_descriptor"], tally["m_descriptor2"] = "", tally["m_descriptor"]
    if portrait and not goal.get("m_displayImage1"):
        goal["m_displayImage1"] = portrait
    return True


def self_check():
    data = b"\x00:LM_Mander_Warrior_A_01.AdjRef\x00&WizardMobs_00003907H\x00|_Shared|WorldData|GUI/NpcPortraits/Portrait_Mander_Warrior_E_MOB.dds,"
    f = facts(data)
    assert f == ("LM_Mander_Warrior_A_01.AdjRef", "WizardMobs_00003907", "|_Shared|WorldData|GUI/NpcPortraits/Portrait_Mander_Warrior_E_MOB.dds"), f
    g = {"m_npcAdjectives": [], "m_displayImage1": "", "m_tallyCounter": {"m_descriptor": "Shrine Guardian", "m_descriptor2": ""}}
    assert fill(g, f) and g["m_npcAdjectives"] == [f[0]] and g["m_tallyCounter"]["m_descriptor2"] == f[1]
    assert g["m_tallyCounter"]["m_descriptor"] == "" and g["m_displayImage1"] == f[2]
    assert not fill(g, f)  # a step that names its creature stays
    assert adjective(b"\x002LM_Lemur_Wild_B_01.AdjRef\x00") == "LM_Lemur_Wild_B_01.AdjRef"


def main():
    self_check()
    server, folders = sys.argv[1], sys.argv[2:]
    arrow_of = St.arrows()
    creatures, by_name = {}, {}
    with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore") as f:
        for row in csv.DictReader(f):
            if row.get("Kind") == "Creature" and row.get("Id", "").isdigit():
                creatures[int(row["Id"])] = row["Path"]
                world = row["Path"].split("/")[1] if row["Path"].count("/") > 1 else ""
                by_name.setdefault((row["Name"].strip().lower(), world), set()).add(row["Path"])
    files = {n: d for n, d in M.wad_entries(os.path.join(M.GAME, "Root.wad"),
                                             lambda n: n.startswith("ObjectData/") and n.endswith(".xml"))
             if n in set(creatures.values())}
    for folder in folders:
        changed, left = 0, []
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            name = quest.get("m_questName") or os.path.basename(path)[15:-5]
            steps = arrow_of.get(int(quest.get("m_questNameID") or 0) & 0xFFFFFFFF) or arrow_of.get(St.code_hash(name)) or []
            touched = False
            for g in quest.get("m_goals") or []:
                if not g.get("m_goalType", "").startswith("GOAL_TYPE_BOUNTY") or g.get("m_npcAdjectives"):
                    continue
                arrow = next((s for s in steps if s[0] == g.get("m_goalNameID")), None)
                obj = creatures.get(arrow[2]) if arrow else None
                if obj is None:
                    t = g.get("m_tallyCounter") or {}
                    world = (g.get("m_destinationZone") or "").split("/")[0]
                    world = {"Lemuria": "LM", "Novus": "NV", "Wallaru": "WL", "Karamelle": "KM", "Darkmoor": "DM"}.get(world, world)
                    hits = by_name.get(((t.get("m_descriptor") or t.get("m_descriptor2") or "").strip().lower(), world), set())
                    obj = next(iter(hits)) if len(hits) == 1 else None
                if obj and obj in files and fill(g, facts(files[obj])):
                    touched = True
                else:
                    left.append(f"{name} {g.get('m_goalName')}")
            if touched:
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                changed += 1
        print(f"{folder}: {changed} quests got their defeat steps' creatures; {len(left)} steps left (no creature known)")
        for x in left:
            print(f"  left: {x}")


if __name__ == "__main__":
    main()
