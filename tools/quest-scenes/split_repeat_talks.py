r"""
Lines of a later talk to the same NPC, which the converter put into the earlier talk (Copyright (C) 2026 Niduus, AGPL
like the rest of Imlight).

When a quest sends you to the same NPC twice and the second talk says nothing, the first talk's conversation often ends
with what the NPC says on your return ("You won? Congratulations..."). The text file keeps script order, so those are
the first talk's last lines numbered after every line played between the two talks. They move to the second talk only
when the lines that stay are all numbered before the last line played in between (LM-URSAI-MAIN-001's first talk is
out of order and stays as it is), and at least one line stays.

Usage: python split_repeat_talks.py <QuestTemplates folder> [--write <QuestTemplates folder>...]
Without --write it only reports.
"""
import collections, glob, json, os, re, sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "quest-rebuild"))
import rebuild

T = "Imcodec.ObjectProperty.TypeCache.{}, Imcodec.ObjectProperty"
norm = lambda s: re.sub(r"#-?\d+:[^#]*#|[^a-z0-9]", "", (s or "").lower())[:50]
base = lambda p: re.sub(r"(-[A-Z0-9]{1,2})?_Persona$", "", p or "")  # NPC05-B and NPC05 are one NPC in two places


def cut_at(first, between):
    """How many of the first talk's line numbers stay; len(first) when none move."""
    if not between:
        return len(first)
    cut = len(first)
    while cut > 0 and first[cut - 1] is not None and first[cut - 1] > max(between):
        cut -= 1
    stay = [n for n in first[:cut] if n is not None]
    return cut if cut > 0 and (not stay or max(stay) < max(between)) else len(first)


assert cut_at([7, 8, 9, 15, 16], [11, 12, 13, 14]) == 3
assert cut_at([26, 15, 27, 28, 23, 24], [20, 21, 22]) == 6  # out of order: stays
assert cut_at([12, 13, 18], [8, 9]) == 3  # nothing would stay
assert cut_at([9, 10, 14], [6, 13]) == 2


def completion(g):
    return next((d for d in ((g.get("m_dialogList") or {}).get("m_dialogs") or [])
                 if d.get("m_dialogTag") == "Completion" and d.get("m_dialogEntries")), None)


def main():
    qdir = sys.argv[1]
    targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
    texts = rebuild.lang_tables()
    moved = 0
    for f in sorted(glob.glob(os.path.join(qdir, "*.json"))):
        q = json.load(open(f, encoding="utf-8"))
        goals = q.get("m_goals") or []
        tables = collections.Counter(re.findall(r"(WizQst[0-9A-F]+)_\d+", json.dumps(q)))
        if not tables:
            continue
        table = tables.most_common(1)[0][0]
        bytext = {norm(x): n for n, x in texts.get(table, {}).items()}

        def num(e):
            m = re.match(table + r"_(\d+)$", e.get("m_dialog") or "")
            return int(m.group(1)) if m else bytext.get(norm(e.get("m_dialog")))

        def nums(o, out):
            if isinstance(o, dict):
                if isinstance(o.get("m_dialogEntries"), list):
                    out += [num(e) for e in o["m_dialogEntries"]]
                for v in o.values():
                    nums(v, out)
            elif isinstance(o, list):
                for v in o:
                    nums(v, out)
            return out

        changed = False
        for b, later in enumerate(goals):
            if later.get("m_goalType") != "GOAL_TYPE_PERSONA" or completion(later):
                continue
            a = next((i for i in range(b - 1, -1, -1) if goals[i].get("m_goalType") == "GOAL_TYPE_PERSONA"
                      and base(goals[i].get("m_personaName")) == base(later.get("m_personaName")) and completion(goals[i])), None)
            if a is None:
                continue
            entries = completion(goals[a])["m_dialogEntries"]
            between = [n for n in nums([goals[a].get("m_completeResults")] + [[g.get("m_completeResults"), g.get("m_dialogList"),
                       g.get("m_activateResults")] for g in goals[a + 1:b]], []) if n is not None]
            cut = cut_at([num(e) for e in entries], between)
            if cut == len(entries):
                continue
            later["m_dialogList"] = later.get("m_dialogList") or {"$type": T.format("ActorDialogList"), "m_dialogs": []}
            talk = next((d for d in later["m_dialogList"]["m_dialogs"] if d.get("m_dialogTag") == "Completion"), None)
            if talk is None:
                talk = {"m_dialogTag": "Completion", "m_dialogEntries": []}
                later["m_dialogList"]["m_dialogs"].append(talk)
            talk["m_dialogEntries"] = entries[cut:]
            del entries[cut:]
            moved += len(talk["m_dialogEntries"])
            changed = True
            print(f"{os.path.basename(f)[15:-5]}: talk {a} -> {b}, {len(talk['m_dialogEntries'])} lines")
        if changed:
            for folder in targets:
                dest = os.path.join(folder, os.path.basename(f))
                if os.path.exists(dest):
                    json.dump(q, open(dest, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
    print(f"{moved} lines moved")


if __name__ == "__main__":
    main()
