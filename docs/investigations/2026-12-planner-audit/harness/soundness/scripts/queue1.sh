#!/usr/bin/env bash
S=$AUDIT/sound
cd $S/rust
R=$S/bin/sweep-release-baseline; D=$S/bin/sweep-debug-baseline
for b in 0 10000 20000 30000; do $S/bin/run-chunk.sh $R soundness_sweep sound-release $b 10000 1500; done
for b in 100000 102000; do $S/bin/run-chunk.sh $D soundness_sweep sound-debug $b 2000 1500; done
for b in 0 1000; do $S/bin/run-chunk.sh $R goal_order_invariance_sweep goalorder-release $b 1000 1000; done
$S/bin/run-chunk.sh $R hash_order_dependence_probe hashprobe-release 0 3000 1000
$S/bin/run-chunk.sh $R renaming_dependence_probe renameprobe-release 0 4000 1000
for b in 40000 50000 60000 70000 80000 90000; do $S/bin/run-chunk.sh $R soundness_sweep sound-release $b 10000 1500; done
for b in 104000 106000 108000; do $S/bin/run-chunk.sh $D soundness_sweep sound-debug $b 2000 1500; done
for b in 2000 3000; do $S/bin/run-chunk.sh $R goal_order_invariance_sweep goalorder-release $b 1000 1000; done
echo QUEUE1-DONE >> $S/logs/queue.txt
