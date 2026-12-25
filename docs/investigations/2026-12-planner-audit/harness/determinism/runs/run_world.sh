#!/bin/bash
# usage: run_world.sh <bin> <times> ; WORLD etc. in env. Prints distinct OUT lines with counts.
bin=$1; n=$2
for i in $(seq 1 $n); do "$bin" world --exact --ignored --nocapture --test-threads=1 2>/dev/null | grep -o 'OUT .*' | sed -E 's/#[0-9]+/#N/g'; done | sort | uniq -c
