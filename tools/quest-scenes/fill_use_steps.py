r"""
Things to use that were logged as "go to" steps get their use step back (Copyright (C) 2026 Niduus, AGPL like the rest of
Imlight).

Wizard404 kept a multi-object use step (three house fires in Catmandu, MS-CAT-MAIN-003) as one use step and logged the
other objects as "go to the zone" steps, which finish the moment the wizard is there. A use step naming N numbered
objects that is followed by exactly N-1 whole-zone "go to" steps in its zone gets those turned into copies of the use step
(names kept, so saved progress still matches). Quests from the game's own files are left alone.

Usage: python fill_use_steps.py [--write]   (run from the Server folder; also writes the repo copy)
"""
import json,glob,os,re,sys,copy
S='spiraldb-extra/QuestTemplates/'; R='../imlight-merge/data/spiraldb/QuestTemplates/'
write='--write' in sys.argv
t=lambda g:g['$type'].split(',')[0].split('.')[-1]
def whole_zone(g):
    return t(g)=='WaypointGoalTemplate' and not (g.get('m_proximityTag') or '') and (g.get('m_zoneTag') or '')==(g.get('m_destinationZone') or '') and g.get('m_zoneTag')
def stems(g):
    s={}
    for x in g.get('m_clientTags') or []:
        m=re.fullmatch(r'(.*?)(\d+)',x or '')
        if m: s.setdefault(m.group(1),set()).add(x)
    return max((len(v) for v in s.values()),default=0)
hits=[]
# shortcut: reads the game-quests dry run (missing --replace --only .) from a scratch folder; point it at that tool's out folder when rerun.
gq=set(os.path.basename(x)[15:-5] for x in glob.glob('C:/Users/samue/AppData/Local/Temp/claude/s/671307945848/scratchpad/gq/missing/QuestTemplates/*.json'))
for p in glob.glob(S+'*.json'):
    if os.path.basename(p)[15:-5] in gq: continue
    q=json.load(open(p,encoding='utf-8-sig')); gs=q['m_goals']; changed=[]
    for i,g in enumerate(gs):
        if not g or t(g) not in ('ScavengeGoalTemplate','UsageGoalTemplate') or stems(g)<2: continue
        # one whole-zone "go to" per other object (three fires: the first is the use step, two more were logged as go-tos)
        n=stems(g)-1; nxt=gs[i+1:i+1+n]
        if n<2 or len(nxt)<n or not all(x and whole_zone(x) and x['m_zoneTag']==g.get('m_destinationZone') for x in nxt): continue
        if i+1+n<len(gs) and gs[i+1+n] and whole_zone(gs[i+1+n]): continue
        for j in range(i+1,i+1+n):
            new=copy.deepcopy(g); new['m_goalName']=gs[j]['m_goalName']; new['m_goalNameID']=gs[j].get('m_goalNameID',0)
            changed.append(gs[j]['m_goalName']); gs[j]=new
    if changed:
        hits.append((os.path.basename(p)[15:-5],changed))
        if write:
            for d in (S,R):
                f=d+os.path.basename(p)
                if d==S or os.path.exists(f): json.dump(q,open(f,'w',encoding='utf-8'),indent=2,ensure_ascii=False)
print(len(hits))
for h in hits: print(h)
