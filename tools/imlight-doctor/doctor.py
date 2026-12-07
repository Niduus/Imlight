r"""
Imlight Doctor (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

A window that runs the quest fixes for problems already met in game, without asking anyone: pick the problems, press
Check to see what each fix would change (it works on a copy of the quests), then Apply to back up, install and restart
the server. Undo puts the last backup back. Scan lists what quests still lack, for the problems no fix settles yet.

Each fix is a script of tools/quest-scenes that fills what quests are missing, for every quest at once. Problems the
server already fixes on its own for every quest (gates and walls after a won fight, doubled NPCs, speaker names in
step-end scenes) need no fix here.

Run: pythonw doctor.py   (or the "Imlight Doctor" shortcut)
"""
import datetime
import glob
import json
import os
import queue
import shutil
import subprocess
import sys
import threading
import time
import tkinter as tk
from tkinter import messagebox, ttk

HERE = os.path.dirname(os.path.abspath(__file__))
TOOLS = os.path.dirname(HERE)
SCENES = os.path.join(TOOLS, "quest-scenes")
ROOT = os.path.dirname(os.path.dirname(TOOLS))  # ImlightManager
SERVER = os.path.join(ROOT, "Server")
SERVER_QUESTS = os.path.join(SERVER, "spiraldb-extra", "QuestTemplates")
REPO_QUESTS = os.path.join(ROOT, "imlight-merge", "data", "spiraldb", "QuestTemplates")
SPEAKERS = os.path.join(TOOLS, "wizard404-quests", "central", "speakers.json")
TELEPORT_CHECK = os.path.join(TOOLS, "teleport-check", "bin", "Release", "net10.0", "TeleportCheck.exe")
WORK = os.path.join(HERE, "work")
CACHE = os.path.join(HERE, "cache")
BACKUPS = os.path.join(HERE, "backups")
REPORTS = os.path.join(HERE, "reports")
PYTHON = sys.executable.replace("pythonw.exe", "python.exe")

sys.path.insert(0, SCENES)
import make_scenes as M  # noqa: E402

# The work copy is laid out like the server's (WORK\spiraldb-extra\QuestTemplates), so fixes that read "the server's
# quests" can be pointed at it.
WORK_DB = os.path.join(WORK, "spiraldb-extra")
WORK_QUESTS = os.path.join(WORK_DB, "QuestTemplates")

# (group, title, what it fixes, how to run it on the work copy, what to copy back afterwards or None)
FIXES = [
    ("Quest book", "Quest pictures missing", "Go to / talk / defeat steps that show a bare \"?\" get their picture.",
     lambda: ["fill_pictures.py", WORK_QUESTS, cached_buttons(), "--write"], None),
    ("Quest book", "Steps in the wrong order", "Steps added from the quest arrows go where the game has them.",
     lambda: ["reorder_steps.py", WORK_QUESTS, "--write"], None),
    ("Quest book", "Talk steps show no portrait", "Talk steps show their person's portrait.",
     lambda: ["fill_portraits.py", SERVER, WORK_DB], None),
    ("Quest book", "No arrow / no place for a step", "Steps with no zone get the zone the game's quest arrow points into.",
     lambda: ["fill_step_zones.py", WORK_QUESTS, "--write"], None),
    ("Quest book", "Next quest never offered", "Named quests with no needs get their Wizard404 copy's (who gives it, after what).",
     lambda: ["fill_requirements.py", WORK_QUESTS, os.path.join(SERVER, "spiraldb-extra", "QuestCodeAliases.json"), "--write"], None),
    ("Steps that won't finish", "Object has no interact", "Use steps name the object they are done at (by tag).",
     lambda: ["fill_use_tags.py", WORK_QUESTS, cached_zones(), "--write"], None),
    ("Steps that won't finish", "Collect steps count nothing", "Collect and use steps name their objects by adjective.",
     lambda: ["fill_use_objects.py", WORK_DB], None),
    ("Steps that won't finish", "Defeat steps count any creature", "Defeat steps name their creature, its name and portrait.",
     lambda: ["fill_creatures.py", SERVER, WORK_DB], None),
    ("Scenes and dialog", "Speaker name missing", "Names the game has no text for (\"Judge Veg Memory\") become one it has.",
     lambda: ["fill_speaker_names.py", WORK_QUESTS, "--write"], None),
    ("Scenes and dialog", "Wrong NPC shows while talking", "Lines name the form of their speaker standing where they're said.",
     lambda: ["fix_speaker_forms.py", SERVER, WORK_DB], None),
    ("Scenes and dialog", "Scenes with no speaker", "Scene lines get the speakers written in speakers.json (from Central).",
     lambda: ["fill_central_speakers.py", WORK_QUESTS, SPEAKERS, "--write"], None),
]

# Fixes left unticked at start: they change many lines by a looser rule, so they are run when picked.
OFF_AT_START = {"Wrong NPC shows while talking"}

# Log lines that are always there and say nothing about the quests.
LOG_NOISE = ("kill switch", "patch", "bot", "failed to load zone wizardcity/wc_streets/wc_triton")

# Colours (dark).
BG, PANEL, CARD, LINE = "#16181d", "#1e2128", "#252932", "#323744"
TEXT, MUTED, ACCENT, ACCENT_HI = "#e6e8ee", "#8b93a7", "#7c6cf2", "#9688ff"
GOOD, WARN, BAD, INFO = "#4ccb8d", "#f2b84b", "#f2626b", "#5fb3f2"
FONT = "Segoe UI"


def cached_buttons():
    """The game's quest button pictures (GUI/QuestButtons/... in _Shared-WorldData.wad), one a line."""
    path = os.path.join(CACHE, "questbuttons.txt")
    if not os.path.exists(path):
        os.makedirs(CACHE, exist_ok=True)
        names = []

        def keep(name):
            if name.startswith("GUI/QuestButtons/"):
                names.append(name)
            return False
        list(M.wad_entries(os.path.join(M.GAME, "_Shared-WorldData.wad"), keep))
        with open(path, "w", encoding="utf-8") as f:
            f.write("\n".join(sorted(names)))
    return path


def cached_zones():
    """Every zone's placed objects (TeleportCheck.exe zone -)."""
    path = os.path.join(CACHE, "allzones.txt")
    if not os.path.exists(path):
        os.makedirs(CACHE, exist_ok=True)
        with open(path, "w", encoding="utf-8") as f:
            subprocess.run([TELEPORT_CHECK, "zone", "-", M.GAME], stdout=f, stderr=subprocess.STDOUT,
                           cwd=os.path.dirname(TELEPORT_CHECK), creationflags=subprocess.CREATE_NO_WINDOW)
    return path


def changed_fields(old, new, path="", out=None):
    """The names of the fields that differ between two quest files."""
    out = set() if out is None else out
    if isinstance(old, dict) and isinstance(new, dict):
        for k in set(old) | set(new):
            if old.get(k) != new.get(k):
                changed_fields(old.get(k), new.get(k), k, out)
    elif isinstance(old, list) and isinstance(new, list) and len(old) == len(new):
        for a, b in zip(old, new):
            if a != b:
                changed_fields(a, b, path, out)
    elif old != new:
        out.add(path)
    return out


def code_of(fn):
    return fn[len("questtemplates_"):-len(".json")]


def quest_titles():
    """Quest code -> its English title, from the server's quests and the game's title tables (cached)."""
    path = os.path.join(CACHE, "titles.json")
    if os.path.exists(path) and os.path.getmtime(path) > time.time() - 86400:
        return json.load(open(path, encoding="utf-8"))
    import re
    texts = {}
    for name, data in M.wad_entries(os.path.join(M.GAME, "Root.wad"), lambda n: re.match(r"Locale/en-US/QuestTitle[^/]*\.lang$", n)):
        table, lines = name.split("/")[-1][:-5], data.decode("utf-16-le", errors="ignore").splitlines()
        for i, line in enumerate(lines):
            if re.fullmatch(r"\d{8}", line.strip()):
                texts[f"{table}_{line.strip()}"] = next((x.strip() for x in lines[i + 1:i + 4] if x.strip()), "")
    titles = {}
    for p in glob.glob(os.path.join(SERVER_QUESTS, "*.json")):
        try:
            title = json.load(open(p, encoding="utf-8-sig")).get("m_questTitle") or ""
        except ValueError:
            continue
        titles[code_of(os.path.basename(p))] = texts.get(title, title)
    os.makedirs(CACHE, exist_ok=True)
    json.dump(titles, open(path, "w", encoding="utf-8"), ensure_ascii=False)
    return titles


def resolve_only(only):
    """The filter's entries as quest codes: a code or its start stays; anything else is looked up as (part of) a quest's
    title ("The More You Hero" -> LM-TELOS-MAIN-009 and its twin)."""
    if not only:
        return [], []
    titles, out, notes = None, [], []
    for o in only:
        if "-" in o and " " not in o:
            out.append(o)
            continue
        titles = titles or quest_titles()
        hits = [c for c, t in titles.items() if o.lower() in t.lower()]
        out += hits
        notes.append(f"'{o}': " + (", ".join(f"{c} ({titles[c]})" for c in hits[:8]) if hits else "no quest has that title"))
    return out, notes


def wanted(code, only):
    return not only or any(code.upper().startswith(o.upper()) for o in only)


def snapshot(folder):
    return {p: (os.path.getsize(p), os.path.getmtime(p)) for p in glob.glob(os.path.join(folder, "*.json"))}


def server_running():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq Imlight.Director.exe", "/NH"], capture_output=True, text=True,
                         creationflags=subprocess.CREATE_NO_WINDOW).stdout
    return "Imlight.Director.exe" in out


class Doctor(tk.Tk):
    def __init__(self):
        super().__init__()
        self.title("Imlight Doctor")
        self.geometry("1180x860")
        self.minsize(980, 620)
        self.configure(bg=BG)
        self.events = queue.Queue()
        self.changes = {}  # quest file -> changed fields, from the last Check
        self.busy = False
        self.style()

        # -- header ----------------------------------------------------------------------------------------------
        head = tk.Frame(self, bg=BG, padx=20, pady=14)
        head.pack(fill="x")
        tk.Label(head, text="✚", bg=BG, fg=ACCENT, font=(FONT, 22, "bold")).pack(side="left")
        titles = tk.Frame(head, bg=BG)
        titles.pack(side="left", padx=10)
        tk.Label(titles, text="Imlight Doctor", bg=BG, fg=TEXT, font=(FONT, 16, "bold")).pack(anchor="w")
        tk.Label(titles, text="Finds and fixes quest problems for every quest at once", bg=BG, fg=MUTED,
                 font=(FONT, 9)).pack(anchor="w")
        self.server_dot = tk.Label(head, text="●", bg=BG, fg=MUTED, font=(FONT, 12))
        self.server_text = tk.Label(head, text="Server …", bg=BG, fg=MUTED, font=(FONT, 10))
        self.server_text.pack(side="right")
        self.server_dot.pack(side="right", padx=(0, 4))

        body = tk.Frame(self, bg=BG, padx=20)
        body.pack(fill="both", expand=True)

        # -- left: the fixes -------------------------------------------------------------------------------------
        left = tk.Frame(body, bg=PANEL, width=470, highlightthickness=1, highlightbackground=LINE)
        left.pack(side="left", fill="y")
        left.pack_propagate(False)
        lhead = tk.Frame(left, bg=PANEL, padx=14, pady=10)
        lhead.pack(fill="x")
        tk.Label(lhead, text="Problems to fix", bg=PANEL, fg=TEXT, font=(FONT, 11, "bold")).pack(side="left")
        for label, value in (("None", False), ("All", True)):
            tk.Button(lhead, text=label, command=lambda v=value: [p.set(v) for p in self.picks], bg=PANEL, fg=ACCENT_HI,
                      activebackground=PANEL, activeforeground=TEXT, relief="flat", bd=0, cursor="hand2",
                      font=(FONT, 9, "underline")).pack(side="right", padx=4)

        opts = tk.Frame(left, bg=PANEL, padx=14, pady=10)
        opts.pack(fill="x", side="bottom")
        tk.Label(opts, text="Only these quests: codes, code starts or quest names, comma separated (empty = all)", bg=PANEL, fg=MUTED,
                 font=(FONT, 8)).pack(anchor="w")
        self.only = tk.StringVar()
        tk.Entry(opts, textvariable=self.only, bg=CARD, fg=TEXT, insertbackground=TEXT, relief="flat",
                 highlightthickness=1, highlightbackground=LINE, highlightcolor=ACCENT,
                 font=("Consolas", 10)).pack(fill="x", pady=(3, 8), ipady=4)
        self.restart = tk.BooleanVar(value=True)
        ttk.Checkbutton(opts, text="Restart the server after Apply / Undo", variable=self.restart,
                        style="Panel.TCheckbutton").pack(anchor="w")

        self.picks, self.badges = [], []
        group = None
        for g, title, about, _, _ in FIXES:
            if g != group:
                group = g
                tk.Label(left, text=g.upper(), bg=PANEL, fg=MUTED, font=(FONT, 8, "bold"), padx=14,
                         pady=2).pack(anchor="w", pady=(6, 0), before=opts)
            var = tk.BooleanVar(value=title not in OFF_AT_START)
            card = tk.Frame(left, bg=CARD, padx=10, pady=4, highlightthickness=1, highlightbackground=LINE)
            card.pack(fill="x", padx=12, pady=2, before=opts)
            ttk.Checkbutton(card, variable=var, style="Card.TCheckbutton").grid(row=0, column=0, rowspan=2, sticky="n")
            tk.Label(card, text=title, bg=CARD, fg=TEXT, font=(FONT, 10, "bold"), anchor="w").grid(row=0, column=1, sticky="w")
            tk.Label(card, text=about, bg=CARD, fg=MUTED, font=(FONT, 8), anchor="w", justify="left",
                     wraplength=380).grid(row=1, column=1, sticky="w")
            badge = tk.Label(card, text="", bg=CARD, fg=MUTED, font=(FONT, 8, "bold"), padx=6)
            badge.grid(row=0, column=2, sticky="ne")
            card.columnconfigure(1, weight=1)
            for w in (card,) + tuple(card.winfo_children()[1:3]):
                w.bind("<Button-1>", lambda _e, v=var: v.set(not v.get()))
            self.picks.append(var)
            self.badges.append(badge)

        # -- right: actions and output ---------------------------------------------------------------------------
        right = tk.Frame(body, bg=BG, padx=16)
        right.pack(side="left", fill="both", expand=True)

        steps = tk.Frame(right, bg=BG)
        steps.pack(fill="x")
        self.buttons = []

        def button(parent, text, command, style="Ghost.TButton", side="left"):
            b = ttk.Button(parent, text=text, command=command, style=style, cursor="hand2")
            b.pack(side=side, padx=(0, 8))
            self.buttons.append(b)
            return b
        button(steps, "①  Check", self.check, "Primary.TButton")
        button(steps, "②  Apply", self.apply, "Primary.TButton")
        button(steps, "↶  Undo last Apply", self.undo)
        button(steps, "🔍  Scan quests", lambda: self.run(self.do_scan))

        tools = tk.Frame(right, bg=BG, pady=8)
        tools.pack(fill="x")
        button(tools, "Restart server", lambda: self.run(self.restart_server), "Small.TButton")
        button(tools, "Server log errors", lambda: self.run(lambda: self.log_errors(time.time() - 3600)), "Small.TButton")
        button(tools, "Edit speakers.json", lambda: os.startfile(SPEAKERS), "Small.TButton")
        button(tools, "Reports folder", lambda: (os.makedirs(REPORTS, exist_ok=True), os.startfile(REPORTS)), "Small.TButton")
        button(tools, "Backups folder", lambda: (os.makedirs(BACKUPS, exist_ok=True), os.startfile(BACKUPS)), "Small.TButton")

        stat = tk.Frame(right, bg=CARD, padx=12, pady=8, highlightthickness=1, highlightbackground=LINE)
        stat.pack(fill="x")
        self.status = tk.Label(stat, text="Pick problems and press Check. Nothing changes until you press Apply.",
                               bg=CARD, fg=TEXT, font=(FONT, 10), anchor="w")
        self.status.pack(fill="x")
        self.progress = ttk.Progressbar(stat, mode="determinate", style="Doctor.Horizontal.TProgressbar")
        self.progress.pack(fill="x", pady=(6, 0))

        outer = tk.Frame(right, bg=PANEL, highlightthickness=1, highlightbackground=LINE)
        outer.pack(fill="both", expand=True, pady=(10, 16))
        self.out = tk.Text(outer, bg=PANEL, fg=TEXT, insertbackground=TEXT, relief="flat", wrap="word",
                           font=("Consolas", 9), padx=12, pady=10, bd=0)
        self.out.pack(fill="both", expand=True)
        for tag, colour, bold in (("head", ACCENT_HI, True), ("good", GOOD, False), ("warn", WARN, False),
                                  ("bad", BAD, True), ("info", INFO, False), ("muted", MUTED, False)):
            self.out.tag_configure(tag, foreground=colour, font=("Consolas", 9, "bold") if bold else None)
        self.say("Welcome. 1. Check runs the picked fixes on a copy of the quests and lists what would change.", "muted")
        self.say("2. Apply backs the quests up, installs the changes and restarts the server. Undo puts them back.", "muted")

        self.after(100, self.pump)
        self.after(200, self.watch_server)

    def style(self):
        s = ttk.Style(self)
        s.theme_use("clam")
        s.configure("TButton", font=(FONT, 10), borderwidth=0, focuscolor="")
        s.configure("Primary.TButton", background=ACCENT, foreground="white", padding=(16, 8), font=(FONT, 10, "bold"))
        s.map("Primary.TButton", background=[("disabled", LINE), ("active", ACCENT_HI)], foreground=[("disabled", MUTED)])
        s.configure("Ghost.TButton", background=CARD, foreground=TEXT, padding=(14, 8))
        s.map("Ghost.TButton", background=[("disabled", PANEL), ("active", LINE)], foreground=[("disabled", MUTED)])
        s.configure("Small.TButton", background=BG, foreground=MUTED, padding=(8, 4), font=(FONT, 9))
        s.map("Small.TButton", background=[("active", CARD)], foreground=[("active", TEXT), ("disabled", LINE)])
        for name, bg in (("Card.TCheckbutton", CARD), ("Panel.TCheckbutton", PANEL)):
            s.configure(name, background=bg, foreground=TEXT, font=(FONT, 9), indicatorbackground=BG,
                        indicatorforeground=ACCENT_HI, focuscolor="")
            s.map(name, background=[("active", bg)], indicatorbackground=[("selected", ACCENT)],
                  indicatorforeground=[("selected", "white")])
        s.configure("Doctor.Horizontal.TProgressbar", troughcolor=PANEL, background=ACCENT, bordercolor=CARD,
                    lightcolor=ACCENT, darkcolor=ACCENT, thickness=6)
        s.configure("Vertical.TScrollbar", troughcolor=PANEL, background=LINE, bordercolor=PANEL, arrowcolor=MUTED,
                    lightcolor=LINE, darkcolor=LINE, gripcount=0)
        s.configure("Doctor.Vertical.TScrollbar", troughcolor=PANEL, background=LINE, bordercolor=PANEL,
                    arrowcolor=MUTED, lightcolor=LINE, darkcolor=LINE)

    # -- plumbing ---------------------------------------------------------------------------------------------------
    def say(self, text, tag=None):
        self.events.put(("say", (text, tag)))

    def set_status(self, text, colour=TEXT):
        self.events.put(("status", (text, colour)))

    def pump(self):
        try:
            while True:
                kind, data = self.events.get_nowait()
                if kind == "say":
                    self.out.insert("end", data[0] + "\n", data[1] or ())
                    self.out.see("end")
                elif kind == "status":
                    self.status.config(text=data[0], fg=data[1])
                elif kind == "progress":
                    self.progress.config(maximum=data[1], value=data[0])
                elif kind == "spin":
                    if data:
                        self.progress.config(mode="indeterminate")
                        self.progress.start(12)
                    else:
                        self.progress.stop()
                        self.progress.config(mode="determinate", value=0)
                elif kind == "badge":
                    i, text, colour = data
                    self.badges[i].config(text=text, fg=colour)
                elif kind == "server":
                    up = data
                    self.server_dot.config(fg=GOOD if up else BAD)
                    self.server_text.config(text="Server running" if up else "Server stopped", fg=TEXT if up else BAD)
                elif kind == "done":
                    self.busy = False
                    self.progress.stop()
                    self.progress.config(mode="determinate")
                    for b in self.buttons:
                        b.state(["!disabled"])
        except queue.Empty:
            pass
        self.after(100, self.pump)

    def watch_server(self):
        threading.Thread(target=lambda: self.events.put(("server", server_running())), daemon=True).start()
        self.after(5000, self.watch_server)

    def run(self, job):
        if self.busy:
            return
        self.busy = True
        for b in self.buttons:
            b.state(["disabled"])

        def work():
            try:
                job()
            except Exception as e:  # shown, never swallowed
                self.say(f"!! {type(e).__name__}: {e}", "bad")
                self.set_status(f"Stopped: {e}", BAD)
            finally:
                self.events.put(("done", ""))
        threading.Thread(target=work, daemon=True).start()

    def report(self, name, text):
        os.makedirs(REPORTS, exist_ok=True)
        path = os.path.join(REPORTS, f"{datetime.datetime.now():%Y-%m-%d_%H-%M-%S}_{name}.txt")
        with open(path, "w", encoding="utf-8") as f:
            f.write(text)
        return path

    def script(self, args):
        result = subprocess.run([PYTHON, os.path.join(SCENES, args[0])] + args[1:], cwd=SCENES, capture_output=True,
                                text=True, encoding="utf-8", errors="replace", creationflags=subprocess.CREATE_NO_WINDOW)
        return result.returncode, (result.stdout + result.stderr).strip()

    # -- check ------------------------------------------------------------------------------------------------------
    def check(self):
        picked = [(i, f) for i, (f, v) in enumerate(zip(FIXES, self.picks)) if v.get()]
        if not picked:
            messagebox.showinfo("Imlight Doctor", "Pick at least one problem to fix.")
            return
        only = [o.strip() for o in self.only.get().split(",") if o.strip()]
        self.out.delete("1.0", "end")
        for b in self.badges:
            b.config(text="")
        self.run(lambda: self.do_check(picked, only))

    def do_check(self, picked, only):
        if only:
            self.set_status("Finding the quests you named…", INFO)
            only, notes = resolve_only(only)
            for note in notes:
                self.say("Quest " + note, "info")
            if not only:
                self.set_status("No quest matches the filter.", BAD)
                return
        self.set_status("Copying the quests…", INFO)
        shutil.rmtree(WORK, ignore_errors=True)
        shutil.copytree(SERVER_QUESTS, WORK_QUESTS)
        log = []
        for n, (i, (_, title, _, args, copy_back)) in enumerate(picked):
            self.events.put(("progress", (n, len(picked))))
            self.set_status(f"Fix {n + 1} of {len(picked)}: {title}…", INFO)
            self.events.put(("badge", (i, "running…", INFO)))
            self.say(f"━━ {title}", "head")
            before = snapshot(WORK_QUESTS)
            code, text = self.script(args())
            if copy_back and os.path.isdir(copy_back):
                for path in glob.glob(os.path.join(copy_back, "*.json")):
                    shutil.copy2(path, os.path.join(WORK_QUESTS, os.path.basename(path)))
                shutil.rmtree(os.path.dirname(copy_back), ignore_errors=True)
            after = snapshot(WORK_QUESTS)
            touched = sum(1 for p, s in after.items() if before.get(p) != s)
            # The summary lines on screen; everything in the report.
            for line in [l for l in text.splitlines() if not l.startswith("  ")][:8]:
                self.say("   " + line, "muted")
            if code:
                self.say(f"   ✖ the fix stopped with an error (exit {code}); see the report", "bad")
                self.events.put(("badge", (i, "error", BAD)))
            else:
                self.events.put(("badge", (i, f"{touched} quests" if touched else "nothing", WARN if touched else GOOD)))
            log.append(f"== {title}\n{text}\n")
        self.events.put(("progress", (1, 1)))

        self.set_status("Comparing with the server's quests…", INFO)
        self.changes = {}
        for path in glob.glob(os.path.join(WORK_QUESTS, "*.json")):
            fn = os.path.basename(path)
            if not wanted(code_of(fn), only):
                continue
            server = os.path.join(SERVER_QUESTS, fn)
            new = json.load(open(path, encoding="utf-8-sig"))
            old = json.load(open(server, encoding="utf-8-sig")) if os.path.exists(server) else {}
            if new != old:
                self.changes[fn] = sorted(changed_fields(old, new))
        self.say(f"\n{len(self.changes)} quests would change" + (f" (only {', '.join(only)})" if only else ""),
                 "warn" if self.changes else "good")
        for fn, fields in sorted(self.changes.items())[:300]:
            self.say(f"   {code_of(fn):28} {', '.join(fields[:6])}")
        if len(self.changes) > 300:
            self.say(f"   … and {len(self.changes) - 300} more (all in the report)", "muted")
        log.append("== Quests that would change\n" + "\n".join(f"{code_of(f)}: {', '.join(v)}" for f, v in sorted(self.changes.items())))
        self.say(f"\nReport: {self.report('check', chr(10).join(log))}", "info")
        if self.changes:
            self.set_status(f"{len(self.changes)} quests would change. Press 2. Apply to install them.", WARN)
        else:
            self.set_status("All good: nothing to change.", GOOD)

    # -- scan -------------------------------------------------------------------------------------------------------
    def do_scan(self):
        self.out.delete("1.0", "end")
        self.set_status("Scanning every quest for what it still lacks…", INFO)
        self.events.put(("spin", True))
        path = os.path.join(REPORTS, f"{datetime.datetime.now():%Y-%m-%d_%H-%M-%S}_scan.md")
        os.makedirs(REPORTS, exist_ok=True)
        code, text = self.script(["audit_quests.py", SERVER, path])
        self.events.put(("spin", False))
        self.say("━━ What the quests still lack (by world)", "head")
        for line in text.splitlines():
            if line.startswith("|") and not line.startswith("|---"):
                cells = [c.strip() for c in line.strip("|").split("|")]
                self.say(f"   {cells[0][:64]:64} {cells[1]:>6}", "head" if cells[0] == "Gap" else None)
            elif line.startswith("#") or line.startswith("Server quest check"):
                self.say(line.lstrip("# "), "info")
        if code:
            self.say(f"✖ the scan stopped with an error (exit {code})", "bad")
            self.say(text[-2000:], "bad")
        self.say(f"\nFull list with examples: {path}", "info")
        self.set_status("Scan done. Gaps no fix covers yet need a new rule.", GOOD if not code else BAD)

    # -- apply / undo -----------------------------------------------------------------------------------------------
    def apply(self):
        if not self.changes:
            messagebox.showinfo("Imlight Doctor", "Press 1. Check first: there is nothing to apply.")
            return
        if not messagebox.askyesno("Imlight Doctor", f"Install the changes to {len(self.changes)} quests?\n"
                                   "The quest files are backed up first; Undo puts them back."):
            return
        self.run(self.do_apply)

    def do_apply(self):
        stamp = f"{datetime.datetime.now():%Y-%m-%d_%H-%M-%S}"
        backup = os.path.join(BACKUPS, stamp)
        os.makedirs(os.path.join(backup, "server"), exist_ok=True)
        os.makedirs(os.path.join(backup, "repo"), exist_ok=True)
        for n, fn in enumerate(self.changes):
            self.events.put(("progress", (n, len(self.changes))))
            for src, side in ((SERVER_QUESTS, "server"), (REPO_QUESTS, "repo")):
                if os.path.exists(os.path.join(src, fn)):
                    shutil.copy2(os.path.join(src, fn), os.path.join(backup, side, fn))
            shutil.copy2(os.path.join(WORK_QUESTS, fn), os.path.join(SERVER_QUESTS, fn))
            if os.path.isdir(REPO_QUESTS):
                shutil.copy2(os.path.join(WORK_QUESTS, fn), os.path.join(REPO_QUESTS, fn))
        self.events.put(("progress", (1, 1)))
        self.say(f"\n✔ Installed {len(self.changes)} quests (backup: {backup}).", "good")
        self.changes = {}
        if self.restart.get():
            self.restart_server()
        self.set_status("Applied. Undo puts the quests back as they were.", GOOD)

    def undo(self):
        backups = sorted(b for b in glob.glob(os.path.join(BACKUPS, "*")) if not b.endswith("-undone"))
        if not backups:
            messagebox.showinfo("Imlight Doctor", "No backup to put back.")
            return
        last = backups[-1]
        if not messagebox.askyesno("Imlight Doctor", f"Put back the quests of the Apply of {os.path.basename(last)}?"):
            return

        def job():
            n = 0
            for side, dest in (("server", SERVER_QUESTS), ("repo", REPO_QUESTS)):
                for path in glob.glob(os.path.join(last, side, "*.json")):
                    shutil.copy2(path, os.path.join(dest, os.path.basename(path)))
                    n += side == "server"
            shutil.move(last, last + "-undone")
            self.say(f"\n↶ Put back {n} quests from {last}.", "good")
            if self.restart.get():
                self.restart_server()
            self.set_status("Undone.", GOOD)
        self.run(job)

    # -- server -----------------------------------------------------------------------------------------------------
    def restart_server(self):
        self.set_status("Restarting the server…", INFO)
        self.events.put(("spin", True))
        self.say("\nStopping the server…", "muted")
        subprocess.run(["taskkill", "/IM", "Imlight.Director.exe", "/F"], capture_output=True,
                       creationflags=subprocess.CREATE_NO_WINDOW)
        time.sleep(3)
        started = time.time()
        subprocess.Popen([os.path.join(SERVER, "Imlight.Director.exe")], cwd=SERVER,
                         creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
        self.say("Starting the server (up to 2 minutes)…", "muted")
        for _ in range(120):
            time.sleep(1)
            if any(t >= started and "Health:" in line for t, line in self.log_lines(started)):
                self.say("✔ The server is up.", "good")
                break
        else:
            self.say("✖ The server did not report in within 2 minutes; check it in ImlightManager.", "bad")
        self.events.put(("spin", False))
        self.events.put(("server", server_running()))
        self.log_errors(started)
        self.set_status("Server restarted.", GOOD)

    def log_lines(self, since):
        logs = sorted(glob.glob(os.path.join(SERVER, "logs", "log*.txt")), key=os.path.getmtime)[-1:]
        for path in logs:
            for line in open(path, encoding="utf-8", errors="replace"):
                try:
                    t = datetime.datetime.strptime(line[:19], "%Y-%m-%d %H:%M:%S").timestamp()
                except ValueError:
                    continue
                if t >= since - 1:
                    yield t, line.rstrip()

    def log_errors(self, since):
        errors = [line for _, line in self.log_lines(since)
                  if ("[ERR]" in line or "[FTL]" in line) and not any(n in line.lower() for n in LOG_NOISE)]
        if errors:
            self.say(f"{len(errors)} error lines in the server log:", "warn")
            for line in errors[:20]:
                self.say("   " + line[:220], "bad")
        else:
            self.say("✔ No new errors in the server log.", "good")


if __name__ == "__main__":
    Doctor().mainloop()
