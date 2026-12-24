r"""
Pictures for quest steps that have none (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

Wizard404 records a step's picture only for the steps someone was seen doing; the steps rebuild_steps.py added from the
quest arrows have none, and the quest book shows a bare "?" (Lion's Care, "Go To" the Lion's Office). A step without a
picture gets, when one is certain:
  * go to: the game's picture of that room (GUI/QuestButtons/LM-Location-Heap-LionsMind.dds for LM_Z07_LionsMind), else
    the one picture the server's other quests show for going to that room;
  * talk: the picture the server's other quests (steps and lines) show for that NPC or a copy of it (NPC03d of NPC03);
  * defeat: the picture the server's other quests show for that creature.
A talk or defeat step with no certain picture keeps none.

Usage: python fill_pictures.py <QuestTemplates folder> <questbuttons.txt> [--write] [--also <QuestTemplates folder>]
questbuttons.txt: the GUI/QuestButtons/ file names of _Shared-WorldData.wad, one a line.
"""
import collections
import json
import os
import re
import sys

PREFIX = "|_Shared|WorldData|"
UNIVERSAL = PREFIX + "GUI/QuestButtons/Location_Universal.dds"  # the game's own "go to" picture for a place with none


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def npc_key(name):
    """The NPC without "_Persona" and its copy letter (LM-HEAP-NPC03d -> lmheapnpc03)."""
    name = re.sub(r"_Persona$", "", name or "").replace("_", "-")
    return norm(re.sub(r"(?<=\d)-?[A-Za-z]$", "", name))


def room_word(zone):
    """LM_Z07_LionsMind -> lionsmind; AH_Z10I06_SecondCrossing -> secondcrossing."""
    last = (zone or "").split("/")[-1]
    return norm(re.sub(r"^[A-Za-z]{2,4}_Z\d+[A-Za-z]?\d*_", "", last))


def only(counter):
    return next(iter(counter)) if len(counter) == 1 else None


def main():
    folder, buttons = sys.argv[1], sys.argv[2]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    files = [n.strip() for n in open(buttons, encoding="utf-8") if n.strip()]
    # Location pictures by world and room: LM-Location-Heap-LionsMind, LM_Location_Telos_HallOfHeroes, Location_AQ_Pompeii.
    places = [(norm(os.path.basename(f)[:-4]), PREFIX + f) for f in files
              if f.startswith("GUI/QuestButtons/") and "location" in f.lower()]

    def room_picture(world, zone):
        word = room_word(zone)
        hits = {p for n, p in places if word and n.endswith(word) and world in n}
        return only(hits)

    quests = {fn: json.load(open(os.path.join(folder, fn), encoding="utf-8-sig")) for fn in os.listdir(folder)}
    zone_pics, npc_pics, mob_pics = (collections.defaultdict(collections.Counter) for _ in range(3))
    for q in quests.values():
        for g in q.get("m_goals") or []:
            img = g.get("m_displayImage1") or ""
            if not img:
                continue
            t = g.get("m_goalType")
            if t == "GOAL_TYPE_WAYPOINT" and "QuestButtons/" in img:
                zone_pics[(g.get("m_destinationZone") or "").lower()][img] += 1
            elif t == "GOAL_TYPE_PERSONA" and g.get("m_personaName"):
                npc_pics[npc_key(g["m_personaName"])][img] += 1
            elif t == "GOAL_TYPE_BOUNTY":
                for k in (g.get("m_npcAdjectives") or []) + [((g.get("m_tallyCounter") or {}).get("m_descriptor2") or "")]:
                    if k:
                        mob_pics[k][img] += 1
        for e in re.finditer(r'"m_personaName": "([^"]+)"[^{}]*?"m_picture": "([^"]+)"', json.dumps(q)):
            npc_pics[npc_key(e.group(1))][e.group(2) if e.group(2).startswith("|") else PREFIX + e.group(2)] += 1

    filled, kinds = 0, collections.Counter()
    for fn, q in sorted(quests.items()):
        changed = False
        for g in q.get("m_goals") or []:
            if g.get("m_displayImage1"):
                continue
            t, zone, pic = g.get("m_goalType"), g.get("m_destinationZone") or "", None
            if t == "GOAL_TYPE_WAYPOINT" and zone:
                pic = room_picture(fn[15:17].lower(), zone) or only(zone_pics.get(zone.lower(), {})) or UNIVERSAL
            elif t == "GOAL_TYPE_PERSONA":
                pic = only(npc_pics.get(npc_key(g.get("m_personaName")), {}))
            elif t == "GOAL_TYPE_BOUNTY":
                keys = (g.get("m_npcAdjectives") or []) + [((g.get("m_tallyCounter") or {}).get("m_descriptor2") or "")]
                pic = next((p for k in keys if k for p in [only(mob_pics.get(k, {}))] if p), None)
            if pic:
                g["m_displayImage1"] = pic
                changed = True
                filled += 1
                kinds[t] += 1
        if changed and write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(q, f, indent=2, ensure_ascii=False)
        if changed and fn.endswith("LM-HEAP-MAIN-012.json"):
            print("LM-HEAP-MAIN-012:", [(g["m_goalName"], (g.get("m_displayImage1") or "").split("/")[-1]) for g in q["m_goals"]])
    print(f"{filled} pictures {'filled' if write else 'to fill'}: {dict(kinds)}")


if __name__ == "__main__":
    main()
