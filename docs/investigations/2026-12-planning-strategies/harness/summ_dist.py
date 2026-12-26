#!/usr/bin/env python3
"""Summarise the DISTCOST spike: run_dist_{once,again,ground}_tactics-<w>.txt against the forward
oracle's best= column in the ground file, plus the flat-cost baseline in run_fast_tactics-<w>.txt."""
import re
import statistics as st
import sys
from pathlib import Path

import os
S = Path(__file__).parent.parent / "results"
TAG = os.environ.get("TAG", "")
line = re.compile(r"^HEUR (\S+) \| (.*?) \| mode=(\d) heur=(\S+) tie=(\d) \| cost=(\S+) nodes=(\d+) us=(\d+)(?:.*? best=(\S+))?")


def rows(path, heur="hfast", tie="1", mode="2"):
    out = {}
    if not path.exists():
        return out
    for l in path.read_text().splitlines():
        m = line.match(l)
        if m and m.group(4) == heur and m.group(5) == tie and m.group(3) == mode:
            out[m.group(2)] = (m.group(6), int(m.group(7)), int(m.group(8)), m.group(9))
    return out


for w in sys.argv[1:] or ["m", "l", "xl"]:
    ground = rows(S / f"run_dist{TAG}_ground_tactics-{w}.txt")
    best = {g: float(v[3]) for g, v in ground.items() if v[3] not in (None, "?")}
    print(f"== tactics-{w}: {len(ground)} goals, oracle answered {len(best)}")
    cfgs = [("flat", rows(S / f"run_fast_tactics-{w}.txt")), ("once", rows(S / f"run_dist{TAG}_once_tactics-{w}.txt")),
            ("again", rows(S / f"run_dist{TAG}_again_tactics-{w}.txt")), ("ground", ground)]
    for k in (1, 2, 3):
        for name, r in cfgs:
            gs = [g for g in r if len(g.split(", ")) == k]
            if not gs:
                continue
            solved = [g for g in gs if not r[g][0].startswith("FAIL")]
            nodes = [r[g][1] for g in gs]
            ms = [r[g][2] / 1000 for g in gs]
            line_ = f"  {k} obj {name:<6} solved {len(solved)}/{len(gs)} nodes med {st.median(nodes):.0f} worst {max(nodes)}  ms med {st.median(ms):.2f} worst {max(ms):.1f}"
            if name != "flat":
                known = [g for g in solved if g in best]
                cheap = [g for g in known if abs(float(r[g][0]) - best[g]) < 1e-9]
                ratio = [float(r[g][0]) / best[g] for g in known if best[g] > 0]
                line_ += f"  cheapest {len(cheap)}/{len(known)}"
                if ratio:
                    line_ += f"  cost/best mean {st.mean(ratio):.2f} worst {max(ratio):.2f}"
                below = [g for g in known if float(r[g][0]) < best[g] - 1e-9]
                if below:
                    line_ += f"  BELOW ORACLE {len(below)}"
            print(line_)
