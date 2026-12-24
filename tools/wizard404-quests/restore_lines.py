r"""
Lines a quest lost from its conversations go back where Wizard404 heard them (Copyright (C) 2026 Niduus, AGPL like the
rest of Imlight).

Wizard404 lists a conversation's lines in the order they play, whoever speaks. convert.py placed lines by speaker, so a
second speaker cutting in was taken out of the talk: The Nothing's four lines between Sybil's in Say the Magic Words
(AR-PreLM-MAIN-002), Ione Virga's between Stallion Quartermane's in its offer, Sybil's between Maulwurf's in The Next
Thing. None of them were in the quest at all.

A record line (one with a voice) that its quest lacks goes back into the conversation it was heard in: right after the
line before it, when the lines before and after it that the quest has are in the same conversation (one list of dialog
entries), in that order. It is a copy of the line before it with the speaker, portrait, words and voice of the record's
line. A missing line not between two lines of one conversation (scene lines the quest never had) is reported and left.

A talk is said when the wizard talks to the step's NPC. The game's own quests (CSR.wad, 2,669 of them) keep each hand-in
talk on its talk step (7,010 lines) and none in the quest's closing dialog, which plays only when the whole quest is done.
Lemuria's records were watched being played and name only a quest's first steps, so convert.py put the hand-in talks of
the steps added later (from the quest arrows) in the closing dialog: talk steps said nothing and ended at a click, and all
the talks came at the end. Each closing line goes to the talk step of its speaker (any form of that NPC), the next one in
play order; a line by someone with no talk step stays in the talk it cuts into; a line before any talk stays.

A step with no game ID (0) takes the one its record gives it, when the quest's steps and the record's are as many and of
the same types in order: Metaphor All's (MB-PreLM-ENC-001) last two steps had none, and the game finds a step's quest
arrow by that ID.

Usage: python restore_lines.py <Server folder> <spiraldb folder> [<spiraldb folder> ...]
Changes the quest files in place (the server's spiraldb-extra and the repo's data/spiraldb) and prints what it restored.
"""
import copy
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "..", "quest-scenes"))
import convert as C  # noqa: E402

KEY = re.compile(r"^WizQst[0-9A-Fa-f]+_\d{8}$")


def voice(path):
    return (path or "").split("/")[-1].lower()


def entry_lists(node, out):
    """Every list of dialog entries in a quest."""
    if isinstance(node, dict):
        for k, v in node.items():
            if k == "m_dialogEntries" and isinstance(v, list):
                out.append(v)
            else:
                entry_lists(v, out)
    elif isinstance(node, list):
        for v in node:
            entry_lists(v, out)
    return out


def restore(quest, dialog, full_path):
    """Puts the record's lost lines back into quest; returns (restored, left) voice names."""
    lists = entry_lists(quest, [])
    where = {}
    for li, entries in enumerate(lists):
        for e in entries:
            where.setdefault(voice(e.get("m_soundFile")), li)
    lines = [d for d in dialog if d.get("sound_file")]
    have = [voice(d["sound_file"]) in where for d in lines]
    restored, left = [], []
    for i, d in enumerate(lines):
        if have[i]:
            continue
        prev = next((j for j in range(i - 1, -1, -1) if have[j]), None)
        nxt = next((j for j in range(i + 1, len(lines)) if have[j]), None)
        li = where.get(voice(lines[prev]["sound_file"])) if prev is not None else None
        entries = lists[li] if li is not None else None
        at = [voice(e.get("m_soundFile")) for e in entries] if entries else []
        if nxt is None or li != where.get(voice(lines[nxt]["sound_file"])) \
                or at.index(voice(lines[prev]["sound_file"])) > at.index(voice(lines[nxt]["sound_file"])):
            left.append(voice(d["sound_file"]))
            continue
        # Right after the line before it (and after lines already put back behind that one).
        k = at.index(voice(lines[i - 1]["sound_file"])) if voice(lines[i - 1]["sound_file"]) in at else at.index(voice(lines[prev]["sound_file"]))
        e = copy.deepcopy(entries[k])
        new = C.dialog_entry(d)
        for f in ("m_personaName", "m_nameOverride", "m_picture", "m_actorTemplateID"):
            if f in e or new.get(f):
                e[f] = new[f]
        e["m_dialog"] = d["dialog_key"] if KEY.match(str(e.get("m_dialog"))) and d.get("dialog_key") else new["m_dialog"]
        e["m_soundFile"] = full_path(d["sound_file"])
        entries.insert(k + 1, e)
        where[voice(d["sound_file"])] = li
        have[i] = True
        restored.append(voice(d["sound_file"]))
    return restored, left


def hand_ins(quest):
    """Moves the closing dialog's talks onto their talk steps; returns how many lines moved."""
    closing = next((d for d in (quest.get("m_dialogList") or {}).get("m_dialogs") or [] if d.get("m_dialogTag") == "Complete"), None)
    talk = [g for g in quest.get("m_goals") or [] if g.get("m_goalType") == "GOAL_TYPE_PERSONA" and g.get("m_personaName")]
    if not closing or not talk:
        return 0
    at, stay, moved = None, [], 0
    for e in closing.get("m_dialogEntries") or []:
        who = e.get("m_personaName")
        if at is None or not C.same_npc(talk[at]["m_personaName"], who):
            nxt = next((i for i in range(0 if at is None else at + 1, len(talk)) if C.same_npc(talk[i]["m_personaName"], who)), None)
            at = nxt if nxt is not None else at
        if at is None:
            stay.append(e)
            continue
        dl = talk[at].get("m_dialogList") or {"$type": C.T.format("ActorDialogList"), "m_dialogs": []}
        talk[at]["m_dialogList"] = dl
        d = next((d for d in dl["m_dialogs"] if d.get("m_dialogTag") == "Completion"), None)
        if d is None:
            d = {"m_dialogTag": "Completion", "m_dialogEntries": []}
            dl["m_dialogs"].append(d)
        d["m_dialogEntries"].append(e)
        moved += 1
    closing["m_dialogEntries"] = stay
    if not stay:
        quest["m_dialogList"]["m_dialogs"].remove(closing)
    return moved


def step_ids(quest, goals):
    """Fills steps' missing game IDs from the record's steps; returns how many."""
    mine = quest.get("m_goals") or []
    if len(mine) != len(goals) or any(m.get("m_goalType") != g.get("goal_type_enum") for m, g in zip(mine, goals)):
        return 0
    n = 0
    for m, g in zip(mine, goals):
        if not m.get("m_goalNameID") and g.get("goal_name_id"):
            m["m_goalNameID"] = int(g["goal_name_id"])
            n += 1
    return n


def self_check():
    e = lambda s, p="A_Persona": {"m_personaName": p, "m_nameOverride": "", "m_dialog": s, "m_picture": "", "m_soundFile": f"x|Sound/Dialogue/{s}.mp3", "m_actorTemplateID": 0}
    quest = {"m_dialogList": {"m_dialogs": [{"m_dialogEntries": [e("a1"), e("a2"), e("a3")]}]},
             "m_goals": [{"m_dialogList": {"m_dialogs": [{"m_dialogEntries": [e("c1")]}]}}]}
    line = lambda s, p="A_Persona": {"sound_file": f"Sound/Dialogue/{s}.mp3", "persona": p, "dialog": s}
    # The Nothing's two lines between Sybil's go back between them, in order; a line between two talks stays out.
    got = restore(quest, [line("a1"), line("n1", "LM-T-NPC09_Persona"), line("n2", "LM-T-NPC09_Persona"), line("a2"), line("a3"), line("z1"), line("c1")],
                  lambda p: "full|" + p)
    assert got == (["n1.mp3", "n2.mp3"], ["z1.mp3"]), got
    assert [x["m_dialog"] for x in quest["m_dialogList"]["m_dialogs"][0]["m_dialogEntries"]] == ["a1", "n1", "n2", "a2", "a3"]
    assert quest["m_dialogList"]["m_dialogs"][0]["m_dialogEntries"][1]["m_personaName"] == "LM-T-NPC09_Persona"
    # Metaphor All: the steps with no ID take the record's; a quest whose steps differ from the record's is left.
    q = {"m_goals": [{"m_goalType": "W", "m_goalNameID": 5}, {"m_goalType": "B", "m_goalNameID": 0}]}
    assert step_ids(q, [{"goal_type_enum": "W", "goal_name_id": 5}, {"goal_type_enum": "B", "goal_name_id": 7}]) == 1
    assert q["m_goals"][1]["m_goalNameID"] == 7
    assert step_ids(q, [{"goal_type_enum": "W", "goal_name_id": 9}]) == 0
    # Sancless Job: the Hierarch's talk goes to her step, the next talk with her to her later step, a cut-in stays with it.
    t = lambda p: {"m_goalType": "GOAL_TYPE_PERSONA", "m_personaName": p}
    q = {"m_dialogList": {"m_dialogs": [{"m_dialogTag": "Complete", "m_dialogEntries": [
        e("x0", "LM-T-NPC07_Persona"), e("h1", "LM-T-NPC03_Persona"), e("n1", "LM-T-NPC09_Persona"), e("h2", "LM-T-NPC03-B_Persona"), e("s1", "LM-T-NPC02_Persona"), e("h3", "LM-T-NPC03_Persona")]}]},
        "m_goals": [t("LM-T-NPC03_Persona"), {"m_goalType": "GOAL_TYPE_BOUNTY"}, t("LM-T-NPC02_Persona"), t("LM-T-NPC03-B_Persona")]}
    assert hand_ins(q) == 5
    said = lambda g: [x["m_dialog"] for x in g["m_dialogList"]["m_dialogs"][0]["m_dialogEntries"]]
    assert said(q["m_goals"][0]) == ["h1", "n1", "h2"] and said(q["m_goals"][2]) == ["s1"] and said(q["m_goals"][3]) == ["h3"]
    assert [x["m_dialog"] for x in q["m_dialogList"]["m_dialogs"][0]["m_dialogEntries"]] == ["x0"]


def main():
    self_check()
    server, folders = sys.argv[1], sys.argv[2:]
    import make_scenes as M
    M.voices()
    by_file = {p.split("|")[-1]: p for p in M.VOICE_PLACES}
    codes = json.load(open(os.path.join(HERE, "codes.json"), encoding="utf-8"))
    records = {}
    for path in glob.glob(os.path.join(HERE, "raw", "*.json")):
        pd = C.quest_of(json.load(open(path, encoding="utf-8")))[0]
        tid = os.path.basename(path)[:-5]
        records[tid] = pd
    seen = [C.text(x.get("persona_id")) or C.text(x.get("persona")) for p in records.values()
            for x in (p.get("goals") or []) + (p.get("dialog_list") or []) if isinstance(x, dict)]
    C.NPCS = C.Npcs(server, seen)
    for folder in folders:
        qdir = os.path.join(folder, "QuestTemplates")
        total = 0
        for tid, pd in sorted(records.items()):
            code = pd.get("quest_name") or codes.get(tid)
            name = next((c for c in (code, f"{(code or 'XX').split('-')[0]}-W404-{tid}")
                         if c and os.path.exists(os.path.join(qdir, f"questtemplates_{c}.json"))), None)
            if not name:
                continue
            path = os.path.join(qdir, f"questtemplates_{name}.json")
            quest = json.load(open(path, encoding="utf-8-sig"))
            C.QUEST_CODE = name
            restored, left = restore(quest, pd.get("dialog_list") or [], lambda p: by_file.get(p, p))
            goals = sorted(pd.get("goals") or [], key=lambda g: g.get("order") or 0)
            ids = step_ids(quest, goals)
            talks = hand_ins(quest)
            if talks:
                print(f"  {name}: {talks} closing lines moved onto their talk steps")
            ids += talks
            if ids - talks:
                print(f"  {name}: {ids - talks} steps given their game IDs")
            if restored or ids:
                with open(path, "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
                total += 1
            if restored:
                print(f"  {name}: {len(restored)} lines put back ({', '.join(restored)})")
            if left:
                print(f"  {name}: {len(left)} lines not between two lines of one talk, left out")
        print(f"{folder}: {total} quests changed")


if __name__ == "__main__":
    main()
