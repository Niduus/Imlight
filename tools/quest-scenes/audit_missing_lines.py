r"""
Quests from Empyrea on whose game text lines never play (Copyright (C) 2026 Niduus, AGPL like the rest of Imlight).

Each quest has a text file of its own in the game (Root.wad Locale/en-US/WizQst<id>.lang). A spoken line of it counts as
played when the quest names its key, writes its text out (any quest, for lines long enough to be unique), or a zone
file names its key (cutscenes). Tables named by more
than one quest file are skipped (shared, so whose line it is is unknown).

Usage: python audit_missing_lines.py <quest-rebuild folder> <QuestTemplates folder> <zone-keys.json> <out.txt>
zone-keys.json: {key: [where]} of every WizQst key the zone wads name.
"""
import sys, glob, json, re, collections
sys.path.insert(0, sys.argv[1]); import rebuild
t = rebuild.lang_tables()
zone = json.load(open(sys.argv[3]))
KEY = re.compile(r'(WizQst[0-9A-F]+)_(\d+)')
ERA = re.compile(r'^(EM|EMS|KM|LM|NV|WL|SL|AH|DM)-|PreEM|MidEM|PostEM|KARA|PreLM|PostLM|PreNV|PostNV|PreWL|PostWL|PreSL|PostSL|SELE|PreAH|PostAH|MS-CAT')
used = collections.defaultdict(set); owners = collections.defaultdict(set); files = {}
for f in glob.glob(sys.argv[2] + '/*.json'):
    q = f.replace('\\', '/').split('questtemplates_')[1][:-5]; s = open(f, encoding='utf-8').read(); files[q] = s
    for tb, n in KEY.findall(s): used[tb].add(int(n)); owners[tb].add(q)
for k in zone:
    tb, n = KEY.match(k).groups(); used[tb].add(int(n))
spoken = lambda s: not (len(s) <= 40 and not re.search(r'[.!?,*]', s))
norm = lambda x: re.sub(r'#-?\d+:[^#]*#|[^a-z0-9]', '', x.lower())
flat = {q: norm(json.dumps(json.loads(s), ensure_ascii=False)) for q, s in files.items()}
everywhere = '|'.join(flat.values())  # a stray key can tie a table to the wrong quest (KM-GUTEN-MAIN-003 names a DM-GRAVE line)
rows = []
for q, s in files.items():
    if not ERA.search(q): continue
    tabs = {tb for tb, _ in KEY.findall(s) if owners[tb] == {q}}
    miss = [(tb, n) for tb in sorted(tabs) for n, x in sorted(t.get(tb, {}).items())
            if n not in used[tb] and spoken(x) and norm(x)[:50] not in flat[q]
            and not (len(norm(x)) >= 25 and norm(x)[:50] in everywhere)]
    have = sum(1 for tb in tabs for n in used[tb] if spoken(t.get(tb, {}).get(n, '')))
    if miss: rows.append((q, have, miss))
rows.sort(key=lambda r: -len(r[2]))
print(f'{sum(1 for q in files if ERA.search(q))} quests in scope; {len(rows)} miss lines; {sum(len(r[2]) for r in rows)} lines missing')
print('none played at all:', sum(1 for r in rows if r[1] == 0), 'quests,', sum(len(r[2]) for r in rows if r[1] == 0), 'lines')
with open(sys.argv[4], 'w', encoding='utf-8') as f:
    for q, have, miss in rows:
        f.write(f'{q}\thas {have}\tmissing {len(miss)}\n')
        for tb, n in miss: f.write(f'\t{tb}_{n:08d}\t{t[tb][n][:120]}\n')
