#!/usr/bin/env python3
# Imlight
# Copyright (C) 2026 Niduus
#
# This program is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General
# Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option)
# any later version.
"""Builds data/imlight/QuestStepRenames.json from the history of data/spiraldb/QuestTemplates.

A wizard's saved quest keeps the names of its steps. When a quest file is replaced and its steps get new names, a
wizard who was partway through still holds the old names, and the server can't find their step. This tool walks
every commit that changed a quest file and writes, per quest, which old step name is now which new one.

A quest whose steps kept their number and kind is matched step by step, in order. A quest whose steps changed shape
(more or fewer steps, or another kind of step) can't be matched safely and is listed under "restart": the server
starts it again from its first step.

Run from the repository root: python3 tools/quest-step-renames/make_table.py
"""
import json
import os
import re
import subprocess

DIR = "data/spiraldb/QuestTemplates"
OUT = "data/imlight/QuestStepRenames.json"


def git(*args):
    return subprocess.run(["git", *args], capture_output=True, text=True, check=True).stdout


def load(rev, path):
    r = subprocess.run(["git", "show", f"{rev}:{path}"], capture_output=True, text=True)
    if r.returncode:
        return None
    try:
        return json.loads(r.stdout)
    except ValueError:
        return None


def ordered_goals(quest):
    goals = [g for g in (quest.get("m_goals") or []) if isinstance(g, dict) and g.get("m_goalName")]
    if goals and all(re.match(r"^\d+_", g["m_goalName"]) for g in goals):
        goals.sort(key=lambda g: int(g["m_goalName"].split("_", 1)[0]))
    return goals


def main():
    commits = git("log", "--reverse", "--format=%H", "HEAD", "--", DIR).split()
    renames = {}   # quest -> {old: new}
    restart = set()
    for commit in commits:
        changed = git("diff", "--name-status", "--no-renames", f"{commit}^", commit, "--", DIR).splitlines() \
            if git("rev-list", "--parents", "-n", "1", commit).split()[1:] else []
        for line in changed:
            status, path = line.split("\t", 1)
            if status != "M":
                continue
            old, new = load(f"{commit}^", path), load(commit, path)
            if not isinstance(old, dict) or not isinstance(new, dict):
                continue
            quest = new.get("m_questName") or old.get("m_questName")
            if not quest:
                continue
            old_goals, new_goals = ordered_goals(old), ordered_goals(new)
            new_names = {g["m_goalName"] for g in new_goals}
            gone = [g["m_goalName"] for g in old_goals if g["m_goalName"] not in new_names]
            if not gone:
                continue
            same_shape = len(old_goals) == len(new_goals) and all(
                a.get("$type") == b.get("$type") for a, b in zip(old_goals, new_goals))
            if not same_shape:
                restart.add(quest)
                continue
            step = {a["m_goalName"]: b["m_goalName"] for a, b in zip(old_goals, new_goals)
                    if a["m_goalName"] != b["m_goalName"]}
            # A name renamed before is renamed on again, so a wizard from any earlier version lands on today's name.
            table = renames.setdefault(quest, {})
            for key, value in list(table.items()):
                table[key] = step.get(value, value)
            for key, value in step.items():
                table.setdefault(key, value)
            for key in [k for k, v in table.items() if k == v]:
                del table[key]

    for quest in restart:
        renames.pop(quest, None)
    # A quest whose file is gone (a Wizard404 copy now under its game code) is swapped by QuestCodeAliases instead.
    def exists(quest):
        return os.path.exists(f"{DIR}/questtemplates_{quest}.json")
    renames = {q: v for q, v in renames.items() if exists(q)}
    restart = {q for q in restart if exists(q)}
    out = {
        "_about": "Old quest step names and the names they have now, so a wizard partway through a quest whose file "
                  "changed carries on from the same step. Made by tools/quest-step-renames/make_table.py.",
        "renames": {q: renames[q] for q in sorted(renames) if renames[q]},
        "restart": sorted(restart),
    }
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump(out, f, indent=1, ensure_ascii=False)
        f.write("\n")
    print(f"{len(out['renames'])} quests renamed step by step, {len(out['restart'])} start again; wrote {OUT}")


if __name__ == "__main__":
    main()
