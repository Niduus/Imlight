r"""
Quest voice lines that name the right file in the wrong sound archive (Copyright (C) 2026 Niduus, AGPL like the rest of
Imlight).

The game finds a voice by its whole path, archive included: "|Sound_Dialogue|WorldData|Sound/Dialogue/Monsignor_Del_
Monte_NV-PUERT_025.mp3" stays silent because that file is in Sound_Dialogue_NV. Records from Wizard404 name Novus and
Wallaru voices that way, and older Krokotopia ones as "Sound/1.560_Dialogue/...". A path the game does not have whose
file name (case ignored) it has gets the game's path; with the name in two archives, the one of the same world is kept
if there is one, else the first.

Usage: python fix_voice_paths.py <QuestTemplates folder> <voices.json> [--write <QuestTemplates folder>...]
voices.json: {sound path: bytes} of every file in the game's Sound_Dialogue wads. Without --write it only reports.
"""
import collections, glob, json, os, re, sys


def fixer(game_paths):
    by_name = collections.defaultdict(list)
    for p in sorted(game_paths):
        by_name[p.rsplit("/", 1)[-1].lower()].append(p)
    have = set(game_paths)

    def fix(path):
        if not path or path in have:
            return path
        found = by_name.get(path.rsplit("/", 1)[-1].lower())
        if not found:
            return path
        archive = path.split("|")[1] if path.count("|") > 1 else ""
        return next((p for p in found if archive and p.split("|")[1] == archive), found[0])
    return fix


fix = fixer(["|Sound_Dialogue_NV|WorldData|Sound/Dialogue/Monsignor_Del_Monte_NV-PUERT_025.mp3",
             "|Sound_Dialogue|WorldData|Sound/Dialogue/A_QST_01.mp3", "|Sound_Dialogue_GEN|WorldData|Sound/Dialogue/A_QST_01.mp3"])
assert fix("|Sound_Dialogue|WorldData|Sound/Dialogue/Monsignor_Del_Monte_NV-PUERT_025.mp3").startswith("|Sound_Dialogue_NV|")
assert fix("|Sound_Dialogue|WorldData|Sound/Dialogue/A_QST_01.mp3") == "|Sound_Dialogue|WorldData|Sound/Dialogue/A_QST_01.mp3"
assert fix("Sound/1.560_Dialogue/a_qst_01.mp3").endswith("|WorldData|Sound/Dialogue/A_QST_01.mp3")
assert fix("|X|WorldData|Sound/Dialogue/Nope.mp3") == "|X|WorldData|Sound/Dialogue/Nope.mp3"


def main():
    qdir, voices = sys.argv[1], json.load(open(sys.argv[2]))
    targets = sys.argv[sys.argv.index("--write") + 1:] if "--write" in sys.argv else []
    fix = fixer(voices)
    total, quests = 0, 0
    for f in sorted(glob.glob(os.path.join(qdir, "*.json"))):
        text = open(f, encoding="utf-8").read()
        n = 0

        def sub(m):
            nonlocal n
            new = fix(m.group(2))
            n += new != m.group(2)
            return m.group(1) + json.dumps(new)[1:-1] + '"'
        new_text = re.sub(r'("m_soundFile":\s*")((?:[^"\\]|\\.)*)"', sub, text)
        if not n:
            continue
        total += n; quests += 1
        for folder in targets:
            dest = os.path.join(folder, os.path.basename(f))
            if os.path.exists(dest):
                if os.path.abspath(dest) != os.path.abspath(f) and open(dest, encoding="utf-8").read() != text:
                    print(f"{os.path.basename(f)}: copy in {folder} differs, left as it is"); continue
                open(dest, "w", encoding="utf-8").write(new_text)
    print(f"{total} voice paths set to the game's in {quests} quests")


if __name__ == "__main__":
    main()
