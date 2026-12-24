r"""
Scene lines name their speaker with a name the game has (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The game shows the name over a line only from its own text tables; the server swaps each written name for the key of
the game's text that says it (QuestTextKeys). The rebuilt quests name many speakers the way their voice files do, with
words the game never shows: "Monquistan Laborer C", "Judge Veg Memory", "Dasein Mysterious Voice". No text says that,
so the name went out as written and the dialog box showed none. Such a name becomes the longest run of its words that
a name table says ("Monquistan Laborer", "Judge Veg", "Mysterious Voice"); on a tie, the later one ("Dasein Ned" is
Dasein as Ned, who is pictured). A name with no such run is left and listed.

Usage: python fill_speaker_names.py <QuestTemplates folder> [--write] [--also <QuestTemplates folder>]
"""
import collections
import json
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_scenes as M  # noqa: E402

NAME_TABLES = ("NPCs", "WC-NPCs", "WCNameplates", "WizardMobs", "WizardNPC", "WizardGameObjects")
KEY = re.compile(r"^[A-Za-z0-9\-]+_[A-Za-z0-9]+$")


def plain(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower())


def walk(o):
    if isinstance(o, dict):
        if "m_nameOverride" in o and "m_dialog" in o:
            yield o
        for v in o.values():
            yield from walk(v)
    elif isinstance(o, list):
        for v in o:
            yield from walk(v)


def game_texts():
    """(every text of the game, plain) and {plain name: the name as a name table writes it}."""
    every, names = set(), {}
    for n, d in M.wad_entries(os.path.join(M.GAME, "Root.wad"), lambda n: re.match(r"Locale/en-US/[^/]+\.lang$", n)):
        table = n.split("/")[-1][:-5]
        for line in d.decode("utf-16-le", errors="ignore").splitlines():
            line = line.strip()
            if line and not re.fullmatch(r"\d{8}", line):
                every.add(plain(line))
                if table in NAME_TABLES and len(line) <= 48:
                    names.setdefault(plain(line), line)
    return every, names


def better_name(name, names):
    words = name.split()
    best = None
    for size in range(len(words) - 1, 0, -1):
        for start in range(len(words) - size, -1, -1):  # the later run first
            run = names.get(plain(" ".join(words[start:start + size])))
            if run:
                return run
    return best


def main():
    folder = sys.argv[1]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    every, names = game_texts()
    fixed, left = collections.Counter(), collections.Counter()
    for fn in sorted(os.listdir(folder)):
        if not fn.endswith(".json"):
            continue
        quest = json.load(open(os.path.join(folder, fn), encoding="utf-8-sig"))
        changed = False
        for e in walk(quest):
            name = (e.get("m_nameOverride") or "").strip()
            if not name or KEY.match(name) or name.startswith("NPCFormats_") or plain(name) in every:
                continue
            new = better_name(name, names)
            if new:
                e["m_nameOverride"] = new
                fixed[f"{name} -> {new}"] += 1
                changed = True
            else:
                left[name] += 1
        if changed and write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, fn)) else []):
                with open(os.path.join(d, fn), "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
    print(f"{sum(fixed.values())} lines {'given' if write else 'to give'} a name the game has; "
          f"{sum(left.values())} lines keep a name it lacks")
    for k, n in fixed.most_common():
        print(f"  {n:4} {k}")
    for k, n in left.most_common():
        print(f"  {n:4} left: {k}")


if __name__ == "__main__":
    main()
