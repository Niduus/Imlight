r"""
Collect and use steps name their objects the game's way (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The rebuilt collect steps kept only their counter text ("Crystals"), so no object counted for them: Savage Science's
crystals in Mandoria (LM-MAND-MAIN-005) offered no X at all. The game's working collect steps name their objects by
adjective (m_itemAdjectives), and each object's own file (ObjectData\...\<object>.xml in Root.wad) holds its adjective,
its quest button picture and the quest event its interact option posts. A step gets the adjectives of:
  1. the objects whose files name the step's quest and that post an event naming the step's thing
     ("LM-MAND-MAIN-005CrystalGet" for "Crystals"), else that show the step's picture;
  2. else the objects that show the step's picture and are placed in the step's zone (gamedata.bin of its zone file).
Measured on the steps both ways reach: event and picture agree on every one. An object that only requires the step
(its option asks for "Goal 1") is not used: that can be the way to the step (a teleporter) and the server already
follows it on its own. Steps none of these reach are reported and left.

Usage: python fill_use_objects.py <spiraldb folder> [<spiraldb folder> ...]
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

CODE = rb"[A-Z]{2,4}-[A-Za-z0-9]+-[A-Za-z]+-\d{3}[a-z]?"
PIC = re.compile(rb"(\|[\w\-]+\|WorldData\|GUI/QuestButtons/[\w\-./ ]+?\.dds)")


def quest_strings(data):
    """({(quest, event suffix)}, {quest}) named in a file. A string follows its length times two in one byte, which can
    be a letter or digit ("4LM-MAND-MAIN-005CrystalGet"), so a string is read only as long as its length says."""
    events, codes = set(), set()
    for m in re.finditer(rb"[A-Z]{2,4}-[A-Za-z0-9]+-[A-Za-z]+-\d{3}", data):
        for start in range(m.start(), m.start() + 4):
            if not start or data[start - 1] % 2:
                continue
            whole = re.fullmatch(rb"(" + CODE + rb")([A-Za-z_]\w*)?", data[start:start + data[start - 1] // 2])
            if whole:
                code, suffix = whole.group(1).decode(), (whole.group(2) or b"").decode()
                (events.add((code, suffix)) if suffix else codes.add(code))
                break
    return events, codes


def key(text):
    text = re.sub(r"[^a-z0-9]", "", (text or "").lower())
    return text[:-1] if text.endswith("s") and len(text) > 4 else text


def event_names(suffix, counter):
    """Whether an event's words name the step's thing: "CrystalGet" names "Crystals", "ManaGather" names "Mana"."""
    k = key(counter)
    if len(k) < 3:
        return False
    words = [w.lower() for w in re.findall(r"[A-Z]?[a-z]+|[A-Z]+(?![a-z])|\d+", suffix)]
    words = [w[:-1] if w.endswith("s") and len(w) > 4 else w for w in words]
    return k in words or (len(k) >= 5 and k in "".join(words))


def self_check():
    events, codes = quest_strings(b"\x00j4LM-MAND-MAIN-005CrystalGetH\x00 LM-MAND-MAIN-005x\x00 LM-SKY-MAIN-001aH")
    assert events == {("LM-MAND-MAIN-005", "CrystalGet")} and codes == {"LM-MAND-MAIN-005", "LM-SKY-MAIN-001a"}, (events, codes)
    assert event_names("CrystalGet", "Crystals") and event_names("ManaGather", "Mana")
    assert not event_names("ManaGather", "Crystals") and not event_names("Go", "Go")


def main():
    self_check()
    folders = sys.argv[1:]
    objects, by_quest, by_picture = [], collections.defaultdict(list), collections.defaultdict(list)
    for name, data in M.wad_entries(os.path.join(M.GAME, "Root.wad"), lambda n: n.startswith("ObjectData/") and n.endswith(".xml")):
        adjective = F.adjective(data)
        if not adjective:
            continue
        events, codes = quest_strings(data)
        pictures = {m.group(1).decode() for m in PIC.finditer(data)}
        o = {"stem": os.path.basename(name)[:-4].lower().encode(), "adj": adjective, "pics": pictures, "events": events}
        for q in codes | {q for q, _ in events}:
            by_quest[q].append(o)
        for p in pictures:
            by_picture[p].append(o)
    zones = {}

    def placed(zone):
        if zone not in zones:
            wad, data = os.path.join(M.GAME, zone.replace("/", "-") + ".wad"), b""
            if os.path.exists(wad):
                data = dict(M.wad_entries(wad, lambda n: n == "gamedata.bin")).get("gamedata.bin", b"")
            zones[zone] = data.lower()
        return zones[zone]

    for folder in folders:
        changed, how, left = 0, collections.Counter(), []
        for path in sorted(glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))):
            quest = json.load(open(path, encoding="utf-8-sig"))
            code = quest.get("m_questName") or ""
            touched = False
            for g in quest.get("m_goals") or []:
                if (g.get("m_goalType") not in ("GOAL_TYPE_USAGE", "GOAL_TYPE_SCAVENGE") or "ScavengeGoal" not in g.get("$type", "")
                        or g.get("m_itemAdjectives") or g.get("m_clientTags")):
                    continue
                counter, picture = (g.get("m_tallyCounter") or {}).get("m_descriptor") or "", g.get("m_displayImage1") or ""
                own = by_quest.get(code, [])
                found = ({o["adj"] for o in own if any(q == code and event_names(s, counter) for q, s in o["events"])}
                         or {o["adj"] for o in own if picture and picture in o["pics"]})
                rule = "the quest's own objects"
                if not found and picture:
                    data = placed((g.get("m_destinationZone") or "").strip())
                    found = {o["adj"] for o in by_picture.get(picture, []) if data and o["stem"] in data}
                    rule = "picture, placed in the step's zone"
                if found:
                    g["m_itemAdjectives"], touched = sorted(found), True
                    how[rule] += 1
                else:
                    left.append(f"{code} {g.get('m_goalName')} ({counter})")
            if touched:
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                changed += 1
        print(f"{folder}: {changed} quests got their collect steps' objects ({dict(how)}); {len(left)} steps left")
        for x in left:
            if "-W404-" not in x:
                print(f"  left: {x}")


if __name__ == "__main__":
    main()
