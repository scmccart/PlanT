#!/usr/bin/env python3
"""Summarise run_heur_six_<world>.txt against the forward oracle recorded in run_six_tie0.txt.

Usage: summ_six.py <dir> [world...]
"""
import os
import re
import sys
from collections import defaultdict

S = sys.argv[1]
worlds = sys.argv[2:] or ["blocks", "courier", "keys", "kitchen", "lumberjack", "smith"]
best = {}
for line in open(f"{S}/run_six_tie0.txt"):
    m = re.match(r"ROW (\S+) \| (.*?) \| best=(\S+) \|", line)
    if m:
        b = re.match(r"Some\((\d+)\)", m.group(3))
        best[(m.group(1), m.group(2))] = int(b.group(1)) / 1000 if b else None

tot = defaultdict(lambda: defaultdict(float))
hdr = f"{'world':11} {'heur':6} tie  solvable solved optimal  wrong  impossible proved  nodes(common)  ms(common)  ms(all)"
print(hdr)
for w in worlds:
    path = f"{S}/{os.environ.get("PREFIX", "run_heur_six_")}{w}.txt"
    if not os.path.exists(path):
        continue
    rows = defaultdict(dict)
    for line in open(path):
        m = re.match(r"HEUR (\S+) \| (.*?) \| mode=(\d) heur=(\w+) tie=(\d) \| cost=(\S+) nodes=(\d+) us=(\d+) valid=(\w+)", line)
        if m:
            _, g, mode, heur, tie, cost, nodes, us, valid = m.groups()
            rows[(heur, tie)][g] = (cost, int(nodes), int(us), valid == "true")
    cfgs = sorted(rows)
    goals = [g for g in rows[cfgs[0]] if all(g in rows[c] for c in cfgs)]
    solv = [g for g in goals if best.get((w, g)) is not None]
    imp = [g for g in goals if (w, g) in best and best[(w, g)] is None]
    common = [g for g in solv if all(not rows[c][g][0].startswith("FAIL") for c in cfgs)]
    for c in cfgs:
        r = rows[c]
        solved = [g for g in solv if not r[g][0].startswith("FAIL")]
        opt = sum(1 for g in solved if abs(float(r[g][0]) - best[(w, g)]) < 1e-9)
        # A plan for a goal the oracle calls impossible, or an invalid plan, is a wrong answer.
        wrong = sum(1 for g in imp if not r[g][0].startswith("FAIL")) + sum(1 for g in goals if not r[g][3])
        proved = sum(1 for g in imp if r[g][0] == "FAIL:SearchExhausted")
        falsely = sum(1 for g in solv if r[g][0] == "FAIL:SearchExhausted")
        nc = sum(r[g][1] for g in common)
        mc = sum(r[g][2] for g in common) / 1000
        ma = sum(r[g][2] for g in goals) / 1000
        print(f"{w:11} {c[0]:6} {c[1]:3}  {len(solv):8} {len(solved):6} {opt:7} {wrong:6}  {len(imp):10} {proved:6}  {nc:13} {mc:11.1f} {ma:8.0f}" + (f"   EXHAUSTED-BUT-SOLVABLE {falsely}" if falsely else ""))
        t = tot[c]
        for k, v in (("solv", len(solv)), ("solved", len(solved)), ("opt", opt), ("wrong", wrong), ("imp", len(imp)), ("proved", proved), ("nc", nc), ("mc", mc), ("ma", ma), ("falsely", falsely)):
            t[k] += v
    print(f"   goals {len(goals)}, solved by every configuration {len(common)}")
for c, t in sorted(tot.items()):
    print(f"{'ALL':11} {c[0]:6} {c[1]:3}  {int(t['solv']):8} {int(t['solved']):6} {int(t['opt']):7} {int(t['wrong']):6}  {int(t['imp']):10} {int(t['proved']):6}  {int(t['nc']):13} {t['mc']:11.1f} {t['ma']:8.0f}   exhausted-but-solvable {int(t['falsely'])}")
