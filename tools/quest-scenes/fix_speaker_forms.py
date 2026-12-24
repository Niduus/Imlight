r"""
Dialogue lines name the form of their speaker that stands where they are said (Copyright (C) 2026 Niduus, AGPL like the
rest of Imlight).

One character often has several forms (templates), each standing in other places as the story goes: Mandar is
LM-Mandoria-NPC05-01 and -03 in Mandoria, -02 in the Monitoring Station. A line names one form (m_personaName,
m_actorTemplateID), and the game shows that form if it stands there. The lines rebuilt from Wizard404 only had the
speaker's name, so the converter picked a form, often one standing elsewhere: The Fane of the Ancient One's offer
(LM-MAND-MAIN-008) names the Monitoring Station's Mandar, and in Mandoria only the Duck Savage showed while both spoke.
Measured over the lines' places: 0-3% of the lines of the quests from the game's files name a form not standing there
(Azteca, Avalon, Zafaria, Celestia, Wizard City), 15-23% of the converted ones (Lemuria, Novus, Darkmoor).

Where a line is said: an offer ("Prep") where its first speaker (the giver) stands, a step's lines in the step's zone,
the quest's closing lines in its last step's zone. Where the live game has each form: spiraldb-extra/Shops/npc-zones.json
(Wizard404's zone lists) and each zone's own file (gamedata.bin, every object it places, by template ID). The quests in the game's own files (CSR.wad) are left: their lines are the game's. A line whose form does not stand there gets the one other form of that character that does;
with several there, the one this quest's own talk steps name, else the one named by the nearest quest before it in
the story (the quest it needs, and so on back): the form the story last met the character in there. Otherwise it is left (reported when no form stands there).

Usage: python fix_speaker_forms.py <Server folder> [--backup=<folder>] <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place; with --backup, each one it changes is first copied into <folder>\<n>\.
"""
import collections
import csv
import glob
import json
import os
import re
import shutil
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402


TEMPLATE_FIELD = bytes([0xAF, 0xA9, 0xC8, 0x25])  # m_templateID of a placed object in a zone's gamedata.bin, then the ID (4 bytes)


def game_placement():
    """{template ID: {zone path}} from every zone's own file: what the game places where, hidden or not."""
    import struct
    at = collections.defaultdict(set)
    for wad in glob.glob(os.path.join(M.GAME, "*.wad")):
        base = os.path.basename(wad)[:-4]
        try:
            data = dict(M.wad_entries(wad, lambda n: n == "gamedata.bin")).get("gamedata.bin")
        except (OSError, ValueError, KeyError):
            continue
        zone = next((z.decode("latin1") for z in re.findall(rb"[\w/\- ]{3,}", (data or b"")[:400])
                     if z.decode("latin1").replace("/", "-") == base), None)
        if not zone:
            continue
        i = data.find(TEMPLATE_FIELD)
        while i != -1:
            at[struct.unpack("<I", data[i + 4:i + 8])[0]].add(zone)
            i = data.find(TEMPLATE_FIELD, i + 4)
    return at


def pick(current, zones, at, forms_of, own):
    """The form to name instead of <current>, or None to leave it."""
    if not zones or at.get(current, set()) & zones:
        return None
    there = [f for f in forms_of if f != current and at.get(f, set()) & zones]
    if len(there) == 1:
        return there[0]
    for named_by in own:  # this quest's talk steps, then those of the quests before it in the story
        named = [f for f in there if f in named_by]
        if len(named) == 1:
            return named[0]
    return None


def self_check():
    at = {1: {"MonStation"}, 2: {"Mandoria", "Cell"}, 3: {"Mandoria"}, 4: {"Clearing"}}
    assert pick(1, {"Clearing"}, at, [1, 4], set()) == 4
    assert pick(1, {"Mandoria"}, at, [1, 2, 3], [set()]) is None  # two there, no quest names either
    assert pick(1, {"Mandoria"}, at, [1, 2, 3], [{3}]) == 3
    assert pick(1, {"Mandoria"}, at, [1, 2, 3], [set(), {2, 3}, {3}]) == 3  # the nearest quest naming one of them
    assert pick(2, {"Mandoria"}, at, [1, 2, 3], [set()]) is None  # already there


def main():
    self_check()
    args = sys.argv[1:]
    backup = args.pop(1) if len(args) > 2 and args[0:2] and args[1].startswith("--backup=") else None
    backup = backup.split("=", 1)[1] if backup else None
    server, folders = args[0], args[1:]
    nz = json.load(open(os.path.join(server, "spiraldb-extra", "Shops", "npc-zones.json"), encoding="utf-8-sig"))
    zone_list = [z[0] for z in nz["Zones"]]
    at = collections.defaultdict(set, {int(t): {zone_list[i] for i in v} for t, v in nz["Npcs"].items()})
    for t, zones in game_placement().items():
        at[t] |= zones
    name, stem, by_stem = {}, {}, {}
    with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore") as f:
        for row in csv.DictReader(f):
            if row.get("Kind") == "Npc" and row.get("Id", "").isdigit():
                t = int(row["Id"])
                name[t], stem[t] = row["Name"].strip(), os.path.basename(row["Path"])[:-4]
                by_stem[stem[t].lower()] = t
    forms = collections.defaultdict(list)
    for t, n in name.items():
        if "standin" not in stem[t].lower():  # an editor stand-in is never shown (the server leaves them out)
            forms[n].append(t)

    def template(entry):
        return entry.get("m_actorTemplateID") or by_stem.get(re.sub(r"_persona$", "", (entry.get("m_personaName") or "").lower()))

    game = M.game_quest_names()

    def talks(quest):
        return {by_stem.get(re.sub(r"_persona$", "", (g.get("m_personaName") or "").lower())) for g in quest.get("m_goals") or []} - {None}

    for folder in folders:
        changed_quests, changed_lines, nowhere = 0, 0, collections.Counter()
        talked, before = {}, {}
        for path in glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json")):
            q = json.load(open(path, encoding="utf-8-sig"))
            talked[q.get("m_questName")] = talks(q)
            needs = re.findall(r'"m_questName": "([^"]+)"', json.dumps(q.get("m_requirements") or {}))
            before[q.get("m_questName")] = needs[0] if len(needs) == 1 else None

        def story(code):
            """This quest's talk steps, then those of each quest it needs, back to ten quests."""
            out, seen = [], set()
            while code and code not in seen and len(out) < 10:
                seen.add(code)
                out.append(talked.get(code, set()))
                code = before.get(code)
            return out
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            if quest.get("m_questName") in game:
                continue
            goals = quest.get("m_goals") or []
            own = story(quest.get("m_questName"))
            places = []
            for d in (quest.get("m_dialogList") or {}).get("m_dialogs") or []:
                entries = d.get("m_dialogEntries") or []
                if entries and d.get("m_dialogTag") in ("Prep", "Underway"):
                    places.append((entries, at.get(template(entries[0]), set())))
                elif entries and d.get("m_dialogTag") == "Complete" and goals:
                    places.append((entries, {goals[-1].get("m_destinationZone")}))
            for g in goals:
                zone = {g.get("m_destinationZone")}
                for d in (g.get("m_dialogList") or {}).get("m_dialogs") or []:
                    places.append((d.get("m_dialogEntries") or [], zone))
                for r in (g.get("m_completeResults") or {}).get("m_results") or []:
                    places.append(((r.get("m_dialog") or {}).get("m_dialogEntries") or [], zone))
            touched = False
            for entries, zones in places:
                zones = {z for z in zones if z}
                for e in entries:
                    t = template(e)
                    if t not in name:
                        continue
                    new = pick(t, zones, at, forms[name[t]], own)
                    if new:
                        e["m_actorTemplateID"], e["m_personaName"] = new, stem[new] + "_Persona"
                        touched, changed_lines = True, changed_lines + 1
                    elif zones and not any(at.get(f, set()) & zones for f in forms[name[t]]):
                        nowhere[quest.get("m_questName", "")[:2]] += 1
            if touched:
                if backup:
                    os.makedirs(os.path.join(backup, str(folders.index(folder))), exist_ok=True)
                    shutil.copy2(path, os.path.join(backup, str(folders.index(folder))))
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                changed_quests += 1
        print(f"{folder}: {changed_lines} lines in {changed_quests} quests now name the form standing there; "
              f"lines whose speaker has no form there (left): {dict(nowhere)}")


if __name__ == "__main__":
    main()
