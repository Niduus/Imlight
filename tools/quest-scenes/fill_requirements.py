r"""
Quests that need nothing get what their Wizard404 copy needs (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

A quest rebuilt under the game's own code (AR-PreNV-MAIN-001) and its Wizard404 copy (NV-W404-81257790, paired in
spiraldb-extra\QuestCodeAliases.json) come from the same record, but some of the named ones lost the quest's needs
(m_requirements): AR-PreNV-MAIN-001 needed nothing, so the giver's other copy that the quest before it ends at
(Maulwurf in the Arcanum, after "The Next Thing") did not count as its giver and offered nothing. A named quest with no
needs gets its copy's, with the copy codes in them put back to the game's codes.

Usage: python fill_requirements.py <QuestTemplates folder> <QuestCodeAliases.json> [--write] [--also <QuestTemplates folder>]
"""
import json
import os
import sys


def main():
    folder, aliases_file = sys.argv[1], sys.argv[2]
    write = "--write" in sys.argv
    also = sys.argv[sys.argv.index("--also") + 1] if "--also" in sys.argv else None
    aliases = json.load(open(aliases_file, encoding="utf-8-sig"))
    to_game = {}
    for game, copies in aliases.items():
        for c in [copies] if isinstance(copies, str) else copies or []:
            to_game[c] = game

    def load(code):
        path = os.path.join(folder, f"questtemplates_{code}.json")
        return (path, json.load(open(path, encoding="utf-8-sig"))) if os.path.exists(path) else (path, None)

    given = []
    for game, copies in sorted(aliases.items()):
        copy = copies if isinstance(copies, str) else (copies[0] if copies else None)
        path, quest = load(game)
        _, twin = load(copy) if copy else (None, None)
        if not quest or not twin:
            continue
        if (quest.get("m_requirements") or {}).get("m_requirements") or not (twin.get("m_requirements") or {}).get("m_requirements"):
            continue
        text = json.dumps(twin["m_requirements"])
        for c, g in to_game.items():
            text = text.replace(f'"{c}"', f'"{g}"')
        quest["m_requirements"] = json.loads(text)
        given.append(game)
        if write:
            for d in [folder] + ([also] if also and os.path.exists(os.path.join(also, os.path.basename(path))) else []):
                with open(os.path.join(d, os.path.basename(path)), "w", encoding="utf-8") as f:
                    json.dump(quest, f, indent=2, ensure_ascii=False)
    print(f"{len(given)} quests {'given' if write else 'to give'} their Wizard404 copy's needs")
    for g in given:
        print("  " + g)


if __name__ == "__main__":
    main()
