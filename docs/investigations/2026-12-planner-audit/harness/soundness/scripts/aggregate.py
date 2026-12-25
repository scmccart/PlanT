import re,glob,sys,ast,collections
def agg(pattern):
    tot=collections.Counter(); hist=collections.Counter(); fails=collections.Counter(); cov=collections.Counter(); files=0; peak=0; skipped=0
    for f in sorted(glob.glob(pattern)):
        t=open(f).read(); files+=1
        m=re.search(r'worlds (\d+) \(rejected by SchemaSet::create: (\d+)\), planner runs (\d+)',t); tot['worlds']+=int(m[1]); tot['rejected']+=int(m[2]); tot['runs']+=int(m[3])
        m=re.search(r'plans (\d+) \(empty/already-satisfied (\d+)\), nodes expanded total (\d+)',t); tot['plans']+=int(m[1]); tot['empty']+=int(m[2]); tot['nodes']+=int(m[3])
        for k,v in ast.literal_eval(re.search(r'plan length histogram (\{.*\})',t)[1]).items(): hist[k]+=v
        for k,v in ast.literal_eval(re.search(r'failures (\{.*\})',t)[1]).items(): fails[k]+=v
        for name,val in re.findall(r'([a-zA-Z+\->= ]+?) (\d+)(?: \||$)', re.search(r'returned-plan coverage: (.*)',t)[1]): cov[name.strip()]+=int(val)
        m=re.search(r'UNSOUND (\d+)  PANICS (\d+)  \(seeds skipped via AUDIT_SKIP: (\d+); peak process RSS (\d+)',t); tot['unsound']+=int(m[1]); tot['panics']+=int(m[2]); skipped+=int(m[3]); peak=max(peak,int(m[4]))
        m=re.search(r'disagreements on returned plans: (\d+)',t)
        if m: tot['checker_disagreements']+=int(m[1])
    print(pattern, 'files',files); print(dict(tot)); print('hist',dict(sorted(hist.items()))); print('fails',dict(fails)); print('coverage',dict(cov)); print('skipped',skipped,'peakRSS',peak)
for p in sys.argv[1:]: agg(p)
