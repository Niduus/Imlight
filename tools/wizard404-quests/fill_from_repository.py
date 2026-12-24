r"""
Imlight
Copyright (C) 2026 Niduus

Fill our quests in with The Repository wiki's data (scrape_repository.py): every step in the wiki's order and every
dialog line where the wiki says it is spoken. Only quests the game's own quest files (CSR.wad) lack are touched; those
come from the game itself.

Per quest:
* Steps: our steps are lined up with the wiki's (same kind of step, same NPC / creature / place / thing). A step we
  have stays exactly as it is (its name too, so players part way through keep their progress). A wiki step we lack is
  built where the wiki has it: a talk step with the NPC of that name (the one in the quest's own area), a defeat step
  with the creature of that name the zones spawn, a go-to step with the zone of that name, a use step with the thing's
  name. Steps then run one after another in the wiki's order.
* Dialog: each wiki section goes where its situation says. "Talking to X" is the next talk step with X; "After ...",
  "Upon ...", "Entering ..." is the step that sentence describes; the first section is the offer (Prep, whose first
  speaker is the giver) and its last line the reminder (Underway). A line uses the game's own string key when the
  quest's string table (its WizQst id) has that text, and the game's portrait and sound file when any quest has them.
  A place the wiki gives no lines for keeps what it had.

It writes to out\repository\filled\ and a report; --install copies the files into the server's two quest folders
(Server\spiraldb-extra and data\spiraldb), after a backup. Restart the server after installing.

Usage (from this folder):
  python fill_from_repository.py [--only DM-GRAVE-MAIN-008,AR-PreWL-MAIN-001] [--install]
Needs: out\repository\quests.json (scrape_repository.py), out\repository\zones.json
(tools\teleport-check: TeleportCheck worlddump .wad <that file>), the game folder (--game) and the server (--server).
"""
import argparse
import collections
import csv
import glob
import json
import math
import os
import re
import shutil
import struct
import sys
import time
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import convert  # noqa: E402  (beside this file: the Wizard404 converter's NPC lookup and dialog entries)

REPO = os.path.join(HERE, "out", "repository")
MERGE_QUESTS = os.path.join(HERE, "..", "..", "data", "spiraldb", "QuestTemplates")
T = convert.T


def log(msg):
    print(f"[{time.strftime('%H:%M:%S')}] {msg}", flush=True)


def norm(s):
    return re.sub(r"[^a-z0-9]", "", (s or "").lower().replace("&", "and"))


def ki_hash(s):
    """The game's hash of a step name (Imcodec StringHash.Compute): the step's m_goalNameID. C# int maths."""
    if not s:
        return 0
    def i32(x):
        x &= 0xFFFFFFFF
        return x - (1 << 32) if x & 0x80000000 else x
    r, s1, s2 = 0, 0, 32
    for ch in s:
        cb = (ord(ch) & 0xFF) - 32
        r = i32(r ^ i32(cb << (s1 & 31)))
        if s1 > 24:
            r = i32(r ^ (cb >> (s2 & 31)))
            if s1 >= 27:
                s1 -= 32
                s2 += 32
        s1 += 5
        s2 -= 5
    return (-r if r < 0 else r) & 0xFFFFFFFF


assert ki_hash("Hello, world!") == 804074800 and ki_hash("Lorem ipsum dolor sit amet") == 249896619


def stem(zone):
    """A zone path's own name: 'WL_Z08_I01_SolidGoldLounge' -> 'SolidGoldLounge'."""
    return re.sub(r"^.*?_Z\d+(?:_?I\d+)?_", "", zone.split("/")[-1])


assert stem("Wallaru/WL_Z08_I01_SolidGoldLounge") == "SolidGoldLounge" and stem("DM_Z04I06_BogOfCups") == "BogOfCups"


def words(s):
    return {w for w in re.findall(r"[a-z0-9']+", (s or "").lower()) if len(w) > 2} - {"the", "and", "with", "from", "after", "into", "that", "your"}


# ---- game files ----

def wad_files(path, wanted):
    """{name: bytes} of the entries of a KIWAD archive that wanted(name) picks."""
    out = {}
    with open(path, "rb") as f:
        if f.read(5) != b"KIWAD":
            return out
        ver, count = struct.unpack("<II", f.read(8))
        if ver >= 2:
            f.read(1)
        entries = []
        for _ in range(count):
            off, size, zsize, comp, _crc, nlen = struct.unpack("<IIIBII", f.read(21))
            entries.append((f.read(nlen).rstrip(b"\0").decode("latin1"), off, size, zsize, comp))
        for name, off, size, zsize, comp in entries:
            if wanted(name):
                f.seek(off)
                data = f.read(zsize if comp else size)
                out[name] = zlib.decompress(data) if comp else data
    return out


def wad_names(path):
    """The entry names of a KIWAD archive."""
    names = []
    with open(path, "rb") as f:
        if f.read(5) != b"KIWAD":
            return names
        ver, count = struct.unpack("<II", f.read(8))
        if ver >= 2:
            f.read(1)
        for _ in range(count):
            nlen = struct.unpack("<IIIBII", f.read(21))[-1]
            names.append(f.read(nlen).rstrip(b"\0").decode("latin1"))
    return names


def lang_table(data):
    """{'<Table>_<id>': text} from a .lang file: a '1:<Table>' header, then id, note, text lines."""
    t = data.decode("utf-16-le") if data[:2] == b"\xff\xfe" else data.decode("utf-8-sig")
    rows = t.replace("\r\n", "\n").split("\n")
    table = rows[0].split(":", 1)[-1].strip() if rows else ""
    out, i = {}, 1
    while i + 2 < len(rows) + 1 and i < len(rows):
        key = rows[i].strip()
        if re.fullmatch(r"\d+", key) and i + 2 < len(rows):
            out[f"{table}_{key}"] = rows[i + 2]
            i += 3
        else:
            i += 1
    return out


class Strings:
    """The game's English strings: zone names, step titles, and each quest's own table (read when first asked)."""

    def __init__(self, game):
        self.root = os.path.join(game, "Root.wad")
        log("Reading the game's English strings ...")
        files = wad_files(self.root, lambda n: n.startswith("Locale/en-US/") and (
            n.endswith(("/WizardZone.lang", "/ZoneLocName.lang", "/WizardQuestGoals.lang")) or "/WizQst" in n))
        self.tables = {}
        for name, data in files.items():
            try:
                self.tables[os.path.basename(name)[:-5]] = lang_table(data)
            except UnicodeDecodeError:
                pass
        self.all = {}
        for t in self.tables.values():
            self.all.update(t)
        self.goal_title = {}
        for k, v in self.tables.get("WizardQuestGoals", {}).items():
            self.goal_title.setdefault(norm(v), k)
        log(f"  {len(self.tables)} string tables")

    def quest_key(self, table, text):
        """The key of the line with this text in the quest's own tables (the wiki's id field: 'WizQst1A0049', sometimes
        several, or with the quest code), or ''."""
        t = {}
        for name in re.findall(r"WizQst[0-9A-Fa-f]+", table or ""):
            t.update(self.tables.get(name) or {})
        n = norm(text)
        if not n:
            return ""
        for k, v in t.items():
            if norm(v) == n:
                return k
        for k, v in t.items():  # the wiki sometimes trims a line or the game adds a stage direction
            nv = norm(v)
            if len(n) > 25 and (n in nv or nv in n) and len(nv) > 20:
                return k
        return ""


def csr_quests(game):
    path = os.path.join(game, "CSR.wad")
    names = set()
    if not os.path.exists(path):
        log(f"  no {path}: every matched quest counts as rebuilt")
        return names
    for name, data in wad_files(path, lambda n: n.startswith("QuestData/") and n.endswith(".xml")).items():
        m = re.search(rb"<m_questName>([^<]*)</m_questName>", data)
        if m:
            names.add(m.group(1).decode("utf-8", "replace"))
    return names


class World:
    """Zones (zones.json), names of NPCs and creatures (ids.csv), and the portraits and sound files quests use."""

    def __init__(self, server, strings, game=""):
        zones = json.load(open(os.path.join(REPO, "zones.json"), encoding="utf-8"))
        self.zones = [z for z in zones if z.get("Zone")]
        self.zone_name = {}
        for z in self.zones:
            self.zone_name[z["Zone"]] = strings.all.get(z["NameKey"], "") or z["Zone"].split("/")[-1]
        self.by_zone_name = collections.defaultdict(list)
        for zone, name in self.zone_name.items():
            self.by_zone_name[norm(name)].append(zone)
            self.by_zone_name[norm(stem(zone))].append(zone)
        self.placed = collections.defaultdict(set)  # template -> zones it stands in
        self.spawned = collections.defaultdict(set)  # creature template -> zones that spawn it
        for z in self.zones:
            for o in z["Objects"]:
                self.placed[o["Template"]].add(z["Zone"])
            for s in z["Spawners"]:
                for c in s["Creatures"]:
                    self.spawned[c].add(z["Zone"])
        self.creatures = collections.defaultdict(list)  # name -> [(template, object name)]
        self.npc_template = {}
        self.npc_name = {}  # NPC object -> its display name: copies of one character share it
        with open(os.path.join(server, "id-lookup", "ids.csv"), encoding="utf-8", newline="") as fh:
            for row in csv.DictReader(fh):
                obj = os.path.splitext(os.path.basename(row.get("Path") or ""))[0]
                if row.get("Kind") == "Creature" and row.get("Name"):
                    self.creatures[norm(row["Name"])].append((int(row["Id"]), obj))
                elif row.get("Kind") == "Npc" and obj:
                    self.npc_template[obj] = int(row["Id"])
                    self.npc_name[obj] = row.get("Name") or ""
        self.pictures, self.sounds = {}, {}
        self.zone_objects = {z["Zone"]: z["Objects"] for z in self.zones}
        self.start_at = {z["Zone"]: (z.get("SpotAt") or {}).get("Start") for z in self.zones}
        self.volume_at = {(z["Zone"], v): at for z in self.zones for v, at in (z.get("VolumeAt") or {}).items()}
        self.voice = {}  # Wizard404's line string key and text -> the voice file the game plays for it
        self.inferred = {}  # id(wiki line) -> voice file worked out from the speaker's numbering (infer_voices)
        for f in glob.glob(os.path.join(server, "spiraldb-*", "QuestTemplates", "*.json")):
            try:
                text = open(f, encoding="utf-8").read()
            except OSError:
                continue
            for p in re.findall(r'"m_picture"\s*:\s*"([^"]+)"', text):
                self.pictures.setdefault(norm(os.path.splitext(p.split("/")[-1])[0]), p)
            for p in re.findall(r'"m_soundFile"\s*:\s*"([^"]+)"', text):
                self.sounds.setdefault(norm(os.path.splitext(p.split("/")[-1])[0]), p)
        for f in glob.glob(os.path.join(HERE, "raw", "*.json")):
            try:
                text = open(f, encoding="utf-8").read()
            except OSError:
                continue
            for p in re.findall(r'"picture"\s*:\s*"([^"]+)"', text):
                self.pictures.setdefault(norm(os.path.splitext(p.split("/")[-1])[0]), p)
            for p in re.findall(r'"sound_file"\s*:\s*"([^"]+)"', text):
                self.sounds.setdefault(norm(os.path.splitext(p.split("/")[-1])[0]), p)
            for m in re.finditer(r'"dialog"\s*:\s*"((?:[^"\\]|\\.)*)",\s*"dialog_key"\s*:\s*"([^"]*)"[^{}]*?"sound_file"\s*:\s*"([^"]+)"', text):
                voice = os.path.splitext(m.group(3).split("/")[-1])[0]
                for k in (m.group(2), norm(json.loads('"' + m.group(1) + '"'))):
                    if k:
                        self.voice.setdefault(k, voice)
        # Every voice line the game ships: Sound_Dialogue_DM-WorldData.wad holds Sound/Dialogue/X.mp3, which quests
        # call '|Sound_Dialogue_DM|WorldData|Sound/Dialogue/X.mp3'. These win over the copies other quests use.
        for wad in glob.glob(os.path.join(game, "Sound_Dialogue*-WorldData.wad")):
            area = os.path.basename(wad)[:-len("-WorldData.wad")]
            for name in wad_names(wad):
                self.sounds[norm(os.path.splitext(name.split("/")[-1])[0])] = f"|{area}|WorldData|{name}"
        self.mentions = collections.defaultdict(lambda: {"zones": set(), "volumes": [], "objects": [], "goals": []})
        for z in self.zones:
            for v in z["Volumes"]:
                for code in re.findall(r"([A-Za-z]{2,3}-[A-Za-z0-9]+-[A-Za-z]+-\d+[A-Za-z]?)", v):
                    self.mentions[code]["zones"].add(z["Zone"])
                    self.mentions[code]["volumes"].append((z["Zone"], v))
            for o in z["Objects"]:
                for code in re.findall(r"([A-Za-z]{2,3}-[A-Za-z0-9]+-[A-Za-z]+-\d+[A-Za-z]?)", o["Tag"]):
                    self.mentions[code]["zones"].add(z["Zone"])
                    self.mentions[code]["objects"].append((z["Zone"], o["Tag"]))
                for n in o["Needs"]:
                    self.mention_goal(n, z["Zone"])
            for t in z["Triggers"]:
                for n in t["Needs"]:
                    self.mention_goal(n, z["Zone"])
        log(f"  {len(self.zones)} zones, {len(self.creatures)} creature names, "
            f"{len(self.pictures)} portraits and {len(self.sounds)} sound files known")

    def mention_goal(self, need, zone):
        m = self.mentions[need["Quest"]]
        m["zones"].add(zone)
        if need.get("Goal") and need["Goal"] not in m["goals"]:
            m["goals"].append(need["Goal"])

    def zone_of_place(self, place, world_prefix, near=(), every=False):
        """The zone a place name ('Safehouse Courtyard', 'the Arcanum') means: in the quest's world, the one the quest's
        other steps use first, then the first by path."""
        cands = []
        for key in (norm(place), norm(re.sub(r"^(the|a|an)\s+", "", place or "", flags=re.I))):
            cands += self.by_zone_name.get(key, [])
        cands = list(dict.fromkeys(cands))
        if not cands and len(norm(place)) > 4:  # 'Safehouse Courtyard' is SafehouseCourtyardDay_01
            cands = [z for z in self.zone_name if norm(stem(z)).startswith(norm(place))
                     or norm(self.zone_name[z]).startswith(norm(place))
                     or (len(norm(stem(z))) > 4 and norm(place).startswith(norm(stem(z))))]
        if not cands:
            return ""
        cands.sort(key=lambda z: (z not in near, not z.startswith(world_prefix), len(z), z))
        return cands if every else cands[0]

    def creature(self, name, near_zones, world_prefix):
        """(adjective, zone) for a creature name: a template the quest's zones spawn, else one its world spawns."""
        found = self.creatures.get(norm(name)) or self.creatures.get(norm(re.sub(r"s$", "", name or ""))) or []
        best = None
        for tid, obj in found:
            zones = self.spawned.get(tid, set())
            score = (bool(zones & set(near_zones)), any(z.startswith(world_prefix) for z in zones), bool(zones))
            if best is None or score > best[0]:
                best = (score, obj, sorted(zones & set(near_zones)) or sorted(z for z in zones if z.startswith(world_prefix)) or sorted(zones))
        if not best:
            return "", ""
        return best[1] + ".AdjRef", (best[2][0] if best[2] else "")

    def npc(self, name, code, places=(), near=()):
        """(persona, zone): the NPC of that name standing in a place the dialog names, else in the quest's zones, else
        the converter's pick (one in the quest's own area)."""
        objs = list(dict.fromkeys(convert.NPCS.by_name.get((name or "").strip(), []))) if convert.NPCS else []
        if not objs:
            return "", ""
        want = {norm(p) for p in places if p}
        def zones_of(o):
            return sorted(self.placed.get(self.npc_template.get(o, -1), ()))
        def score(o):
            zs = zones_of(o)
            labels = lambda z: {norm(self.zone_name.get(z, "")), norm(stem(z))}
            named = any(w and any(w == l or w in l for l in labels(z)) for z in zs for w in want)
            return (named, any(z in near for z in zs), bool(zs))
        fallback = convert.NPCS.resolve(name, code)[0][:-len("_Persona")]
        best = max(objs, key=lambda o: (score(o)[:2], o == fallback, score(o)[2]))
        zs = zones_of(best)
        return best + "_Persona", (next((z for z in zs if z in near), zs[0]) if zs else "")

    def npc_zone(self, persona):
        tid = self.npc_template.get(persona[:-len("_Persona")] if persona.endswith("_Persona") else persona)
        zones = sorted(self.placed.get(tid, ())) if tid else []
        return zones[0] if zones else ""

    def picture(self, wiki_file):
        return self.pictures.get(norm(os.path.splitext(wiki_file or "")[0]), "")

    def room_copies(self, entries, zone, spot=None):
        """Has a section's speakers be the copies of them standing together where it is said. The Governor's Mansion
        has a copy of Rottingham, Manzana, Mario and Phileas in the first room and in the lab; a talk in the lab named
        the first room's, so the lab stayed empty while they spoke. The room is where every speaker has a copy close
        by (ties: the one nearest the step's own spot). Returns how many lines changed copy."""
        by_tid = {tid: obj for obj, tid in self.npc_template.items()}
        copies = collections.defaultdict(list)  # display name -> [(object, position)]
        for o in self.zone_objects.get(zone, []):
            obj = by_tid.get(o["Template"])
            if obj and self.npc_name.get(obj) and o.get("At"):
                copies[self.npc_name[obj]].append((obj, o["At"]))
        names = {self.npc_name.get(e["m_personaName"][:-len("_Persona")]) for e in entries if e.get("m_personaName")} & set(copies)
        if not names or all(len(copies[n]) < 2 and copies[n][0][0] + "_Persona" in {e["m_personaName"] for e in entries}
                            for n in names):
            return 0
        dist = lambda a, b: ((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2) ** 0.5
        cost = lambda p: sum(min(dist(p, at) for _, at in copies[n]) for n in names)
        best = min((at for n in names for _, at in copies[n]),
                   key=lambda p: (round(cost(p) / 400), dist(p, spot) if spot else 0, cost(p)))
        changed = 0
        for e in entries:
            name = self.npc_name.get((e.get("m_personaName") or "")[:-len("_Persona")])
            if name in names:
                obj = min(copies[name], key=lambda c: dist(c[1], best))[0]
                if e["m_personaName"] != obj + "_Persona":
                    e["m_personaName"], e["m_actorTemplateID"] = obj + "_Persona", self.npc_template.get(obj, 0)
                    changed += 1
        return changed

    # A shot like the game's recorded ones (Wizard404's "LOCATION" shots: median 287 out, 160 up, pitch 0.15).
    SHOT_OUT, SHOT_UP, SHOT_PITCH = 290.0, 160.0, 0.15

    def aim(self, entries, zone, spot=None, goal=None):
        """Gives each line a camera shot like the game's recorded ones (Wizard404's "LOCATION" shots). The fill had none,
        so Judge Hopner spoke at the Hope Springs gate with the camera on the wizard (Gatekeepers Galore). Of 5749
        recorded shots, a speaker placed in the room is filmed from in front (the way the zone file faces them); for one
        that is not there (a boss, a creature, someone heard from afar) the shot goes to the scene: the object a "use"
        step is about, the fight's sigil on a fight step or by the step's spot (538 shots), else another speaker of the
        talk who is in the room. Objects are filmed from the step's spot, where the wizard stands. Returns how many
        lines got a shot."""
        objects = [o for o in self.zone_objects.get(zone, []) if o.get("At")]
        by_tid = collections.defaultdict(list)
        for o in objects:
            by_tid[o["Template"]].append(o)
        d2 = lambda o, p: (o["At"][0] - p[0]) ** 2 + (o["At"][1] - p[1]) ** 2
        nearest = lambda objs: min(objs, key=lambda o: d2(o, spot)) if spot and objs else (objs[0] if objs else None)
        # A speaker the room has only as the game's stand-in for its scene: Edie in the Supply Store is WL-StandIn-Edie.
        stand_ins = collections.defaultdict(list)
        for o in objects:
            m = re.search(r"stand-?in[-_](.+?)(?:[-_]?room)?(?:[-_]?\d+)?(?: instance)?$", o["Tag"], re.I)
            if m:
                stand_ins[norm(m.group(1))].append(o)
        def own(e):
            # The speaker's copies and stand-ins in the room; the one nearest the step is filmed. Krokodile Dundara
            # stands in the Tunnel's first room, and as WL-StandIn-KrokodileDundara-Room02 beside the second room's fight.
            return by_tid.get(e.get("m_actorTemplateID") or 0, []) + stand_in_of(e)
        def stand_in_of(e):
            obj = re.sub(r"_Persona$", "", e.get("m_personaName") or "")
            # A line with no NPC of ours keeps the wiki's speaker in its name override: "Kangaroo Bushwacker (A)".
            name = norm(self.npc_name.get(obj) or self.npc_name.get(obj.replace("_", "-"))
                        or re.sub(r"\(.*?\)", "", e.get("m_nameOverride") or ""))
            if not name:
                return []
            if name in stand_ins:
                return stand_ins[name]
            # A stand-in named shorter or longer than the speaker: WL-StandIn-Kangaroo-Room02 for the Kangaroo Bushwacker.
            close = [k for k in stand_ins if len(k) >= 4 and (k in name or name in k)]
            return stand_ins[close[0]] if len(close) == 1 else []
        filmed = {id(e): nearest(own(e)) for e in entries}
        placed_speakers = [o for o in filmed.values() if o is not None]
        # The game shows a stand-in only while a line lists it, and takes it away after (m_npcStandInList, by its zone
        # tag): Matilda Collie stood nowhere in the Boomerang Depot while she spoke. Every line lists the stand-ins the
        # scene films, so they stay for the whole talk; another room's stand-ins stay away.
        shown = sorted({x["Tag"] for x in placed_speakers if re.search(r"stand-?in", x["Tag"], re.I)})

        scene = None  # (object, filmed from the spot)
        tags = {norm(t.replace(" instance", "")) for t in (goal or {}).get("m_clientTags") or []}
        if tags:
            scene = nearest([o for o in objects if norm(o["Tag"].replace(" instance", "")) in tags])
        if scene is None:
            sigils = [o for o in objects if re.search(r"sigil|combat", o["Tag"], re.I)
                      and ((goal or {}).get("m_goalType", "").startswith("GOAL_TYPE_BOUNTY") or (spot and d2(o, spot) < 1500 ** 2))]
            scene = nearest(sigils)

        # The one talked to is filmed too: the game has no talk camera, only the shots the game's own quests carry (up to Empyrea).
        # The server moves a shot onto the copy standing by the wizard (TalkCamera), so another spot of the same NPC is
        # never filmed (Sandiago, Krokodile Dundara, MoMi 2026-12-09).

        aimed = 0
        for e in entries:
            o = filmed[id(e)]
            person = o is not None
            if o is None:
                o = scene or nearest(placed_speakers)
                person = scene is None
            if o is None:
                continue
            x, y, z = o["At"]
            if person and o.get("Facing") is not None:
                out = facing_angle(o["Facing"])
            elif spot and (spot[0] - x) ** 2 + (spot[1] - y) ** 2 > 1:
                out = math.atan2(spot[1] - y, spot[0] - x)
            elif o.get("Facing") is not None:
                out = facing_angle(o["Facing"])
            else:
                continue
            cx, cy = x + math.cos(out) * self.SHOT_OUT, y + math.sin(out) * self.SHOT_OUT
            e.update({"m_cameraName": "LOCATION", "m_interpolationDuration": 2, "m_cameraOffsetX": round(cx, 3),
                      "m_cameraOffsetY": round(cy, 3), "m_cameraOffsetZ": round(z + self.SHOT_UP, 3), "m_pitch": self.SHOT_PITCH,
                      # The game's yaw: the bearing from the camera to what it looks at, from +Y towards +X.
                      "m_yaw": round(math.atan2(x - cx, y - cy), 6), "m_roll": 0, "m_cameraShakeType": "",
                      "m_cameraShakeDuration": 0, "m_cameraShakeAmplitude": 0, "m_bypassCameraOnReview": True,
                      "m_cameraZoneName": zone, "m_duration": 0, "m_delay": 0,
                      # 2, as every named cinematic camera of the game has: 1 left the wizard standing in the shot.
                      "m_cameraHidePlayers": 2})
            if shown:
                e["m_npcStandInList"] = sorted(set(e.get("m_npcStandInList") or []) | set(shown))
            aimed += 1
        return aimed

    VOICE = re.compile(r"^(.*)_([A-Z]{2,3}-[A-Za-z0-9]+)_(\d+)$")  # Phileas_Dogg_NV-NEWV_025

    def infer_voices(self, pages, strings, hide=0.0):
        """Voice files for lines nothing names one for. The game numbers a speaker's lines in each area in story order
        (Principe_Mario_di_Mario_NV-NEWV_101 ... _111), so a line between two lines with known files gets a number only
        when the lines between fit the free numbers exactly; a line short or extra leaves that stretch silent.
        hide: the share of known lines treated as unknown, to test the guess against them."""
        import random
        files = collections.defaultdict(dict)  # (speaker part, area) -> number -> path
        for path in self.sounds.values():
            m = self.VOICE.match(os.path.splitext(path.split("/")[-1])[0])
            if m:
                files[(norm(m.group(1)), m.group(2).upper())][int(m.group(3))] = path
        def table(p):
            m = re.search(r"WizQst(\w+?)(?:_|)", p.get("strings") or "")
            return m.group(1) if m else "~"
        groups = collections.defaultdict(list)
        alias = collections.defaultdict(collections.Counter)
        rows = []
        for page in sorted(pages, key=lambda p: (table(p), p["code"])):
            area = "-".join(page["code"].split("-")[:2]).upper()
            for sec in page["dialogue"]:
                for l in sec["lines"]:
                    if not l.get("speaker") or not l.get("text"):
                        continue
                    key = strings.quest_key(page.get("strings") or "", l["text"]) if page.get("strings") else ""
                    path = self.sound(l.get("sound"), key, l["text"])
                    m = self.VOICE.match(os.path.splitext(path.split("/")[-1])[0]) if path else None
                    if m and m.group(2).upper() == area:
                        alias[norm(l["speaker"])][norm(m.group(1))] += 1
                    rows.append((l, area, m))
        for l, area, m in rows:
            who = norm(m.group(1)) if m else (alias[norm(l["speaker"])].most_common(1) or [(norm(l["speaker"]), 0)])[0][0]
            num = int(m.group(3)) if m and m.group(2).upper() == area else None
            groups[(who, area)].append([l, num, num])
        right = wrong = 0
        rnd = random.Random(1)
        for k, rows in groups.items():
            have = files.get(k)
            if not have:
                continue
            for r in rows:
                if r[1] is not None and rnd.random() < hide:
                    r[1] = None
            known = [i for i, r in enumerate(rows) if r[1] is not None]
            bounds = [(-1, min(have) - 1)] + [(i, rows[i][1]) for i in known] + [(len(rows), max(have) + 1)]
            for (i, a), (j, b) in zip(bounds, bounds[1:]):
                free = [n for n in sorted(have) if a < n < b]
                if j - i - 1 == 0 or len(free) != j - i - 1:
                    continue
                for r, n in zip(rows[i + 1:j], free):
                    if r[2] is not None:  # a known line hidden for the test
                        right += r[2] == n
                        wrong += r[2] != n
                    else:
                        self.inferred[id(r[0])] = have[n]
        return right, wrong

    def sound(self, wiki_sound, key="", text=""):
        """The voice file: the wiki's name for it, else the one Wizard404 recorded for the line's key or text."""
        for name in (wiki_sound, self.voice.get(key), self.voice.get(norm(text))):
            if name and self.sounds.get(norm(name)):
                return self.sounds[norm(name)]
        return ""


# ---- steps ----

TALK = re.compile(r"^(talk|speak|report|meet|ask|tell|return to|visit|greet|consult)", re.I)
FIGHT = re.compile(r"^(defeat|kill|destroy|battle|fight|beat|vanquish|slay|stop|face|duel)", re.I)
PLACE = re.compile(r"^(go|enter|explore|follow|leave|exit|reach|travel|head|escape|return|locate|find|visit|investigate|sneak|ride|fly|climb|descend|wait)", re.I)


def wiki_kind(g):
    verb, icon = g["verb"], g["icon"].lower()
    if FIGHT.match(verb):
        return "BOUNTYCOLLECT" if re.search(r"collect", verb, re.I) else "BOUNTY"
    if TALK.match(verb) and ("npc" in icon or "portrait" in icon or not icon or verb.lower().startswith(("talk", "speak"))):
        return "PERSONA"
    if "location" in icon or "sigil" in icon or "tower" in icon or (PLACE.match(verb) and not re.search(r"art quest|item", icon)):
        return "WAYPOINT"
    return "USAGE"


USE = re.compile(r"^\s*(use|click|interact|activate|pull|push|turn|open|ring|light|press|pump|fill|search|inspect|examine|read|check)\b", re.I)


def used_object(world, zone, target):
    """The one placed object in the zone named for the target ("Water Pump" -> WL-OUT-WaterPump instance), stand-ins left out."""
    want = norm(target)
    if len(want) < 4 or not zone:
        return ""
    tags = {o["Tag"] for o in world.zone_objects.get(zone, [])
            if o.get("Tag") and not re.search(r"stand-?in", o["Tag"], re.I) and want in norm(o["Tag"])}
    return tags.pop() if len(tags) == 1 else ""


def our_kind(goal):
    t = goal.get("m_goalType", "").replace("GOAL_TYPE_", "")
    return {"SCAVENGE": "USAGE", "COLLECTAFTERBOUNTY": "BOUNTYCOLLECT"}.get(t, t)


def our_targets(goal, world, strings):
    """Names a step of ours is about: NPC, creature, place, thing."""
    out = []
    tc = goal.get("m_tallyCounter") or {}
    for v in (tc.get("m_descriptor"), tc.get("m_descriptor2")):
        if v:
            out.append(strings.all.get(v, v))
    p = goal.get("m_personaName") or ""
    if p:
        out.append(re.sub(r"_Persona$", "", p))
        npc = convert.NPCS.by_name if convert.NPCS else {}
        out += [name for name, objs in npc.items() if p[:-8] in objs][:2]
    for a in goal.get("m_npcAdjectives") or []:
        tid_names = [n for n, lst in world.creatures.items() for _, o in lst if o + ".AdjRef" == a]
        out += tid_names[:2]
    z = goal.get("m_destinationZone") or ""
    if z:
        out.append(world.zone_name.get(z, z.split("/")[-1]))
    out.append(strings.all.get(goal.get("m_locationName") or "", goal.get("m_locationName") or ""))
    return [x for x in out if x]


def similar(a_kind, a_target, b_kind, b_targets):
    n = norm(a_target)
    if a_kind != b_kind and {a_kind, b_kind} != {"BOUNTY", "BOUNTYCOLLECT"}:
        # The same place under another kind is still the same step: the wiki's "Use Leyline Door to New Vicorgia" is our
        # go-to "Leyline Door to New Vicorgia" (This War of Mind). Scored 0, "the World Door" took its place by one word.
        return 3 if n and any(norm(t) == n for t in b_targets) else 0
    best = 1
    for t in b_targets:
        m = norm(t)
        if n and m and (n == m or (len(n) > 3 and (n in m or m in n))):
            return 3
        if words(a_target) & words(t):
            best = 2
    return best


def align(wiki, ours, world, strings):
    """[(wiki index, our goal or None)] keeping both orders, by the best total likeness (LCS-like)."""
    targets = [our_targets(g, world, strings) for g in ours]
    kinds = [our_kind(g) for g in ours]
    W, O = len(wiki), len(ours)
    score = [[0] * (O + 1) for _ in range(W + 1)]
    for i in range(W - 1, -1, -1):
        for j in range(O - 1, -1, -1):
            s = similar(wiki_kind(wiki[i]), wiki[i]["target"], kinds[j], targets[j])
            score[i][j] = max(score[i + 1][j], score[i][j + 1], (s + score[i + 1][j + 1]) if s >= 2 else 0)
    pairs, i, j = [], 0, 0
    while i < W:
        s = similar(wiki_kind(wiki[i]), wiki[i]["target"], kinds[j], targets[j]) if j < O else 0
        if j < O and s >= 2 and score[i][j] == s + score[i + 1][j + 1]:
            pairs.append((i, ours[j]))
            i, j = i + 1, j + 1
        elif j < O and score[i][j] == score[i][j + 1]:
            j += 1
        else:
            pairs.append((i, None))
            i += 1
    return pairs


def image(world, wiki_icon):
    pic = world.picture(wiki_icon)
    if pic:
        return pic
    if not wiki_icon:
        return ""
    stem = os.path.splitext(wiki_icon)[0].replace(" ", "_")
    folder = "NpcPortraits" if re.search(r"NPC|MOB|Portrait", stem, re.I) else "QuestButtons"
    return f"|_Shared|WorldData|GUI/{folder}/{stem}.dds"


def goal_number(tag):
    m = re.search(r"_\d+-(\d+)(?:\D|$)", tag or "") or re.search(r"[-_ ]Goal ?0*(\d+)(?:\D|$)", tag or "", re.I)
    return int(m.group(1)) if m else None


def new_goal(step, index, kind, quest, world, strings, near, problems, ctx=None, state=None):
    """A step of ours built from a wiki step."""
    prefix = quest["m_questName"].split("-")[0]
    world_prefix = next((z.split("/")[0] + "/" for z in near if z), "")
    target = step["target"]
    cls = convert.GOAL_CLASS["GOAL_TYPE_" + kind]
    title = strings.goal_title.get(norm(step["verb"])) or {"PERSONA": "WizardQuestGoals_TalkNPC", "BOUNTY": "WizardQuestGoals_Kill",
                                                         "BOUNTYCOLLECT": "WizardQuestGoals_KillCollect", "WAYPOINT": "WizardQuestGoals_Explore",
                                                         "USAGE": "WizardQuestGoals_UseItem"}[kind]
    g = {
        "$type": T.format(cls), "m_goalNameID": 0, "m_goalUnderway": None, "m_hyperlink": None, "m_completeText": None,
        "m_completeResults": {"m_results": []}, "m_goalRequirements": None,
        "m_tallyCounter": {"m_percentChance": 100 if kind == "BOUNTYCOLLECT" else 1.0, "m_descriptor": target,
                           "m_descriptor2": "", "m_count": step.get("count") or (1 if kind != "PERSONA" else 0),
                           "m_tallyResults": {"m_results": []}},
        "m_displayImage1": image(world, step["icon"]), "m_displayImage2": "", "m_clientTags": [], "m_genericEvents": [],
        "m_autoQualify": kind == "USAGE", "m_autoComplete": False, "m_dialogList": None, "m_noQuestHelper": False,
        "m_destinationZone": "", "m_locationName": "",
        "m_goalName": f"W{index + 1}_{re.sub(r'[^A-Za-z]', '', step['verb'].title())}",
        "m_goalTitle": title, "m_goalType": "GOAL_TYPE_" + kind,
    }
    zone = ""
    if kind == "PERSONA":
        persona, zone = world.npc(target, quest["m_questName"], places_in(ctx), near + sorted(world.mentions[quest["m_questName"]]["zones"]))
        if not persona:
            problems.append(f"step {index + 1} '{step['text']}': no NPC named '{target}'")
        g.update({"m_personaName": persona, "m_usePatron": False})
        g["m_tallyCounter"]["m_descriptor"] = ""
    elif kind in ("BOUNTY", "BOUNTYCOLLECT"):
        adj, zone = world.creature(target, sorted(world.mentions[quest["m_questName"]]["zones"]) + near, world_prefix)
        if not adj:
            problems.append(f"step {index + 1} '{step['text']}': no creature named '{target}'; counts creatures by name")
        g.update({"m_npcAdjectives": [adj] if adj else [], "m_bountyTotal": step.get("count") or 1, "m_bountyType": "BT_MOB_KILL"})
        g["m_tallyCounter"]["m_descriptor2"] = "" if kind == "BOUNTYCOLLECT" else target
        g["m_tallyCounter"]["m_descriptor"] = target if kind == "BOUNTYCOLLECT" else ""
    elif kind == "WAYPOINT":
        mine = world.mentions[quest["m_questName"]]
        # The game numbers its steps no further than the wiki lists them: volume 1-1 is never step 5's.
        free = [(z, v) for z, v in mine["volumes"]
                if v not in state["used"] and state["last"] < (goal_number(v) or 0) <= index + 1]
        cands = world.zone_of_place(target, world_prefix, sorted(mine["zones"]) + near, every=True) or []
        with_volume = sorted((goal_number(v) or 999, z) for z, v in free if z in cands)
        zone = with_volume[0][1] if with_volume else (cands[0] if cands else "")
        volume = ""
        if zone:  # entering a place: the quest's own volume there, when it has one
            volume = next((v for z, v in sorted(free, key=lambda x: goal_number(x[1]) or 999) if z == zone), "")
        else:  # following, waiting, reaching something: the quest's next volume, in its zone or close after the last
            prev = near[-1] if near else ""
            pick = next(((z, v) for z, v in free if z == prev), None) or next(
                ((z, v) for z, v in sorted(free, key=lambda x: goal_number(x[1]) or 999)
                 if goal_number(v) and goal_number(v) - state["last"] <= index + 1 - state["last_step"] + 1), None)
            if pick:
                zone, volume = pick
            else:
                zone = prev
                problems.append(f"step {index + 1} '{step['text']}': no zone or quest volume for '{target}'; done on entering {zone or 'no zone'}")
        if volume:
            state["used"].add(volume)
            if goal_number(volume):
                state["last"], state["last_step"] = goal_number(volume), index + 1
                g["m_goalName"] = f"Goal {goal_number(volume)}"
        g.update({"m_zoneEntry": not volume, "m_zoneTag": zone, "m_proximityTag": volume,
                  "m_zoneExit": bool(re.match(r"leave|exit", step["verb"], re.I))})
    else:
        mine = world.mentions[quest["m_questName"]]
        obj = next(((z, t) for z, t in mine["objects"]
                    if t not in state["used"] and state["last"] < (goal_number(t) or 0) <= index + 1), None)
        zone = obj[0] if obj else (near[-1] if near else "")
        if obj:
            state["used"].add(obj[1])
            if goal_number(obj[1]):
                state["last"], state["last_step"] = goal_number(obj[1]), index + 1
                g["m_goalName"] = f"Goal {goal_number(obj[1])}"
        g.update({"m_itemAdjectives": [], "m_itemTotal": step.get("count") or 1})
        problems.append(f"step {index + 1} '{step['text']}': use step: done with the game's object for '{target}' in {zone or 'its zone'}")
    g["m_destinationZone"] = zone
    g["m_locationName"] = world.zone_name.get(zone, "") if zone else ""
    name = game_name(g, step, world.mentions[quest["m_questName"]]["goals"], state)
    if name:
        g["m_goalName"] = name
        number = re.match(r"Goal\s*(\d+)", name)
        if number and int(number.group(1)) > state["last"]:
            state["last"], state["last_step"] = int(number.group(1)), index + 1
    g["m_goalNameID"] = ki_hash(g["m_goalName"])
    return g


def game_name(g, step, asked, state):
    """The name the game's zones ask for this step by ('Goal 2 Drink Water'), so their triggers and objects see it:
    one with the step's number from its volume or object, else one sharing the step's words."""
    free = [n for n in asked if n and n not in state["used"] and ki_hash(n) not in state["ids"]]
    def number(n):
        m = re.match(r"Goal\s*(\d+)", n)
        return int(m.group(1)) if m else None
    said = words(step["text"] + " " + step["target"]) - {"goal"}
    overlap = lambda n: len(said & (words(re.sub(r"([a-z])([A-Z])", r" ", n).replace("_", " ")) - {"goal"}))
    mine = goal_number(g["m_goalName"]) if g["m_goalName"].startswith("Goal ") else None
    if mine is not None:
        same = [n for n in free if number(n) == mine]
        pick = max(same, key=overlap, default="")
    else:
        verb = (words(step["verb"]) or {""}).pop()
        name_words = lambda n: words(re.sub(r"([a-z])([A-Z])", r" ", n).replace("_", " ")) - {"goal"}
        # Two words in common, or the same verb ('Defeat Bauk' is 'Correct_Defeat_01'); 'Cups' alone is not enough.
        enough = lambda n: overlap(n) >= 2 or (overlap(n) and verb in name_words(n))
        pick = max((n for n in free if enough(n) and (number(n) is None or number(n) > state["last"])),
                   key=lambda n: (overlap(n), -(number(n) or 0)), default="")
    if pick:
        state["used"].add(pick)
        state["ids"].add(ki_hash(pick))
    return pick


# ---- dialog ----

def places_in(ctx):
    return re.findall(r"(?: in | at | inside | near | next to | outside )(?:the )?([A-Z][\w' ]+?)(?:,|$| in | at )", " " + (ctx or ""))


def facing_angle(facing):
    """The ground angle (from +X towards +Y) an object placed with this orientation faces. shortcut: worked out from the
    recorded shots (Wizard404's, against the zone files' facing); check it if shots come out behind people."""
    return -math.pi / 2 - facing[2]  # 1128 of 1464 recorded shots stand this way from their speaker


def line_entry(line, quest, world, strings, table, places=(), near=()):
    persona = world.npc(line["speaker"], quest["m_questName"], places, near)[0] if line["speaker"] else ""
    key = strings.quest_key(table, line["text"]) if table else ""
    return {
        "$type": T.format("NPCDialogEntry"), "m_personaName": persona,
        "m_nameOverride": "" if persona else line["speaker"], "m_nameSTKey": None, "m_guiDisplay": "",
        "m_maxTimeSeconds": 0, "m_invisible": False, "m_requirements": None,
        "m_dialog": key or line["text"], "m_picture": world.picture(line.get("portrait")) or image(world, line.get("portrait")),
        "m_soundFile": world.sound(line.get("sound"), key, line["text"]) or world.inferred.get(id(line), ""), "m_action": "", "m_dialogEvent": "",
        "m_actorTemplateID": world.npc_template.get(persona[:-8], 0) if persona else 0, "m_cameraName": "",
    }, bool(key)


def stems(s):
    """words() without endings: 'After defeating the Valencian Officers' says 'Defeat Valencian Officer'."""
    out = set()
    for w in words(s):
        for end in ("ing", "ed", "es", "s"):
            if len(w) > len(end) + 2 and w.endswith(end) and not w.endswith("ss"):
                w = w[:-len(end)]
                break
        out.add(w)
    return out


assert stems("After defeating the Valencian Officers") == stems("Defeat Valencian Officer") and stems("Dogs") == {"dog"}


def place_dialogue(sections, steps, kinds):
    """{'Prep': [...], 'Underway': [...], 'Complete': [...], step index: [...]} from the wiki's sections in order."""
    out = collections.defaultdict(list)
    ctx_of = {}
    parts = collections.defaultdict(list)  # step index -> [lines of each section], in order
    cursor = 0  # the first step not done yet
    first = True
    for sec in sections:
        ctx, lines = sec["context"], [l for l in sec["lines"] if l["text"] and l["text"] != "Unknown"]
        if not lines or re.search(r"tutorial tip|hint", ctx, re.I):
            continue
        # Not a step's lines: what an NPC says when talked to again ("Optional dialogue when talking to Deirdre Madden
        # again"), and a boss's battle lines ("Cheat voicelines when fighting Imogen Nightgrove"). 1134 optional and 43
        # cheat sections were said at a step's end, and pushed the sections after them a step on.
        if re.match(r"\s*(?:optional dialogue|cheat\b)", ctx, re.I):
            continue
        low = ctx.lower()
        if first:
            first = False
            opener = re.search(r"(?:talking|speaking) (?:to|with) (.+?)(?: in | at | inside | next to | near | on |,|$)", ctx, re.I)
            first_talk = kinds and kinds[0] == "PERSONA" and opener and norm(opener.group(1)) and (
                norm(opener.group(1)) in norm(steps[0]["target"]) or norm(steps[0]["target"]) in norm(opener.group(1)))
            if not first_talk and not low.startswith(("after", "upon", "once", "when", "entering", "inside")):
                out["Prep"] += lines
                ctx_of.setdefault("Prep", ctx)
                continue
        talk = re.search(r"(?:talking|speaking|returning) (?:to|with) (.+?)(?: in | at | inside | next to | near | on |,|$)", ctx, re.I)
        target = None
        if talk:
            who = norm(talk.group(1))
            target = next((i for i in range(cursor, len(steps)) if kinds[i] == "PERSONA" and who and
                           (who in norm(steps[i]["target"]) or norm(steps[i]["target"]) in who)), None)
            if target is None:
                speaker = norm(lines[0]["speaker"])
                target = next((i for i in range(cursor, len(steps)) if kinds[i] == "PERSONA" and speaker and
                               (speaker in norm(steps[i]["target"]) or norm(steps[i]["target"]) in speaker)), None)
        # "After returning to the Spiral Leaders" names a place, not a person: the step that says it (This War of Mind).
        if target is None and (not talk or talk.group(0).lower().startswith("returning")):
            cw = stems(ctx)
            # The step it says most about, from the last one placed on: "After going to the First Tower" and "After
            # entering the First Tower" are both the wiki's one "Go To First Tower", not the Second Tower after it.
            near = [i for i in range(max(cursor - 1, 0), len(steps)) if kinds[i] != "PERSONA" and stems(steps[i]["text"]) & cw]
            # On a tie the step after the last one placed: a new section is usually the next moment.
            # A fight said a fight step first, an exploring said a step that is not one: "After defeating Goannas in the
            # first room of Krokodile Dundara's Secret Tunnel" shares more words with the next "Explore Krokodile Dundara's
            # Tunnel" than with its "Defeat Goanna", and every later room's lines played a room late (A Tun of Tunnel Trouble).
            fight = re.search(r"\b(?:defeat|beat|fight|battl|vanquish)", low)
            wander = re.search(r"\b(?:explor|enter|arriv|reach|going to|approach)", low)
            fits = lambda i: (kinds[i].startswith("BOUNTY") if fight else not kinds[i].startswith("BOUNTY") if wander else True)
            target = max(near, key=lambda i: (fits(i), len(stems(steps[i]["text"]) & cw), i >= cursor, -i), default=None)
            if target is None:
                target = next((i for i in range(cursor, len(steps)) if kinds[i] != "PERSONA"), None)
            if target is not None and re.search(r"complet|finish", low) and target >= len(steps) - 1:
                target = None
        if target is None:
            where = "Complete" if cursor >= len(steps) - 1 else max(cursor - 1, 0)
            out[where] += lines
            ctx_of.setdefault(where, ctx)
            continue
        out[target] += lines
        parts[target].append(lines)
        ctx_of.setdefault(target, ctx)
        cursor = target + 1
    if out["Prep"] and len(out["Prep"]) > 1:
        out["Underway"] = [out["Prep"][-1]]
        ctx_of["Underway"] = ctx_of.get("Prep", "")
    out["parts"] = parts
    return out, ctx_of


def dialogs(tagged):
    return {"$type": T.format("ActorDialogList"),
            "m_dialogs": [{"m_dialogTag": tag, "m_dialogEntries": entries} for tag, entries in tagged.items() if entries]}


def set_dialog(holder, tag, entries):
    dl = holder.get("m_dialogList") or {"$type": T.format("ActorDialogList"), "m_dialogs": []}
    dl["m_dialogs"] = [d for d in dl.get("m_dialogs") or [] if d.get("m_dialogTag") != tag] + [{"m_dialogTag": tag, "m_dialogEntries": entries}]
    holder["m_dialogList"] = dl


# ---- one quest ----

def logic_order(quest):
    """Our steps in the order they run (goal logic), then any not reached."""
    names = {g["m_goalName"]: g for g in quest.get("m_goals") or [] if g}
    order = list(quest.get("m_startGoals") or [])
    for l in quest.get("m_goalLogic") or []:
        for n in (l.get("m_goalsAND") or []) + (l.get("m_goalsOR") or []) + (l.get("m_goalsToAdd") or []):
            if n not in order:
                order.append(n)
    order += [n for n in names if n not in order]
    return [names[n] for n in order if n in names]


def pair_steps(steps, ours, world, strings):
    """{wiki step index: our goal}: the alike pairs, then in each stretch between them the rest of ours in order."""
    anchors = [(i, g) for i, g in align(steps, ours, world, strings) if g is not None]
    mapping = dict(anchors)
    pos = {id(g): k for k, g in enumerate(ours)}
    bounds = [(-1, -1)] + [(i, pos[id(g)]) for i, g in anchors] + [(len(steps), len(ours))]
    for (wi, oi), (wj, oj) in zip(bounds, bounds[1:]):
        free = list(range(oi + 1, oj))
        for n, w in enumerate(range(wi + 1, wj)):
            # A step of the same kind first, keeping the order: in Another Day, Another Ambush the wiki's "Defeat Kangaroo
            # Bushwacker" took our go-to "enter the Alley" by place, and the Alley's lines played a step early.
            left = len(range(w + 1, wj))  # wiki steps still to pair after this one
            same = [o for o in free[:len(free) - left] if our_kind(ours[o]) == wiki_kind(steps[w])] if free else []
            o = same[0] if same else (free[0] if free else None)
            if o is None:
                break
            mapping[w] = ours[o]
            free = [x for x in free if x > o]
    return mapping


def repeated_run(steps, least=3):
    """(first, again, length) when a run of at least `least` steps comes back later in the same order: the wiki writing
    out a quest's two paths or rounds one after the other (The Vile Cup: the water cup path, then the mana cup path)."""
    t = [norm(s["text"]) for s in steps]
    for i in range(len(t)):
        for j in range(i + 1, len(t)):
            n = 0
            while j + n < len(t) and i + n < j and t[i + n] == t[j + n]:
                n += 1
            if n >= least and len(set(t[i:i + n])) > 1:  # not one step done several times
                return i, j, n
    return None


assert repeated_run([{"text": x} for x in "a b c x a b c".split()]) == (0, 4, 3)
assert repeated_run([{"text": x} for x in "a a a a a a".split()]) is None  # one step done several times


def fill(quest, page, world, strings):
    problems, changes = [], []
    code = quest["m_questName"]
    steps = [s for s in page["goals"] if not s.get("sub") and s["verb"]]
    ours = logic_order(quest)
    if not steps:
        return None, ["the wiki lists no steps"], []
    kinds = [wiki_kind(s) for s in steps]
    placed, ctx_of = place_dialogue(page["dialogue"], steps, kinds)
    parts = placed.pop("parts", {})
    mapping = pair_steps(steps, ours, world, strings)
    # The wiki's "Use Water Pump" where ours goes to a place ("Go To Outback", Wizard404's copy of What a Crock... Hunter):
    # a use step on the one object of that name standing in the step's zone (MoMi, 2026-12-09).
    for i, g in list(mapping.items()):
        if kinds[i] == "USAGE" and our_kind(g) == "WAYPOINT" and (USE.match(steps[i]["verb"]) or steps[i]["icon"].lower().startswith("art use")):
            tag = used_object(world, g.get("m_destinationZone") or g.get("m_zoneTag") or "", steps[i]["target"])
            if tag:
                was = f"{g['m_goalName']} (go to {g.get('m_zoneTag') or g.get('m_destinationZone')})"
                for k in ("m_zoneEntry", "m_zoneTag", "m_proximityTag", "m_zoneExit"):
                    g.pop(k, None)
                g.update({"$type": T.format(convert.GOAL_CLASS["GOAL_TYPE_USAGE"]), "m_goalType": "GOAL_TYPE_USAGE",
                          "m_goalTitle": strings.goal_title.get(norm(steps[i]["verb"])) or "WizardQuestGoals_UseItem",
                          "m_clientTags": [tag], "m_autoQualify": True, "m_itemAdjectives": [], "m_itemTotal": steps[i].get("count") or 1,
                          "m_displayImage1": image(world, steps[i]["icon"]) or g.get("m_displayImage1", "")})
                g["m_tallyCounter"]["m_descriptor"] = steps[i]["target"]
                g["m_tallyCounter"]["m_count"] = steps[i].get("count") or 1
                changes.append(f"step {was} is the wiki's '{steps[i]['text']}': a use step on {tag}")
    grow = len(steps) > len(ours)
    run = repeated_run(steps)
    if grow and run:
        grow = False
        problems.append(f"the wiki lists steps {run[0] + 1}-{run[0] + run[2]} again as {run[1] + 1}-{run[1] + run[2]} "
                        f"(two paths or rounds); steps left as they are")

    near = [g.get("m_destinationZone") for g in ours if g.get("m_destinationZone")]
    taken = {g["m_goalName"] for g in ours}
    state = {"used": set(), "last": 0, "last_step": 0, "ids": {g.get("m_goalNameID") for g in ours}}
    for g in ours:  # volumes and goal numbers our steps already use
        for v in (g.get("m_proximityTag"), g.get("m_goalName")):
            if v:
                state["used"].add(v)
    asked = world.mentions[code]["goals"]
    numbered = re.compile(r"^Goal(?: (\d+))?$")
    known = next((k for k, g in enumerate(ours) if numbered.match(g["m_goalName"])), len(ours))
    # The server finds the step a zone asks for as "Goal 3" by place when no step has that name or name hash
    # (VanillaGoalNames); steps added in front would move it, so those steps keep it by its hash.
    by_place = {k: n for k, n in ((k, "Goal" if k == 0 else f"Goal {k}") for k in range(known))
                if n in asked and not any(g["m_goalName"] == n or g.get("m_goalNameID") == ki_hash(n) for g in ours)}
    for n in by_place.values():
        state["ids"].add(ki_hash(n))
    step_goal, built = {}, []
    for i, step in enumerate(steps):
        g = mapping.get(i)
        if g is None and grow:
            g = new_goal(step, i, kinds[i], quest, world, strings, near, problems, ctx_of.get(i), state)
            while g["m_goalName"] in taken:
                g["m_goalName"] += "b"
            taken.add(g["m_goalName"])
            changes.append(f"added step {i + 1}: {step['text']} -> {g['m_goalName']} ({kinds[i].lower()}"
                           f"{', ' + g['m_destinationZone'] if g['m_destinationZone'] else ''}"
                           f"{', volume ' + g['m_proximityTag'] if g.get('m_proximityTag') else ''}"
                           f"{', ' + g['m_personaName'] if g.get('m_personaName') else ''}"
                           f"{', ' + g['m_npcAdjectives'][0] if g.get('m_npcAdjectives') else ''})")
        if g is not None:
            if g.get("m_destinationZone"):
                near.append(g["m_destinationZone"])
            step_goal[i] = g
            if all(g is not b for b in built):
                built.append(g)
    for g in ours:  # ours the wiki has no step for: kept after the step they followed
        if any(g is b for b in built):
            continue
        k = ours.index(g)
        at = next((n + 1 for n, b in enumerate(built) if k > 0 and b is ours[k - 1]), 0)
        built.insert(at, g)
        problems.append(f"our step '{g['m_goalName']}' ({our_kind(g).lower()}: {', '.join(our_targets(g, world, strings)[:2])}) "
                        f"has no wiki step; kept")

    table = page.get("strings") or ""
    keyed = total = 0
    # Lines the wiki places are taken out of wherever the old data had them (Wizard404's guessed spots).
    said = set()
    for where, lines in placed.items():
        # Only lines that get a step of ours: a section with none is not written, and taking Wizard404's copy out lost
        # This War of Mind's "THE NOTHING REJECTS THE EVERYTHING!" and the Spiral Leaders' talk.
        if isinstance(where, int) and where not in step_goal and not any(k < where for k in step_goal):
            continue
        for l in lines:
            said.add(norm(l["text"]))
            k = strings.quest_key(table, l["text"]) if table else ""
            if k:
                said.add(norm(k))
    for holder in [quest] + list(built):
        dl = holder.get("m_dialogList") or {}
        for d in dl.get("m_dialogs") or []:
            d["m_dialogEntries"] = [e for e in d.get("m_dialogEntries") or []
                                    if norm(e.get("m_dialog")) not in said and norm(strings.all.get(e.get("m_dialog") or "", "")) not in said]
        if dl:
            dl["m_dialogs"] = [d for d in dl.get("m_dialogs") or [] if d["m_dialogEntries"]]
        # Wizard404's "Hyperlink" dialogs, played as a step's result: lines the wiki now places where they are said
        # (Phileas's lab lines came again after her talk in Mind Over Political Matters).
        res = (holder.get("m_completeResults") or {}).get("m_results")
        if res:
            seen = lambda e: norm(e.get("m_dialog")) in said or norm(strings.all.get(e.get("m_dialog") or "", "")) in said
            kept = [r for r in res if "ResActorDialog" not in r.get("$type", "")
                    or not all(seen(e) for e in ((r.get("m_dialog") or {}).get("m_dialogEntries") or [{}]))]
            if len(kept) < len(res):
                changes.append(f"step '{holder.get('m_goalName', 'quest')}': {len(res) - len(kept)} result dialog(s) "
                               f"the wiki's dialog already says taken out")
                holder["m_completeResults"]["m_results"] = kept
    zones_here = sorted(world.mentions[code]["zones"]) + near
    mapped = {id(g) for g in step_goal.values()}
    spread = []  # (our step, lines): a wiki step's later sections on our steps the wiki has no step for, right after it
    for where, sections in parts.items():
        g = step_goal.get(where)
        if g is None or len(sections) < 2:
            continue
        k = next(n for n, b in enumerate(built) if b is g)
        followers = []
        for b in built[k + 1:]:
            if id(b) in mapped:
                break
            followers.append(b)
        if not followers:
            continue
        moved = sections[1:len(followers) + 1]
        if len(sections) > len(followers) + 1:  # more sections than steps: the rest stay with the last
            moved[-1] = [l for sec in sections[len(followers):] for l in sec]
        placed[where] = sections[0]
        for b, sec in zip(followers, moved):
            spread.append((b, sec))
            changes.append(f"dialog for wiki step {where + 1} ({len(sec)} lines) said at our step '{b['m_goalName']}' after it")
    def step_spot(holder, zone):
        # "Goal 3", or "3_WizardQuestGoals00000208": A Tun of Tunnel Trouble's step 3 is done in its volume
        # WL-HOPE-ENC-001-Goal03, by the second room's fight, not at the Tunnel's door.
        number = re.match(r"Goal\s*(\d+)", holder["m_goalName"]) or re.match(r"(\d+)_", holder["m_goalName"])
        by_number = next((at for (z, v), at in world.volume_at.items() if z == zone and code in v and number
                          and goal_number(v) == int(number.group(1))), None)
        return world.volume_at.get((zone, holder.get("m_proximityTag") or "")) or by_number or (
            world.start_at.get(zone) if holder.get("m_goalType") == "GOAL_TYPE_WAYPOINT" else None)

    for where, lines in list(placed.items()) + [(b, sec) for b, sec in spread]:
        if not lines:
            continue
        holder = where if isinstance(where, dict) else quest if where in ("Prep", "Underway", "Complete") else step_goal.get(where)
        if holder is None:  # a section for a step we do not have: the step before it says it
            prev = max((k for k in step_goal if k < where), default=None)
            if prev is not None:
                holder = step_goal[prev]
                lines = [l for l in placed.get(prev, [])] + lines
                placed[prev] = lines
        if holder is None:
            problems.append(f"dialog for step {where + 1} ({len(lines)} lines) has no step of ours to go to")
            continue
        entries = []
        for l in lines:
            e, has_key = line_entry(l, quest, world, strings, table, places_in("" if isinstance(where, dict) else ctx_of.get(where, "")), zones_here)
            entries.append(e)
            keyed += has_key
            total += 1
        if holder is not quest:  # said where the step completes: its speakers there, in that room
            zone = holder.get("m_zoneTag") or holder.get("m_destinationZone") or ""
            # The step's spot; a step done on entering the zone happens where the player comes in.
            spot = step_spot(holder, zone)
            if spot is None and holder.get("m_goalType", "").startswith("GOAL_TYPE_BOUNTY"):
                # A fight has no spot of its own: it is where the step before it in this zone took the wizard. Else A Tun
                # of Tunnel Trouble's third-room fight filmed Krokodile Dundara by the Tunnel's door.
                k = next((n for n, b in enumerate(built) if b is holder), 0)
                spot = next((step_spot(b, zone) for b in reversed(built[:k]) if (b.get("m_zoneTag") or b.get("m_destinationZone")) == zone
                             and step_spot(b, zone) is not None), None)
            moved = world.room_copies(entries, zone, spot)
            if moved:
                changes.append(f"dialog at '{holder['m_goalName']}': {moved} lines spoken by the copies standing there")
            aimed = world.aim(entries, zone, spot, holder)
            if aimed:
                changes.append(f"dialog at '{holder['m_goalName']}': {aimed} lines get a camera shot on their speaker")
        set_dialog(holder, where if holder is quest else "Completion", entries)
    if total:
        changes.append(f"dialog: {total} lines placed ({keyed} with the game's own string key)")
    have = {g["m_goalName"] for g in built} | {g.get("m_goalNameID") for g in built}
    lost = [n for n in world.mentions[code]["goals"]
            if n and n not in have and ki_hash(n) not in have and not re.match(r"^Goal(?: \d+)?$", n)]
    if lost:
        problems.append(f"the zones also ask for steps no step of ours is: {', '.join(lost)} (their doors or objects "
                        f"wait on them)")
    if not placed.get("Prep"):
        problems.append("the wiki gives no offer dialog; the quest's own offer is kept")

    if [id(b) for b in built] != [id(o) for o in ours]:
        for k, n in by_place.items():
            if built.index(ours[k]) != k:
                ours[k]["m_goalNameID"] = ki_hash(n)
                changes.append(f"our step '{ours[k]['m_goalName']}' keeps the game's name '{n}' by its hash")
        quest["m_goals"] = built
        names = [b["m_goalName"] for b in built]
        quest["m_startGoals"] = names[:1]
        quest["m_goalLogic"] = [{"m_goalsAND": [n], "m_goalsOR": [], "m_goalsToAdd": names[k + 1:k + 2],
                                 "m_completeQuest": k == len(names) - 1, "m_requiredORCount": 1} for k, n in enumerate(names)]

    # The quest before this one, where the wiki says so on both pages (this one's "previous", that one's "next") and ours
    # names another: Up in the Sky, It's a Bird! asked for Hope Springs' The Only Way Out is Under, where the wiki has the
    # Outback's quest before it. It started with Kingsland's first quest, and the wizard had two main quests at once.
    if "Main" in (page.get("type") or ""):
        by_title = world.page_by_title
        # A "next" entry can carry the quest's kind, cut in two at its comma: "There and Outback Again (Mainline Quest",
        # "continues storyline)". Only the title before the bracket counts.
        def nexts(p):
            return {re.sub(r"\s*\(.*$", "", n).strip() for n in p.get("next") or []}
        agreed = [by_title[t]["code"] for t in page.get("prev") or []
                  if t in by_title and page["title"] in nexts(by_title[t])]
        reqs = [r for r in ((quest.get("m_requirements") or {}).get("m_requirements") or [])
                if r.get("m_questName") and r.get("m_entryName") == "Complete"]
        if len(agreed) == 1 and len(reqs) == 1 and reqs[0]["m_questName"] != agreed[0]:
            changes.append(f"comes after {agreed[0]}, as the wiki says on both quests' pages (was after {reqs[0]['m_questName']})")
            reqs[0]["m_questName"] = agreed[0]
    return quest, problems, changes


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default="")
    ap.add_argument("--install", action="store_true")
    ap.add_argument("--game", default=r"D:\Wizard101\Data\GameData")
    ap.add_argument("--server", default=convert.DEFAULT_SERVER)
    # The quests to start from (the ones before an earlier fill), else the server's own.
    ap.add_argument("--from", dest="source", default="")
    args = ap.parse_args()
    t0 = time.time()

    pages = every = [p for p in json.load(open(os.path.join(REPO, "quests.json"), encoding="utf-8")) if p.get("code")]
    only = {c.strip() for c in args.only.split(",") if c.strip()}
    if only:
        pages = [p for p in pages if p["code"] in only]
    log(f"{len(pages)} wiki quests matched to ours")
    strings = Strings(args.game)
    log("Reading the game's quest list ...")
    game_quests = csr_quests(args.game)
    pages = [p for p in pages if p["code"] not in game_quests]
    log(f"  {len(game_quests)} quests come from the game's own files; {len(pages)} left to fill")
    convert.NPCS = convert.Npcs(args.server, [])
    world = World(args.server, strings, args.game)
    world.page_by_title = {p["title"]: p for p in every}
    right, wrong = World(args.server, strings, args.game).infer_voices(every, strings, hide=0.3)
    log(f"  voice numbering check: {right} of {right + wrong} known lines hidden and guessed back right")
    world.infer_voices(every, strings)
    log(f"  {len(world.inferred)} more lines get a voice file from their speaker's numbering")

    server_dir = os.path.join(args.server, "spiraldb-extra", "QuestTemplates")
    out_dir = os.path.join(REPO, "filled")
    os.makedirs(out_dir, exist_ok=True)
    report, written = [], []
    for n, page in enumerate(pages, 1):
        code = page["code"]
        src = os.path.join(args.source or server_dir, f"questtemplates_{code}.json")
        if not os.path.exists(src):
            src = os.path.join(MERGE_QUESTS, f"questtemplates_{code}.json")
        if not os.path.exists(src):
            report.append(f"{code} '{page['title']}': no quest file of ours")
            continue
        raw = open(src, encoding="utf-8").read()
        quest = json.loads(raw)
        quest = quest[0] if isinstance(quest, list) else quest
        try:
            new, problems, changes = fill(json.loads(json.dumps(quest)), page, world, strings)
        except Exception as e:  # one quest failing is reported; the rest go on
            report.append(f"{code} '{page['title']}': FAILED {type(e).__name__}: {e}")
            continue
        if new is None or not changes:
            if problems:
                report.append(f"{code} '{page['title']}': unchanged; " + "; ".join(problems))
            continue
        with open(os.path.join(out_dir, f"questtemplates_{code}.json"), "w", encoding="utf-8", newline="") as fh:
            fh.write(json.dumps(new, indent=2, ensure_ascii=False) + "\n")
        written.append(code)
        report.append(f"{code} '{page['title']}' ({len(page['goals'])} wiki steps, ours had {len(logic_order(quest))}):")
        report += [f"    {c}" for c in changes] + [f"    ? {p}" for p in problems]
        if n % 100 == 0:
            log(f"  {n}/{len(pages)} quests")

    with open(os.path.join(REPO, "fill-report.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"{len(written)} quests filled in (files in {out_dir}).\n\n" + "\n".join(report) + "\n")
    log(f"{len(written)} quests filled in; report: {os.path.join(REPO, 'fill-report.txt')}")

    if args.install and written:
        stamp = time.strftime("%Y-%m-%d-%H%M")
        backup = os.path.join(args.server, f"backup-{stamp}-before-repository-fill")
        for label, folder in (("server", server_dir), ("merge", MERGE_QUESTS)):
            os.makedirs(os.path.join(backup, label), exist_ok=True)
            for code in written:
                dst = os.path.join(folder, f"questtemplates_{code}.json")
                if os.path.exists(dst):
                    shutil.copy2(dst, os.path.join(backup, label))
                    shutil.copy2(os.path.join(out_dir, f"questtemplates_{code}.json"), dst)
        log(f"Installed {len(written)} quests into both quest folders; originals in {backup}. Restart the server.")
    log(f"Done in {time.time() - t0:.0f}s")


if __name__ == "__main__":
    main()
