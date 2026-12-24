r"""
Scene lines get the speakers Wizard101 Central shows for them (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The newer worlds' encounter lines came from records that do not say who speaks, so they name nobody and the game shows
nothing ("Buck, Bantam, Bass", LM-TELOS-ENC-001). Central's Quest Dialogue shows each line as a picture of the game's
dialog box, with the speaker's name; wizard404-quests\central\speakers.json holds what those pictures say (quest -> text
line -> speaker, named as the voice files name them). A line that names nobody gets:
  * the name and portrait the other quests' lines of that speaker show (the most used), else the speaker's own name and
    the portrait given in PORTRAITS;
  * a voice: the speaker's files of the quest's area (Bantam_LM-TELOS_053) that no other quest plays, between the last
    one a quest before it in the story plays and the first one a quest after it plays, fitted to the lines by length in
    number order (make_scenes.align). None when that speaker has too few such files.

Usage: python fill_central_speakers.py <QuestTemplates folder> <speakers.json> [--write] [--also <QuestTemplates folder>]
"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402

SHARED = "|_Shared|WorldData|GUI/NpcPortraits/"
# Speakers no other quest line shows, read off Central's pictures.
PORTRAITS = {"Old_One_Automaton": SHARED + "Portrait_Robot_OldOne_A_MOB.dds"}
VOICE = re.compile(r"/([^/]+)_([A-Z]{2}-[A-Za-z]+)_(\d+)\.mp3$")
KEY = re.compile(r"^(WizQst[0-9A-F]+)_(\d{8})$")


def walk(o):
    if isinstance(o, dict):
        if o.get("m_dialog") and "m_soundFile" in o:
            yield o
        for v in o.values():
            yield from walk(v)
    elif isinstance(o, list):
        for v in o:
            yield from walk(v)


def lang_id(quest):
    ids = [int(m.group(1)[6:], 16) for e in walk(quest) if (m := KEY.match(e.get("m_dialog") or ""))]
    return min(ids) if ids else None


def story_order(quests):
    """Quest code -> its place in its area's story: main quests by number; any other quest right after the main quest
    whose text file was made just before its own, among the main quests whose text files rise with their numbers
    (LM-TELOS-MAIN-008's was made after MAIN-013's)."""
    lang = {q["m_questName"]: i for q in quests if (i := lang_id(q)) is not None and "-W404-" not in q["m_questName"]}
    order = {}
    for area in {"-".join(c.split("-")[:2]) for c in lang}:
        mains = sorted((int(m.group(1)), c) for c in lang if c.startswith(area + "-") and (m := re.search(r"-MAIN-(\d+)$", c)))
        ids = [lang[c] for _, c in mains]
        best, prev = [1] * len(ids), [-1] * len(ids)
        for a in range(len(ids)):
            for b in range(a):
                if ids[b] < ids[a] and best[b] + 1 > best[a]:
                    best[a], prev[a] = best[b] + 1, b
        keep, a = set(), max(range(len(ids)), key=lambda x: best[x]) if ids else -1
        while a >= 0:
            keep.add(mains[a][1])
            a = prev[a]
        for num, c in mains:
            order[c] = (num, 0, 0)
        for c, i in lang.items():
            if c.startswith(area + "-") and c not in order:
                earlier = [(lang[m], num) for num, m in mains if m in keep and lang[m] < i]
                order[c] = (max(earlier)[1] if earlier else 0, 1, i)
    return order


def window(before, after):
    """The numbers between the files quests before and after this one play: the bounds most of them agree with, since a
    quest whose text file was made out of story order (LM-TELOS-MAIN-008) puts a few on the wrong side."""
    best = (-1, 0, 10 ** 9)
    for lo in [0] + before:
        for hi in [10 ** 9] + after:
            if hi > lo:
                agree = sum(n <= lo for n in before) + sum(n >= hi for n in after)
                if agree > best[0] or (agree == best[0] and hi - lo < best[2] - best[1]):
                    best = (agree, lo, hi)
    return best[1], best[2]


def main():
    folder, speakers_file = sys.argv[1], sys.argv[2]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    said = {k: v for k, v in json.load(open(speakers_file, encoding="utf-8")).items() if not k.startswith("_")}
    quests = {fn: json.load(open(os.path.join(folder, fn), encoding="utf-8-sig")) for fn in os.listdir(folder) if fn.endswith(".json")}
    texts = M.quest_texts()

    # What the game-named quests show for each speaker, and which of its files they play (by the quest's text file).
    shown = collections.defaultdict(collections.Counter)
    played = collections.defaultdict(list)  # (speaker, area) -> [(place in the story, number)]
    order = story_order(quests.values())
    for q in quests.values():
        if "-W404-" in (q.get("m_questName") or ""):
            continue
        lid = order.get(q.get("m_questName"))
        for e in walk(q):
            if (v := VOICE.search(e.get("m_soundFile") or "")):
                shown[v.group(1)][(e.get("m_nameOverride") or "", e.get("m_picture") or "")] += int(bool(e.get("m_nameOverride")))
                if lid is not None:
                    played[(v.group(1), v.group(2))].append((lid, int(v.group(3))))
    voices = collections.defaultdict(list)  # speaker -> its files (M.voices keys them with the pack's folder, "LM/Bantam")
    for paths in M.voices().values():
        for path in paths:
            if (v := VOICE.search(path)):
                voices[v.group(1)].append(path)

    total = 0
    for fn, q in sorted(quests.items()):
        code = q.get("m_questName") or ""
        if code not in said:
            continue
        area, lid = "-".join(code.split("-")[:2]), order.get(code, (0, 0, 0))
        lines = collections.defaultdict(list)
        for e in walk(q):
            m = KEY.match(e.get("m_dialog") or "")
            if m and m.group(2) in said[code] and not any(e.get(k) for k in ("m_nameOverride", "m_personaName", "m_soundFile")):
                lines[said[code][m.group(2)]].append(e)
        for speaker, entries in lines.items():
            entries.sort(key=lambda e: e["m_dialog"])
            name, picture = next((k for k, n in shown[speaker].most_common() if k[0]), (speaker.replace("_", " "), ""))
            picture = picture or PORTRAITS.get(speaker, "")
            # The speaker's files of this area no other quest plays, between the quests before and after this one.
            uses = played.get((speaker, area), [])
            lo, hi = window([n for i, n in uses if i < lid], [n for i, n in uses if i > lid])
            taken = {n for _, n in uses}
            files = [p for p in sorted(voices.get(speaker, []), key=lambda p: int(VOICE.search(p).group(3))) if (v := VOICE.search(p)) and v.group(2) == area
                     and lo < int(v.group(3)) < hi and int(v.group(3)) not in taken]
            picks = M.fit_voice(files, [texts.get(KEY.match(e["m_dialog"]).group(1), {}).get(KEY.match(e["m_dialog"]).group(2), "") for e in entries]) if len(files) >= len(entries) else []
            for k, e in enumerate(entries):
                e["m_nameOverride"], e["m_picture"] = name, picture
                if picks:
                    e["m_soundFile"] = picks[k]
                total += 1
            print(f"{code} {speaker}: {len(entries)} lines as {name!r}, voices "
                  + (", ".join(p.split("/")[-1][:-4] for p in picks) if picks else f"none ({len(files)} free files)"))
        if write and lines:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(q, f, indent=2, ensure_ascii=False)
    print(f"{total} lines {'given' if write else 'to give'} their speakers")


if __name__ == "__main__":
    main()
