#!/bin/bash
# usage: rust_plant.sh <file.plant> <times>   (MAXIT/LEN from env) — unmodified main code
d=$(dirname "$0"); f=$(readlink -f "$1")
for i in $(seq 1 ${2:-1}); do PLANT_FILE=$f "$d/determ_plant-pristine.bin" plant_file --exact --ignored --nocapture --test-threads=1 2>/dev/null | grep -o 'OUT .*' | sed -E 's/#[0-9]+/#N/g'; done | sort | uniq -c
