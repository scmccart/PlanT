#!/bin/bash
# usage: dotnet_plant.sh <file.plant> <times>   (MAXIT/LEN from env)
d=$(dirname "$0"); f=$(readlink -f "$1")
for i in $(seq 1 ${2:-1}); do DOTNET_NOLOGO=1 dotnet "$d/../dotnet/artifacts/bin/harness/release/harness.dll" "$f" ${MAXIT:--} ${LEN:--}; done | sort | uniq -c
