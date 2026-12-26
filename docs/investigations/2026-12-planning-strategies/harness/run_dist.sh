#!/usr/bin/env bash
# Distance-priced moves: MoveTo priced by distance through the host cost callback, backward search.
# Configurations: once   = priced once when the step is chosen (today's rule), estimate uses the least move cost
#                 again  = priced again under every new node's bindings, same estimate
#                 ground = priced again, and the estimate asks the callback for every ground move
# The naive forward oracle runs with `ground` only; the other two are compared against its best= column.
#
# Usage: BIN=<built heur test binary> CAPPED=<path to capped> OUT=<output folder> run_dist.sh <move base cost> [tag]
# The runs behind results/run_dist_base1_* used: run_dist.sh 1 _base1
set -u
HERE=$(cd "$(dirname "$0")" && pwd)
INV=$(dirname "$HERE")
: "${BIN:?set BIN to the built heur test binary}"
: "${CAPPED:?set CAPPED to the capped script (see the planner audit harness)}"
OUT=${OUT:-$PWD}
BASE=${1:-0}; TAG=${2:-}
export MOVEBASE=$BASE
for w in m l xl; do
  goals=$(cat "$INV/goals/tactics-$w.txt")
  flimit=30000; [ "$w" = xl ] && flimit=3000
  WORLD=$INV/worlds/tactics-$w.plant GOALS="$goals" HEURS=hfast TIES=1 MODES=2 CAP=20000 DISTCOST=1 REPRICE=0 \
    "$CAPPED" 2G "$BIN" heur --exact --nocapture > "$OUT/run_dist${TAG}_once_tactics-$w.txt" 2>&1
  WORLD=$INV/worlds/tactics-$w.plant GOALS="$goals" HEURS=hfast TIES=1 MODES=2 CAP=20000 DISTCOST=1 REPRICE=1 \
    "$CAPPED" 2G "$BIN" heur --exact --nocapture > "$OUT/run_dist${TAG}_again_tactics-$w.txt" 2>&1
  WORLD=$INV/worlds/tactics-$w.plant GOALS="$goals" HEURS=hfast TIES=1 MODES=2 CAP=20000 DISTCOST=1 REPRICE=1 RELAXGROUND=1 FWD=1 FLIMIT=$flimit \
    "$CAPPED" 3G "$BIN" heur --exact --nocapture > "$OUT/run_dist${TAG}_ground_tactics-$w.txt" 2>&1
  echo "done $w"
done
