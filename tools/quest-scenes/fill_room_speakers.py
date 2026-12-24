r"""
Scene lines that name no speaker get the room's one NPC (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The game-named quests of the newer worlds came from records that do not say who speaks an encounter's lines, so about a
thousand lines name nobody: no speaker, portrait, voice or actor. The server sends them and the game shows nothing ("Buck,
Bantam, Bass", LM-TELOS-ENC-001). Nothing in the game files says who speaks them, and guessing by the voice files' lengths
was wrong far more often than right. A line that names nobody gets a speaker only when the room it plays in (the line's
camera zone) places exactly one NPC (copies such as LM-TELOS-NPC09-B count as that NPC) and the quest fights nothing
there (foes speak too, and they are spawned, not placed): its persona, actor template and
the portrait the other quests show for it. Voices are left out: which file is not known. Every other line is left.

Usage: python fill_room_speakers.py <Server folder> <zone dump> [--write] [--also <QuestTemplates folder>]
zone dump: TeleportCheck.exe zone - <GameData folder> (tools/teleport-check), every zone's placed objects.
"""
import collections
import csv
import json
import os
import re
import sys

OBJECT = re.compile(r"object '(.*)' template (\d+) ")


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def npc_key(name):
    """An NPC object without "_Persona" and its copy letter (LM-TELOS-NPC09-B -> lmtelosnpc09)."""
    name = re.sub(r"_Persona$", "", name or "").replace("_", "-")
    return norm(re.sub(r"(?<=\d)-?[A-Za-z]$", "", name))


def walk(o):
    if isinstance(o, dict):
        if o.get("m_dialog") and "m_soundFile" in o:
            yield o
        for v in o.values():
            yield from walk(v)
    elif isinstance(o, list):
        for v in o:
            yield from walk(v)


def blank(e):
    return not any(e.get(k) for k in ("m_personaName", "m_nameOverride", "m_picture", "m_soundFile", "m_actorTemplateID"))


def main():
    server, dump = sys.argv[1], sys.argv[2]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    folder = os.path.join(server, "spiraldb-extra", "QuestTemplates")

    npcs = {}  # template -> (display name, object name)
    with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", errors="ignore") as f:
        for row in csv.DictReader(f):
            if row.get("Kind") == "Npc" and row.get("Id", "").isdigit() and row.get("Name", "").strip():
                npcs[int(row["Id"])] = (row["Name"].strip(), os.path.splitext(os.path.basename(row.get("Path", "")))[0])

    placed, zone = collections.defaultdict(list), None
    for line in open(dump, encoding="utf-8", errors="replace"):
        if line.startswith("==== "):
            zone = line[5:].strip()[:-4].lower()
        elif zone and (m := OBJECT.match(line)) and int(m.group(2)) in npcs:
            placed[zone].append(int(m.group(2)))

    def room_npc(zone_path):
        """(template, object name) of the room's one NPC, or None."""
        here = placed.get((zone_path or "").replace("/", "-").lower(), [])
        families = {npc_key(npcs[t][1]) for t in here}
        if len(families) != 1:
            return None
        # The main object (no copy letter) when placed, else the first copy.
        t = min(here, key=lambda t: (npc_key(npcs[t][1]) != norm(npcs[t][1]), npcs[t][1]))
        return t, npcs[t][1]

    quests = {fn: json.load(open(os.path.join(folder, fn), encoding="utf-8-sig")) for fn in os.listdir(folder) if fn.endswith(".json")}
    pics = collections.defaultdict(collections.Counter)  # npc family -> portraits shown for it
    for q in quests.values():
        for e in walk(q):
            if e.get("m_personaName") and e.get("m_picture"):
                pics[npc_key(e["m_personaName"])][e["m_picture"]] += 1

    named, left, rooms = 0, 0, collections.Counter()
    for fn, q in sorted(quests.items()):
        if "-W404-" in (q.get("m_questName") or ""):
            continue
        changed = False
        fights = {(g.get("m_destinationZone") or "").lower() for g in q.get("m_goals") or [] if g.get("m_goalType") == "GOAL_TYPE_BOUNTY"}
        for e in walk(q):
            if not blank(e):
                continue
            # A room the quest fights in is left: the foes speak too, and they are spawned, not placed.
            found = None if (e.get("m_cameraZoneName") or "").lower() in fights else room_npc(e.get("m_cameraZoneName"))
            if not found:
                left += 1
                continue
            template, obj = found
            e["m_personaName"] = obj + "_Persona"
            e["m_actorTemplateID"] = template
            if pics[npc_key(obj)]:
                e["m_picture"] = pics[npc_key(obj)].most_common(1)[0][0]
            changed = True
            named += 1
            rooms[f"{e.get('m_cameraZoneName')} -> {npcs[template][0]}"] += 1
        if changed and write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(q, f, indent=2, ensure_ascii=False)
    print(f"{named} lines {'given' if write else 'to give'} the room's one NPC; {left} left (no NPC or several in the room)")
    for room, n in rooms.most_common():
        print(f"  {n:4} {room}")


if __name__ == "__main__":
    main()
