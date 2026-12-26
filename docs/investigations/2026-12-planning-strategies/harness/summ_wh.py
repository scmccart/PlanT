#!/usr/bin/env python3
"""Warehouse worlds: one row per goal, one column per configuration, as cost/nodes/ms."""
import re
import sys
from pathlib import Path

S = Path(__file__).parent.parent / "results"
bw = re.compile(r"^HEUR \S+ \| (.*?) \| .*? \| cost=(\S+) nodes=(\d+) us=(\d+)")
fw = re.compile(r"^FWDS \S+ \| (.*?) \| h=(\S+) \| cost=(\S+) exp=(\d+) .*? us=(\d+) ground_us=(\d+)")


def cell(cost, nodes, ms):
    c = {"FAIL:IterationLimitReached": "limit", "FAIL:TimeoutReached": "timeout", "FAIL:SearchExhausted": "IMPOSSIBLE",
         "FAIL:exhausted": "IMPOSSIBLE", "FAIL:unreachable": "IMPOSSIBLE", "FAIL:limit": "limit", "FAIL:timeout": "timeout"}.get(cost, cost)
    return f"{c}/{nodes}/{ms:.1f}"


for n in sys.argv[1:] or ["10", "100", "300"]:
    cols = {}
    for name, f in (("back", f"run_wh_back_warehouse-{n}.txt"), ("back+decl", f"run_wh_backinv_warehouse-{n}.txt")):
        p = S / f
        cols[name] = {m.group(1): cell(m.group(2), m.group(3), int(m.group(4)) / 1000) for l in (p.read_text().splitlines() if p.exists() else []) if (m := bw.match(l))}
    for name, f in (("fwd", f"run_wh_fwd_warehouse-{n}.txt"), ("fwd+detect", f"run_wh_fwdsym_warehouse-{n}.txt")):
        p = S / f
        for l in (p.read_text().splitlines() if p.exists() else []):
            m = fw.match(l)
            if m:
                cols.setdefault(f"{name} {m.group(2)}", {})[m.group(1)] = cell(m.group(3), m.group(4), (int(m.group(5)) + int(m.group(6))) / 1000)
    goals = list(next(iter(cols.values())).keys()) if cols else []
    print(f"== warehouse-{n}  (cost / nodes or expansions / ms, forward ms include grounding)")
    print("  " + " | ".join(["goal".ljust(48)] + [c.ljust(20) for c in cols]))
    for g in goals:
        print("  " + " | ".join([g.ljust(48)] + [cols[c].get(g, "-").ljust(20) for c in cols]))
