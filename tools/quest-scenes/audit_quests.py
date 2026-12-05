r"""
What every played quest is missing, by kind of gap and world (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

Each step is held to what a working step of its kind carries in the game's own quests (CSR.wad) and in the Karamelle
quests that play right:
  talk      the person (m_personaName), their picture, the lines said at the step (a "Completion" or Hyperlink dialog)
  defeat    the creature (m_npcAdjectives), its name key (second tally text), its picture
  collect   the thing (m_itemAdjectives or a client tag); the server also tries the counter text as the object's name
  go to     where it finishes: a volume (m_proximityTag) or a zone entry (m_zoneEntry)
  any step  a goal text (m_goalTitle), a zone (m_destinationZone)
A quest needs a title, its book text (m_questInfo) and at least one step. The server's own quest check
(id-lookup/quest-check.json, written by the "questcheck" command) adds what only a running server can tell: steps with
no object, person or creature in their zone, and the like.

Usage: python audit_quests.py <Server folder> [report.md]
Changes nothing. Writes the report (default: quest-audit.md next to this file) and prints the summary.
"""
import collections
import glob
import json
import os
import re
import sys

def world(code):
    return code.split("-")[0]


def has_lines(goal, quest):
    """Lines said at a talk step: the step's own dialogs, or the quest's dialogs tagged for the step."""
    for dialogs in (goal.get("m_dialogList"), (goal.get("m_hyperlink") or {})):
        if isinstance(dialogs, dict):
            dialogs = dialogs.get("m_dialogs") or [dialogs]
        for d in dialogs or []:
            if isinstance(d, dict) and (d.get("m_dialogEntries") or d.get("m_dialog")):
                return True
    for r in ((goal.get("m_completeResults") or {}).get("m_results") or []):
        if (r.get("m_dialog") or {}).get("m_dialogEntries"):
            return True
    return False


def gaps(quest):
    """[(kind, step name)] for one quest."""
    out = []
    if not quest.get("m_questTitle"):
        out.append(("quest: no title", ""))
    # The book's text is in the quest's dialogs, not m_questInfo (empty in every quest): "Prep" or "QuestInfo" when it
    # is offered, "Underway" while it runs.
    tags = {d.get("m_dialogTag") for d in ((quest.get("m_dialogList") or {}).get("m_dialogs") or []) if d.get("m_dialogEntries")}
    if not tags & {"Prep", "QuestInfo"}:
        out.append(("quest: no offer text (Prep/QuestInfo)", ""))
    if "Underway" not in tags:
        out.append(("quest: no underway text", ""))
    goals = quest.get("m_goals") or []
    if not goals:
        out.append(("quest: no steps", ""))
    for g in goals:
        t, name = g.get("m_goalType", ""), g.get("m_goalName", "")
        if not g.get("m_goalTitle"):
            out.append(("step: no goal text", name))
        if not g.get("m_destinationZone"):
            out.append(("step: no zone", name))
        if t == "GOAL_TYPE_PERSONA":
            if not g.get("m_personaName"):
                out.append(("talk: no person", name))
            if not g.get("m_displayImage1"):
                out.append(("talk: no picture", name))
            if not has_lines(g, quest):
                out.append(("talk: no lines", name))
        elif t.startswith("GOAL_TYPE_BOUNTY"):
            if not g.get("m_npcAdjectives"):
                out.append(("defeat: no creature", name))
            if not (g.get("m_tallyCounter") or {}).get("m_descriptor2") and not (g.get("m_tallyCounter") or {}).get("m_descriptor"):
                out.append(("defeat: no name", name))
            if not g.get("m_displayImage1"):
                out.append(("defeat: no picture", name))
        elif t in ("GOAL_TYPE_USAGE", "GOAL_TYPE_SCAVENGE"):
            if not g.get("m_itemAdjectives") and not g.get("m_clientTags"):
                out.append(("collect/use: no object named (counter text only)", name))
        elif t == "GOAL_TYPE_WAYPOINT":
            if not g.get("m_proximityTag") and not g.get("m_zoneEntry"):
                out.append(("go to: nothing finishes it", name))
            if not g.get("m_displayImage1"):
                out.append(("go to: no picture (often blank in the game too)", name))
    return out


def problem_kind(text):
    """The server check's problem text without its names and numbers."""
    text = re.sub(r"'[^']*'|\"[^\"]*\"|\([^)]*\)", "…", text)
    text = re.sub(r"\b[A-Z]{2,4}-[\w-]+\b|\b[\w]+/[\w/]+\b|\d+", "…", text)
    return text.strip()[:110]


def main():
    server = sys.argv[1]
    report = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "quest-audit.md")
    by_kind = collections.defaultdict(lambda: collections.Counter())
    examples = collections.defaultdict(list)
    quests = 0
    for path in sorted(glob.glob(os.path.join(server, "spiraldb-extra", "QuestTemplates", "questtemplates_*.json"))):
        quest = json.load(open(path, encoding="utf-8-sig"))
        code = quest.get("m_questName") or os.path.basename(path)[15:-5]
        if "-W404-" in code:
            continue
        quests += 1
        for kind, step in gaps(quest):
            by_kind[kind][world(code)] += 1
            if len(examples[kind]) < 5:
                examples[kind].append(f"{code} {step}".strip())

    check = {}
    check_path = os.path.join(server, "id-lookup", "quest-check.json")
    if os.path.exists(check_path):
        data = json.load(open(check_path, encoding="utf-8-sig"))
        check = {"written": data.get("Written"), "quests": len(data.get("Quests") or [])}
        for q in data.get("Quests") or []:
            if "-W404-" in q.get("Code", ""):
                continue
            for p in q.get("Problems") or []:
                kind = "server check: " + problem_kind(p)
                by_kind[kind][world(q["Code"])] += 1
                if len(examples[kind]) < 5:
                    examples[kind].append(f"{q['Code']}: {p[:140]}")

    worlds = sorted({w for c in by_kind.values() for w in c}, key=lambda w: -sum(c.get(w, 0) for c in by_kind.values()))
    lines = [f"# Quest audit: {quests} played quests", "",
             f"Server quest check: {check.get('quests', 'not found')} quests, written {check.get('written', '-')}.", "",
             "| Gap | Total | " + " | ".join(worlds) + " |", "|---|---:|" + "---:|" * len(worlds)]
    for kind, counts in sorted(by_kind.items(), key=lambda kv: -sum(kv[1].values())):
        lines.append(f"| {kind} | {sum(counts.values())} | " + " | ".join(str(counts.get(w, "")) for w in worlds) + " |")
    lines += ["", "## Examples", ""]
    for kind, ex in sorted(examples.items(), key=lambda kv: -sum(by_kind[kv[0]].values())):
        lines.append(f"- **{kind}**: " + "; ".join(ex))
    with open(report, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("\n".join(lines[:len(by_kind) + 6]))
    print(f"\nReport: {report}")


if __name__ == "__main__":
    main()
