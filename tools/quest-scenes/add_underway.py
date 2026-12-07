r"""
The reminder a quest giver says while the quest is under way, where the converter left it out (Copyright (C) 2026 Niduus,
AGPL like the rest of Imlight).

From Lemuria on, a quest's "Underway" line is line 0 of its text file, said by whoever says the last "Prep" line, with that
speaker's next voice file (all 14 such quests with a voiced reminder follow this). A quest with no Underway dialog whose
line 0 is in the missing list gets one; the voice file is used only if it exists and no quest plays it yet.

Usage: python add_underway.py <Server folder> <missing list> <voices.json> [--write <QuestTemplates folder>...]
"""
import copy, glob, json, os, re, sys

server, missing_path, voices_path = sys.argv[1:4]
targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
qdir = os.path.join(server, "spiraldb-extra", "QuestTemplates")
voices = json.load(open(voices_path))
used = set()
for f in glob.glob(os.path.join(qdir, "*.json")):
    used |= set(re.findall(r'"m_soundFile":\s*"([^"]+)"', open(f, encoding="utf-8").read()))

wanted = {}
cur = None
for line in open(missing_path, encoding="utf-8").read().splitlines():
    if not line.startswith("\t"):
        cur = line.split("\t")[0]
    elif line.split("\t")[1].endswith("_00000000"):
        wanted[cur] = line.split("\t")[1]

done = 0
# Measured on Lemuria only; LM-MAND-MAIN-003's reminder is the Mander guard's ("This is not a request"), not its last Prep speaker's.
NOT = {"LM-MAND-MAIN-003"}
for quest, key in sorted(wanted.items()):
    if not quest.startswith("LM-") or quest in NOT:
        continue
    q = json.load(open(os.path.join(qdir, f"questtemplates_{quest}.json"), encoding="utf-8"))
    dialogs = (q.get("m_dialogList") or {}).get("m_dialogs") or []
    tags = {d.get("m_dialogTag"): d for d in dialogs}
    if (tags.get("Underway") or {}).get("m_dialogEntries") or not (tags.get("Prep") or {}).get("m_dialogEntries"):
        continue
    last = tags["Prep"]["m_dialogEntries"][-1]
    e = copy.deepcopy(last)
    e.update(m_dialog=key, m_soundFile="")
    m = re.match(r"(.*_)(\d+)(\.mp3)$", last.get("m_soundFile") or "")
    if m:
        nxt = f"{m.group(1)}{int(m.group(2)) + 1:0{len(m.group(2))}d}{m.group(3)}"
        if nxt in voices and nxt not in used:
            e["m_soundFile"] = nxt
            used.add(nxt)
    if "Underway" in tags:
        tags["Underway"]["m_dialogEntries"] = [e]
    else:
        dialogs.append({"m_dialogTag": "Underway", "m_dialogEntries": [e]})
    done += 1
    print(f"{quest}: {e['m_personaName'] or e['m_nameOverride']} {'voiced ' + e['m_soundFile'].split('/')[-1] if e['m_soundFile'] else 'silent'}")
    for folder in targets:
        dest = os.path.join(folder, f"questtemplates_{quest}.json")
        if os.path.exists(dest):
            json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
print(f"{done} reminders")
