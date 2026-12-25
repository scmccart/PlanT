#!/usr/bin/env bash
# run-chunk.sh <binary> <test> <label> <base> <n> <iters>   -- one capped chunk, with kill->skip->retry
set -u
S=$AUDIT/sound
C=$AUDIT/bin/capped
bin=$1; test=$2; label=$3; base=$4; n=$5; iters=$6
log=$S/logs/$label-base$base.log
[ -f "$log" ] && exit 0
touch $S/logs/skip.txt
for attempt in 1 2 3 4 5; do
  rm -f $S/findings/progress-*
  AUDIT_SKIP=$(paste -sd, $S/logs/skip.txt) AUDIT_OUT=$S/findings AUDIT_N=$n AUDIT_BASE=$base AUDIT_THREADS=2 AUDIT_ITERS=$iters \
    $C 2G $bin --ignored --nocapture --exact $test > $log.part 2>&1
  rc=$?
  if [ $rc -ne 137 ]; then mv $log.part $log; echo "$label base $base rc=$rc" >> $S/logs/queue.txt; exit 0; fi
  for f in $S/findings/progress-*; do
    note=$(cat $f); echo "KILLED-BY-2G-CAP $label base=$base iters=$iters: $note" >> $S/logs/killed.txt
    echo "$note" | sed -n 's/^seed \([0-9]*\).*/\1/p' >> $S/logs/skip.txt
  done
done
echo "$label base $base GAVE UP" >> $S/logs/queue.txt
