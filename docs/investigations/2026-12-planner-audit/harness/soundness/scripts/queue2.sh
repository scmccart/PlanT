#!/usr/bin/env bash
# Phase 2: scratch planner WITH the audit's fault-injection switch (off unless a test sets it).
S=$AUDIT/sound
C=$AUDIT/bin/capped
export CARGO_TARGET_DIR=/tmp/plant-audit-sound-target
export AUDIT_OUT=$S/findings AUDIT_THREADS=2
cd $S/rust
L=$S/logs
# 0. probes on the UNMODIFIED planner source (rebuilt only because the probe test gained options)
cp $S/planner.rs.orig crates/plant-planner/src/planner.rs; sed -i '/^pub use planner::audit_set_mutation;$/d' crates/plant-planner/src/lib.rs
$C 2G cargo test --offline --release -p plant-planner --test audit_sweep -j 2 --no-run > $L/p2-build-probe.log 2>&1
cp $(grep -o "/tmp/plant-audit-sound-target/release/deps/audit_sweep-[0-9a-f]*" $L/p2-build-probe.log | tail -1) $S/bin/probe-release-baseline
sha256sum crates/plant-planner/src/planner.rs $S/bin/probe-release-baseline > $L/p2-probe-hashes.txt
P=$S/bin/probe-release-baseline
for probe in "45280 1 1500 0" "41627 1 1500 0" "52638 0 1500 0" "57547 1 1500 0" "62211 1 1500 0" "62211 1 1500 1000" "62211 0 1500 1000" "8680 1 20000 1000"; do set -- $probe
  ( AUDIT_BASE=$1 AUDIT_BRANCH=$2 AUDIT_ITERS=$3 AUDIT_TIMEOUT_MS=$4 timeout 200 $C 2G $P --ignored --nocapture --exact memory_probe; echo "exit=$?" ) > $L/p2-memprobe-$1-b$2-t$4.log 2>&1
done
cp $S/planner.rs.mut crates/plant-planner/src/planner.rs; cp $S/lib.rs.mut crates/plant-planner/src/lib.rs
$C 2G cargo test --offline --release -p plant-planner --test audit_mutants --test audit_directed --test audit_unify --test audit_sweep -j 2 --no-run > $L/p2-build-release.log 2>&1
$C 2G cargo test --offline -p plant-planner --test audit_mutants --test audit_directed --test audit_unify -j 2 --no-run > $L/p2-build-debug.log 2>&1
bin() { grep -o "/tmp/plant-audit-sound-target/$1/deps/$2-[0-9a-f]*" $L/p2-build-$1.log | tail -1; }
AUDIT_N=200000 $C 2G $(bin release audit_unify) --nocapture > $L/p2-unify.log 2>&1
$C 2G $(bin debug audit_directed) --include-ignored --nocapture --test-threads 1 > $L/p2-directed-debug.log 2>&1
$C 2G $(bin release audit_directed) --test-threads 1 > $L/p2-directed-release.log 2>&1
( AUDIT_N=8000 AUDIT_ITERS=600 AUDIT_SKIP=$(paste -sd, $L/skip.txt) $C 2G $(bin release audit_mutants) --ignored --nocapture --exact mutants_are_caught; echo "exit=$?" ) > $L/p2-mutants-release.log 2>&1
( AUDIT_N=8000 AUDIT_ITERS=600 AUDIT_SKIP=$(paste -sd, $L/skip.txt) $C 2G $(bin release audit_mutants) --ignored --nocapture --exact collapse_ablation_changes_no_plan; echo "exit=$?" ) > $L/p2-collapse-release.log 2>&1
( AUDIT_N=1000 AUDIT_ITERS=600 AUDIT_SKIP=$(paste -sd, $L/skip.txt) $C 2G $(bin debug audit_mutants) --ignored --nocapture --exact mutants_are_caught; echo "exit=$?" ) > $L/p2-mutants-debug.log 2>&1
( AUDIT_N=10000 AUDIT_BASE=200000 AUDIT_ITERS=1000 $C 2G $(bin release audit_sweep) --ignored --nocapture --exact soundness_sweep; echo "exit=$?" ) > $L/p2-validator-crosscheck.log 2>&1
echo QUEUE2-DONE >> $L/queue.txt
