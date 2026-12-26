#!/usr/bin/env python3
"""Summarise the forward-search spike against the backward bundle.

Usage: summ_fwd.py <fwd tag: base1|flat> [worlds...]
Reference cost per goal: forward blind (uniform cost over the same ground actions), cross-checked
against the naive oracle's best= column and the backward result where those exist."""
import re
import statistics as st
import sys
from pathlib import Path

S = Path(__file__).parent.parent / "results"
tag = sys.argv[1]
fw = re.compile(r"^FWDS (\S+) \| (.*?) \| h=(\S+) \| cost=(\S+) exp=(\d+) evals=(\d+) created=(\d+) us=(\d+) ground_us=(\d+) relax_us=(\d+) acts=(\d+) facts=(\d+)")
bw = re.compile(r"^HEUR (\S+) \| (.*?) \| mode=2 heur=hfast tie=1 \| cost=(\S+) nodes=(\d+) us=(\d+)(?:.*? best=(\S+))?")

for w in sys.argv[2:] or ["m", "l", "xl"]:
    f = {}
    for l in (S / f"run_fwd_{tag}_tactics-{w}.txt").read_text().splitlines():
        m = fw.match(l)
        if m:
            f[(m.group(2), m.group(3))] = m
    bfile = S / (f"run_dist_base1_ground_tactics-{w}.txt" if tag.startswith("base1") else f"run_fast_tactics-{w}.txt")
    b = {m.group(2): m for l in bfile.read_text().splitlines() if (m := bw.match(l))}
    goals = sorted({g for g, _ in f}, key=lambda g: (len(g.split(", ")), g))
    ref = {g: float(f[(g, "blind")].group(4)) for g in goals if not f[(g, "blind")].group(4).startswith("FAIL")}
    any_ = next(iter(f.values()))
    gus = [int(m.group(9)) / 1000 for m in f.values()]
    print(f"== tactics-{w} [{tag}]: {len(goals)} goals, {any_.group(11)} ground actions, {any_.group(12)} dynamic facts, grounding ms med {st.median(gus):.2f} worst {max(gus):.1f}; blind solved {len(ref)}")
    # Disagreements between the three independent cheapest costs.
    bad = [g for g in goals if g in ref and g in b and b[g].group(6) not in (None, "?") and abs(float(b[g].group(6)) - ref[g]) > 1e-9]
    bad2 = [g for g in goals if g in ref and g in b and not b[g].group(3).startswith("FAIL") and abs(float(b[g].group(3)) - ref[g]) > 1e-9]
    print(f"   forward blind vs naive oracle: {len(bad)} differ; vs backward cost: {len(bad2)} differ {bad2[:3]}")
    for k in (1, 2, 3):
        gs = [g for g in goals if len(g.split(", ")) == k]
        if gs and b:
            bs = [g for g in gs if g in b]
            solved = [g for g in bs if not b[g].group(3).startswith("FAIL")]
            ms = [int(b[g].group(5)) / 1000 for g in bs]
            print(f"  {k} obj backward     solved {len(solved)}/{len(gs)} (ran {len(bs)})  nodes med {st.median(int(b[g].group(4)) for g in bs):.0f} worst {max(int(b[g].group(4)) for g in bs)}  ms med {st.median(ms):.2f} worst {max(ms):.1f}")
        for h in ("blind", "hmax", "hadd"):
            rows = [f[(g, h)] for g in gs]
            solved = [m for m in rows if not m.group(4).startswith("FAIL")]
            cheap = [m for m in solved if m.group(2) in ref and abs(float(m.group(4)) - ref[m.group(2)]) < 1e-9]
            ratio = [float(m.group(4)) / ref[m.group(2)] for m in solved if m.group(2) in ref and ref[m.group(2)] > 0]
            ms = [int(m.group(8)) / 1000 for m in rows]
            exp = [int(m.group(5)) for m in rows]
            tot = [(int(m.group(8)) + int(m.group(9))) / 1000 for m in rows]
            extra = f"  cost/best mean {st.mean(ratio):.2f} worst {max(ratio):.2f}" if ratio and len(cheap) < len(solved) else ""
            print(f"  {k} obj forward {h:<5} solved {len(solved)}/{len(gs)} cheapest {len(cheap)}/{len(solved)}  expanded med {st.median(exp):.0f} worst {max(exp)}  search ms med {st.median(ms):.2f} worst {max(ms):.1f}  with grounding med {st.median(tot):.2f} worst {max(tot):.1f}{extra}")
