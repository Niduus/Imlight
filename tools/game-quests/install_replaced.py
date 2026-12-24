r"""
Puts the game's own versions of quests on the server, by world (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

The quests the server has under the game's codes were rebuilt from Wizard404 and later patched from the game's quest
files (CSR.wad), keeping Wizard404's step names and order. This replaces them whole with what `GameQuests missing
--replace --only .` wrote from CSR.wad. Rewards: a quest's own reward table stays when the server has one (Wizard404's
can list items); a missing one is added. Saved progress needs nothing: the server's quest safety adds steps a quest
gained and moves on a quest left with nothing to do (a quest under way may start again from its first step).

Usage: python install_replaced.py <missing folder> <Server folder> <repo spiraldb folder> <world prefix> [...] [--write]
"""
import os
import shutil
import sys


def main():
    src, server, repo = sys.argv[1:4]
    worlds = {w.upper() for w in sys.argv[4:] if not w.startswith("--")}
    write = "--write" in sys.argv
    qt_src, dt_src = os.path.join(src, "QuestTemplates"), os.path.join(src, "DropTables")
    qt_srv, dt_srv = os.path.join(server, "spiraldb-extra", "QuestTemplates"), os.path.join(server, "spiraldb-extra", "DropTables")
    qt_repo = os.path.join(repo, "QuestTemplates")
    done, tables = [], 0
    for f in sorted(os.listdir(qt_src)):
        code = f[len("questtemplates_"):-len(".json")]
        if code.split("-")[0].upper() not in worlds or not os.path.exists(os.path.join(qt_srv, f)):
            continue
        done.append(code)
        table = f"droptables_{code.lower()}.json"
        new_table = not os.path.exists(os.path.join(dt_srv, table)) and os.path.exists(os.path.join(dt_src, table))
        tables += new_table
        if write:
            shutil.copyfile(os.path.join(qt_src, f), os.path.join(qt_srv, f))
            if os.path.exists(os.path.join(qt_repo, f)):
                shutil.copyfile(os.path.join(qt_src, f), os.path.join(qt_repo, f))
            if new_table:
                shutil.copyfile(os.path.join(dt_src, table), os.path.join(dt_srv, table))
    by = {}
    for c in done:
        by[c.split("-")[0]] = by.get(c.split("-")[0], 0) + 1
    print(f"{len(done)} quests {'replaced' if write else 'to replace'} ({by}); {tables} reward tables added")


if __name__ == "__main__":
    main()
