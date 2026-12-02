r"""
Scene lines go on the step Wizard404 saw them play on (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

A Wizard404 record watched on live names, for some scene lines, the step that was under way when the line played
(goal_index, "latest_observed_goal"). The scene tools placed lines by order and guessed: 202 of the 253 placed lines so
linked were on another step (AH-DARK-MAIN-010 played all 28 lines at its first step; live plays 16 during "Reunite" in
the Eastern Sea and 12 during the talk at the Bale Flotilla).

A line seen while step k was under way played when step k began (the end of step k-1) or when it ended. The stand-in it
plays at says which: in step k's room, at the end of step k; only in step k-1's room, at the end of step k-1. Without a
stand-in, the end of step k. The last step's end is the quest's end, so a line seen there plays at the end of the step
before. A line Wizard404 did not link goes with the line before it (one talk); before any linked line it stays.

Usage: python place_by_links.py <Server folder> <standins.json> <out folder>
Writes changed quests to <out>\QuestTemplates and a report; never writes into the server.
"""
import glob
import json
import os
import sys

import make_scenes as M
import place_by_standins as P
import story_scenes as St
from fix_voices import VOICE

RAW = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "wizard404-quests", "raw")
CODES = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "wizard404-quests", "codes.json")


def records(names):
    """Quest name -> {dialog key: step index seen} for records with step links."""
    codes = json.load(open(CODES, encoding="utf-8")) if os.path.exists(CODES) else {}
    by_hash = {St.code_hash(n): n for n in names}
    out = {}
    for path in glob.glob(os.path.join(RAW, "*.json")):
        try:
            pd = json.load(open(path, encoding="utf-8"))["data"]["quest"]["parsed_data"]
        except (OSError, ValueError, KeyError, TypeError):
            continue
        dialog = [x for x in pd.get("dialog_list") or [] if x.get("stage") == "ambient" and x.get("dialog_key")]
        seen = {x["dialog_key"]: int(x["goal_index"]) for x in dialog if x.get("goal_index") is not None}
        if not seen:
            continue
        tid = os.path.basename(path)[:-5]
        name = next((n for n in (pd.get("quest_name"), codes.get(tid)) if n in names), None) \
            or next((n for n in names if n.endswith("-W404-" + tid)), None) \
            or by_hash.get(int(pd.get("quest_name_id") or 0) & 0xFFFFFFFF)
        if name:
            out[name] = seen
    return out


def place(quest, seen, standins, arrows=()):
    """Returns how many lines moved, or 0 when they are already right."""
    goals = quest.get("m_goals") or []
    lines = [(i, e) for i, g in enumerate(goals) for r in P.scene_results(g) for e in r["m_dialog"]["m_dialogEntries"]]
    if not lines or not goals:
        return 0
    arrow_zone = {a[0]: a[1] for a in arrows}
    zone_of = [arrow_zone.get(g.get("m_goalNameID")) or g.get("m_destinationZone") or g.get("m_zoneTag") or "" for g in goals]
    last = len(goals) - 1

    def stand_in(zone, name):
        return next((s for s in (standins.get(zone) or {}).get("StandIns") or [] if name and s["Name"].lower() == name.lower()), None)

    def step_for(k, name):
        k = min(max(k, 0), last)
        if k == last and k > 0:
            return k - 1
        if name and not stand_in(zone_of[k], name) and k > 0 and stand_in(zone_of[k - 1], name):
            return k - 1
        return k

    # A speaker's voice files are numbered in play order (247 of the 249 lines Wizard404 saw on live fall inside): a scene
    # line plays no earlier than the talk step of the speaker's lower-numbered line, no later than that of the next one.
    talks = [(v.group(1), int(v.group(2)), i) for i, g in enumerate(goals)
             for d in (g.get("m_dialogList") or {}).get("m_dialogs") or [] for t in d.get("m_dialogEntries") or []
             for v in [VOICE.search(t.get("m_soundFile") or "")] if v]

    def bound(e):
        v = VOICE.search(e.get("m_soundFile") or "")
        if not v:
            return 0, last
        lo = max((s for sp, n, s in talks if sp == v.group(1) and n < int(v.group(2))), default=0)
        hi = min((s for sp, n, s in talks if sp == v.group(1) and n > int(v.group(2))), default=last)
        return lo, max(lo, hi - 1 if hi == last and last > 0 else hi)

    want, prev, latest = [], None, {}
    for i, e in lines:
        k = seen.get(e.get("m_dialog"))
        if k is not None:
            step = step_for(k, P.standin_of(e))
        else:
            lo, hi = bound(e)
            step = min(max(prev if prev is not None else i, lo), hi)
            # A later line of the same speaker never plays before an earlier one.
            v = VOICE.search(e.get("m_soundFile") or "")
            if v:
                earlier = [s for (sp, n), s in latest.items() if sp == v.group(1) and n < int(v.group(2))]
                step = min(max([step] + earlier), hi)
                latest[(v.group(1), int(v.group(2)))] = step
        prev = step if k is not None or seen else None
        want.append((None, step, zone_of[step], stand_in(zone_of[step], P.standin_of(e))))
    moved = sum(1 for (i, _), w in zip(lines, want) if i != w[1])
    if not moved:
        return 0
    pairs = sorted(zip(lines, want), key=lambda p: p[1][1])
    P.rewrite(goals, [p[0] for p in pairs], [p[1] for p in pairs], standins)
    return moved


def self_check():
    line = lambda k, s=None: {"m_dialog": k, "m_npcStandInList": [s] if s else [], "m_personaName": ""}
    dlg = lambda *es: [{"$type": P.WAIT}, {"$type": P.DIALOG, "m_dialog": {"m_dialogEntries": list(es)}}]
    standins = {"Sea": {"StandIns": [{"Name": "S1", "X": 0, "Y": 0, "Z": 0}]},
                "Chasm": {"StandIns": [{"Name": "S2", "X": 0, "Y": 0, "Z": 0}]}}
    said = lambda q: [[e["m_dialog"] for r in P.scene_results(g) for e in r["m_dialog"]["m_dialogEntries"]] for g in q["m_goals"]]
    # AH-DARK-MAIN-010: all lines on step 0; live saw "a" during step 2 (its stand-in in that step's room), "c" during
    # step 3 whose room lacks its stand-in while step 2's has it; "b" (not seen) goes with "a"; nothing on the last step.
    q = {"m_goals": [{"m_destinationZone": "Trench", "m_completeResults": {"m_results": dlg(line("a", "S1"), line("b"), line("c", "S2"), line("d"))}},
                     {"m_destinationZone": "Chasm"}, {"m_destinationZone": "Sea"}, {"m_destinationZone": "Flotilla"},
                     {"m_destinationZone": "Hall"}]}
    seen = {"a": 2, "c": 2, "d": 4}
    standins["Sea"]["StandIns"].append({"Name": "S2", "X": 0, "Y": 0, "Z": 0})
    assert place(q, seen, standins) == 4
    assert said(q) == [[], [], ["a", "b", "c"], ["d"], []], said(q)
    # Seen during step 1 with its stand-in only in step 0's room: plays at the end of step 0, where it is.
    q = {"m_goals": [{"m_destinationZone": "Chasm", "m_completeResults": {"m_results": dlg(line("x", "S2"))}},
                     {"m_destinationZone": "Flotilla"}, {"m_destinationZone": "Hall"}]}
    assert place(q, {"x": 1}, standins) == 0
    # Say the Magic Words (AR-PreLM-MAIN-002): Fitzhume's scene lines _005 and _006 sat on the Zander and Sybil talks,
    # before his own talk (_003, step 2); _007 already after it; his last line _008 ends the quest.
    v = lambda n: "|x|WorldData|Sound/Dialogue/LM/Librarian_Fitzhume_AR-PreLM_00%d.mp3" % n
    fl = lambda k, n: {"m_dialog": k, "m_npcStandInList": [], "m_personaName": "", "m_soundFile": v(n)}
    talk = lambda n: {"m_dialogs": [{"m_dialogEntries": [{"m_soundFile": v(n)}]}]}
    q = {"m_goals": [{"m_completeResults": {"m_results": dlg(fl("25", 5))}}, {"m_completeResults": {"m_results": dlg(fl("26", 6))}},
                     {"m_dialogList": talk(3)}, {"m_completeResults": {"m_results": dlg(fl("27", 7))}}, {}, {"m_dialogList": talk(8)}]}
    assert place(q, {}, standins) == 2
    assert said(q) == [[], [], ["25", "26"], ["27"], [], []], said(q)


def main():
    self_check()
    server, stand_file, out = sys.argv[1:4]
    qdir = os.path.join(server, "spiraldb-extra", "QuestTemplates")
    standins = json.load(open(stand_file, encoding="utf-8"))
    files = {os.path.basename(p)[15:-5]: p for p in glob.glob(os.path.join(qdir, "questtemplates_*.json"))}
    in_game, arrow_of = M.game_quest_names(), St.arrows()
    os.makedirs(os.path.join(out, "QuestTemplates"), exist_ok=True)
    report, written, total = [], 0, 0
    linked = records(set(files))
    for name in sorted(files):
        if name in in_game:
            continue
        seen = linked.get(name, {})
        quest = json.load(open(files[name], encoding="utf-8-sig"))
        moved = place(quest, seen, standins, arrow_of.get(St.code_hash(name)) or [])
        if not moved:
            continue
        with open(os.path.join(out, "QuestTemplates", os.path.basename(files[name])), "w", encoding="utf-8") as f:
            json.dump(St.type_first(quest), f, indent=2, ensure_ascii=False)
        written += 1
        total += moved
        report.append(f"{name}: {moved} lines moved ({'live step links' if seen else 'voice order'})")
    with open(os.path.join(out, "report.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(report) + "\n")
    print(f"{written} quests, {total} lines moved; {out}\\report.txt")


if __name__ == "__main__":
    main()
