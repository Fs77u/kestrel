#!/bin/bash
# 使い方: run.sh <モード> <速さ> <用件(|区切り)> [追加引数]
cd "$(dirname "$0")/.."; ./test/arena.exe "$1" "$2" & A=$!; sleep 0.8
timeout 55 ./kestrel.exe --run "$3" ${4} ${5} | grep -v '^$' | cat; kill $A
