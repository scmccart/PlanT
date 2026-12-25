#!/bin/bash
# usage: ts_plant.sh <file.plant> <times>   (MAXIT/LEN from env)
d=$(dirname "$0"); f=$(readlink -f "$1")
for i in $(seq 1 ${2:-1}); do ~/.nvm/versions/node/v26.12.1/bin/node "$d/../ts/run.ts" "$f" $MAXIT $LEN 2>&1 | grep -v ExperimentalWarning; done | sort | uniq -c
