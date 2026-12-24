r"""
Lines a quest never plays get back from its Wizard404 record (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

A record lists the quest's lines in the order they played, each with speaker, portrait and voice, but not the step each
belongs to; the converter left some out (37 of the Old One's lines in AR-PreLM-MAIN-001). A line the quest's own text
file holds and the quest never plays (missing-lines-empyrea-on.txt, from audit_missing_lines.py) goes into the scene of
the line it followed in the record, right after it. When that line and the record's next placed line are in different
scenes, the speaker decides: the line joins the scene whose neighbouring line has its speaker, else the one before.
Measured on the game's own quests, a line between two lines of one scene lands right 88% of the time.

Usage: python restore_record_lines.py <Server folder> <wizard404 raw folder> <missing list> <out folder> [--write <QuestTemplates folder>...]
Writes changed quests to <out>\QuestTemplates and a report; with --write also into the given folders.
"""
import copy, glob, json, os, re, sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "quest-rebuild"))
import rebuild

server, raw, missing_path, out = sys.argv[1:5]
targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
os.makedirs(os.path.join(out, "QuestTemplates"), exist_ok=True)
norm = lambda s: re.sub(r"#-?\d+:[^#]*#|[^a-z0-9]", "", (s or "").lower())[:50]
texts = rebuild.lang_tables()
KEY = re.compile(r"^(WizQst[0-9A-F]+)_(\d+)$")


def text_of(dialog):
    m = KEY.match(dialog or "")
    return texts.get(m.group(1), {}).get(int(m.group(2)), "") if m else dialog


missing, cur = {}, None
for line in open(missing_path, encoding="utf-8").read().splitlines():
    if not line.startswith("\t"):
        cur = line.split("\t")[0]; missing[cur] = []
    else:
        _, key, _ = line.split("\t", 2)
        missing[cur].append(key)

aliases = json.load(open(os.path.join(server, "spiraldb-extra", "QuestCodeAliases.json"), encoding="utf-8"))
records = {}
for f in glob.glob(os.path.join(raw, "*.json")):
    try:
        d = json.load(open(f, encoding="utf-8"))["data"]["quest"]
    except Exception:
        continue
    name = d.get("promoted_object_name") or ""
    records.setdefault(aliases.get(name, name), []).extend((d.get("parsed_data") or {}).get("dialog_list") or [])

report, total = [], 0
for quest, keys in missing.items():
    order = records.get(quest) or []
    rank = {}
    for i, x in enumerate(order):
        rank.setdefault(norm(x.get("dialog")), i)
    wanted = {rank[norm(text_of(k))]: k for k in keys if norm(text_of(k)) in rank}
    if not wanted:
        continue
    path = os.path.join(server, "spiraldb-extra", "QuestTemplates", f"questtemplates_{quest}.json")
    q = json.load(open(path, encoding="utf-8"))

    # Every placed line: (its entries list, the entry), by its place in the record.
    placed = {}
    def walk(o):
        if isinstance(o, dict):
            if isinstance(o.get("m_dialogEntries"), list):
                for e in o["m_dialogEntries"]:
                    r = rank.get(norm(text_of(e.get("m_dialog"))))
                    if r is not None:
                        placed.setdefault(r, (o["m_dialogEntries"], e))
            for v in o.values():
                walk(v)
        elif isinstance(o, list):
            for v in o:
                walk(v)
    walk(q)
    if not placed:
        report.append(f"{quest}: none of its record's lines are placed; {len(wanted)} left out")
        continue

    # A line the quest already plays, written out a little differently (DM-MORT-MAIN-004's Miranda Briar), stays single.
    already = [r for r in wanted if r in placed]
    for r in already:
        del wanted[r]

    # The talk steps' own conversations, by the NPC talked to.
    talks = {}
    for g in q.get("m_goals") or []:
        if g.get("m_goalType") == "GOAL_TYPE_PERSONA" and g.get("m_personaName"):
            lists = [d["m_dialogEntries"] for d in (g.get("m_dialogList") or {}).get("m_dialogs") or []
                     if d.get("m_dialogTag") == "Completion" and d.get("m_dialogEntries")]
            talks.setdefault(g["m_personaName"], []).extend(lists)

    done, skipped = [], []
    for r in sorted(wanted):
        x = order[r]
        before = max((p for p in placed if p < r), default=None)
        after = min((p for p in placed if p > r), default=None)
        who = x.get("persona") or ""
        # The record's order is not always the steps' order (AR-PreLM-MAIN-001 lists Bartleby's lines early), so only
        # a line between two lines of one scene, or said by the one NPC a talk step is with, has a known place.
        if before is not None and after is not None and placed[before][0] is placed[after][0]:
            entries, near = placed[before]; at = entries.index(near) + 1
        elif who and len(talks.get(who, [])) == 1:
            entries = talks[who][0]
            prior = [e for e in entries if (rank.get(norm(text_of(e.get("m_dialog")))) or -1) < r]
            near = prior[-1] if prior else entries[0]
            at = entries.index(near) + 1 if prior else 0
        else:
            skipped.append(wanted[r].split("_")[-1].lstrip("0") or "0")
            continue
        e = copy.deepcopy(near)
        e.update({"m_dialog": wanted[r], "m_personaName": x.get("persona") or "", "m_nameOverride": x.get("name_override") or "",
                  "m_nameSTKey": x.get("name_st_key") or "", "m_picture": x.get("picture") or "",
                  "m_soundFile": x.get("sound_file") or "", "m_actorTemplateID": x.get("actor_template_id") or 0})
        entries.insert(at, e)
        placed[r] = (entries, e)
        done.append(wanted[r].split("_")[-1].lstrip("0") or "0")

    total += len(done)
    report.append(f"{quest}: {len(done)} lines back ({', '.join(done)})" + (f"; {len(already)} already played" if already else "")
                  + (f"; {len(skipped)} with no known place left out ({', '.join(skipped)})" if skipped else ""))
    if not done:
        continue
    for folder in [os.path.join(out, "QuestTemplates")] + targets:
        dest = os.path.join(folder, f"questtemplates_{quest}.json")
        if folder == os.path.join(out, "QuestTemplates") or os.path.exists(dest):
            json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)

open(os.path.join(out, "report.txt"), "w", encoding="utf-8").write("\n".join(report) + "\n")
print("\n".join(report)); print(f"{total} lines back in {sum(1 for r in report if not re.search(r': 0 lines back|none of', r))} quests")
