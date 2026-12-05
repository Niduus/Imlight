r"""
Quests rebuilt from a Wizard404 record that had no quest code get their game code back (Copyright (C) 2026 Niduus, AGPL like
the rest of Imlight).

A community record carries only its code's hash (quest_name_id), so convert.py named such a quest after its record
(LM-W404-1308889587). The game names it by its code: Madness Mountain's room names its encounter PL-PreLM-ENC-001, the
server had no quest of that name, and the encounter never started. code_hash("PL-PreLM-ENC-001") is 1308889587's
quest_name_id. Each such quest whose hash is that of exactly one code the game uses (a zone's encounters, the codes in
missing-codes.txt and found-codes.txt) and that no quest has yet is renamed to it: its file, its name, every other quest
and drop table that names it, and codes.json (so convert.py names it so next time).

Usage: python name_by_hash.py <spiraldb folder> [<spiraldb folder> ...] [--zones <zone-encounters.json>]
Changes the folders in place (the server's spiraldb-extra and the repo's data/spiraldb) and prints what it renamed.
"""
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "quest-scenes"))
from story_scenes import code_hash  # noqa: E402


def known_codes(zones_file):
    codes = set()
    if zones_file and os.path.exists(zones_file):
        codes |= {n for names in json.load(open(zones_file, encoding="utf-8-sig")).values() for n in names}
    for name in ("missing-codes.txt", "found-codes.txt"):
        path = os.path.join(HERE, name)
        if os.path.exists(path):
            codes |= {l.strip() for l in open(path, encoding="utf-8") if l.strip() and not l.startswith("#")}
    return codes


def renames(have, codes, name_id_of):
    """{placeholder: code} for each placeholder whose record's hash is that of exactly one free code."""
    by_hash = {}
    for c in codes - have:
        by_hash.setdefault(code_hash(c), set()).add(c)
    out = {}
    for q in sorted(have):
        tid = q.split("-W404-")[1] if "-W404-" in q else None
        hits = by_hash.get((name_id_of(tid) or 0) & 0xFFFFFFFF, set()) if tid else set()
        if len(hits) == 1:
            out[q] = next(iter(hits))
    return out


def name_id(tid):
    try:
        pd = json.load(open(os.path.join(HERE, "raw", f"{tid}.json"), encoding="utf-8"))["data"]["quest"]["parsed_data"]
        return int(pd.get("quest_name_id") or 0)
    except (OSError, ValueError, KeyError, TypeError):
        return 0


def apply(folder, mapping):
    """Renames in one spiraldb folder; returns how many files changed."""
    if not mapping:
        return 0
    pattern = re.compile(r"\b(" + "|".join(re.escape(k) for k in mapping) + r")\b", re.IGNORECASE)
    upper = {k.upper(): v for k, v in mapping.items()}
    changed = 0
    for path in glob.glob(os.path.join(folder, "QuestTemplates", "*.json")) + glob.glob(os.path.join(folder, "DropTables", "*.json")):
        text = open(path, encoding="utf-8-sig").read()
        new = pattern.sub(lambda m: upper[m.group(1).upper()], text)
        base = os.path.basename(path)
        m = re.match(r"(questtemplates_|droptables_)(.+)\.json$", base, re.IGNORECASE)
        target = path
        if m and m.group(2).upper() in upper:
            code = upper[m.group(2).upper()]
            target = os.path.join(os.path.dirname(path), m.group(1) + (code if m.group(1) == "questtemplates_" else code.lower()) + ".json")
        if new != text or target != path:
            with open(target, "w", encoding="utf-8") as f:
                f.write(new)
            if target != path:
                os.remove(path)
            changed += 1
    return changed


FILLED = ("m_dialogList", "m_requirements", "m_clientTags")
DIALOG, WAIT = "ResActorDialog", "ResWait"


def fill(named, twin, to_code):
    """The game-named copy of a quest takes what it lacks from its Wizard404 twin: who gives it (m_dialogList), what it
    needs and its tags, and its level when it has the placeholder 1. The server turns the twin off as a copy, so without
    this no NPC offered Lord of the Ringtails after Mysteries of the Universe. Placeholder names in what is taken become
    their codes. Returns the fields filled."""
    done = []
    for k in FILLED:
        if not named.get(k) and twin.get(k):
            named[k] = json.loads(to_code(json.dumps(twin[k], ensure_ascii=False)))
            done.append(k)
    if named.get("m_questLevel") == 1 and (twin.get("m_questLevel") or 1) > 1:
        named["m_questLevel"] = twin["m_questLevel"]
        done.append("m_questLevel")
    # The scene tools built each step's scene lines on the twin; the named copy, the one played, had none (Wild Lands'
    # The Nothing lines). A step of the same name with no scene of its own takes the twin's, with the wait before each.
    twin_steps = {g.get("m_goalName"): g for g in twin.get("m_goals") or []}
    scenes = 0
    for g in named.get("m_goals") or []:
        mine = (g.get("m_completeResults") or {}).get("m_results") or []
        theirs = ((twin_steps.get(g.get("m_goalName")) or {}).get("m_completeResults") or {}).get("m_results") or []
        if any(DIALOG in r.get("$type", "") for r in mine):
            continue
        take = [r for i, r in enumerate(theirs) if DIALOG in r.get("$type", "")
                or (WAIT in r.get("$type", "") and i + 1 < len(theirs) and DIALOG in theirs[i + 1].get("$type", ""))]
        if take:
            g.setdefault("m_completeResults", {"m_results": []}).setdefault("m_results", []).extend(
                json.loads(to_code(json.dumps(take, ensure_ascii=False))))
            scenes += 1
    if scenes:
        done.append(f"scenes on {scenes} steps")
    return done


def fill_all(folder, raw):
    """Fills every game-named quest in one spiraldb folder from its twin; returns {quest: fields filled}."""
    qdir = os.path.join(folder, "QuestTemplates")
    pairs = {}
    for path in glob.glob(os.path.join(qdir, "questtemplates_*-W404-*.json")):
        twin = os.path.basename(path)[15:-5]
        try:
            code = json.load(open(os.path.join(raw, twin.split("-W404-")[1] + ".json"), encoding="utf-8"))["data"]["quest"]["parsed_data"].get("quest_name")
        except (OSError, ValueError, KeyError, TypeError, AttributeError):
            continue
        if code and "-W404-" not in code and os.path.exists(os.path.join(qdir, f"questtemplates_{code}.json")):
            pairs[twin] = code
    if not pairs:
        return {}
    pattern = re.compile(r"\b(" + "|".join(re.escape(k) for k in pairs) + r")\b")
    to_code = lambda text: pattern.sub(lambda m: pairs[m.group(1)], text)
    out = {}
    for twin, code in sorted(pairs.items()):
        path = os.path.join(qdir, f"questtemplates_{code}.json")
        named = json.load(open(path, encoding="utf-8-sig"))
        done = fill(named, json.load(open(os.path.join(qdir, f"questtemplates_{twin}.json"), encoding="utf-8-sig")), to_code)
        if done:
            with open(path, "w", encoding="utf-8") as f:
                json.dump(named, f, indent=2, ensure_ascii=False)
            out[code] = done
    # A game-named quest that needs a twin (AR-PostLM-MAIN-001 needed LM-W404-1851265287) needs the quest the wizard
    # does: the game-named one.
    for path in glob.glob(os.path.join(qdir, "questtemplates_*.json")):
        if "-W404-" in os.path.basename(path):
            continue
        text = open(path, encoding="utf-8-sig").read()
        new = to_code(text)
        if new != text:
            with open(path, "w", encoding="utf-8") as f:
                f.write(new)
            out.setdefault(os.path.basename(path)[15:-5], []).append("twin names as codes")
    return out


def self_check():
    have = {"LM-W404-77", "LM-W404-78", "PL-OTHER-001"}
    ids = {"77": code_hash("PL-PreLM-ENC-001"), "78": code_hash("PL-OTHER-001")}
    # Named by its hash; a hash of a code a quest already has is left alone.
    assert renames(have, {"PL-PreLM-ENC-001", "PL-OTHER-001"}, ids.get) == {"LM-W404-77": "PL-PreLM-ENC-001"}
    # Lord of the Ringtails: the named copy gets its giver, its need (placeholder names as codes) and level; what it
    # has stays.
    named = {"m_questLevel": 1, "m_dialogList": None, "m_requirements": None, "m_clientTags": ["Own"]}
    twin = {"m_questLevel": 130, "m_dialogList": {"m_dialogs": [1]}, "m_requirements": {"q": "LM-W404-5"}, "m_clientTags": ["X"]}
    assert fill(named, twin, lambda t: t.replace("LM-W404-5", "AR-PreLM-MAIN-004")) == ["m_dialogList", "m_requirements", "m_questLevel"]
    assert named == {"m_questLevel": 130, "m_dialogList": {"m_dialogs": [1]}, "m_requirements": {"q": "AR-PreLM-MAIN-004"}, "m_clientTags": ["Own"]}
    # Wild Lands: the twin's step scene (with its wait) goes to the step of that name; a step with a scene keeps its own.
    w, d = {"$type": "x.ResWait"}, {"$type": "x.ResActorDialog", "k": 1}
    named = {"m_goals": [{"m_goalName": "Goal 1", "m_completeResults": {"m_results": [{"$type": "x.ResDropTable"}]}},
                         {"m_goalName": "Goal 2", "m_completeResults": {"m_results": [w, {"$type": "x.ResActorDialog", "k": 2}]}}]}
    twin = {"m_goals": [{"m_goalName": "Goal 1", "m_completeResults": {"m_results": [{"$type": "x.ResDropTable"}, w, d]}},
                        {"m_goalName": "Goal 2", "m_completeResults": {"m_results": [w, d]}}]}
    assert fill(named, twin, lambda t: t) == ["scenes on 1 steps"]
    assert named["m_goals"][0]["m_completeResults"]["m_results"] == [{"$type": "x.ResDropTable"}, w, d]
    assert named["m_goals"][1]["m_completeResults"]["m_results"][1]["k"] == 2


def main():
    self_check()
    args = sys.argv[1:]
    zones = None
    if "--zones" in args:
        i = args.index("--zones")
        zones = args[i + 1]
        del args[i:i + 2]
    have = set()
    for folder in args:
        have |= {os.path.basename(p)[15:-5] for p in glob.glob(os.path.join(folder, "QuestTemplates", "questtemplates_*.json"))}
    mapping = renames(have, known_codes(zones), name_id)
    for old, new in mapping.items():
        print(f"{old} -> {new}")
    for folder in args:
        print(f"{folder}: {apply(folder, mapping)} files changed")
        filled = fill_all(folder, os.path.join(HERE, "raw"))
        for code, fields in filled.items():
            print(f"  {code}: {', '.join(fields)} from its Wizard404 twin")
        print(f"{folder}: {len(filled)} game-named quests filled from their twins")
    codes_file = os.path.join(HERE, "codes.json")
    codes = json.load(open(codes_file, encoding="utf-8")) if os.path.exists(codes_file) else {}
    codes.update({old.split("-W404-")[1]: new for old, new in mapping.items()})
    with open(codes_file, "w", encoding="utf-8") as f:
        json.dump(codes, f, indent=1, ensure_ascii=False)


if __name__ == "__main__":
    main()
