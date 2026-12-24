#!/bin/bash
# 失敗しやすい5つの場面を1回ずつ試す  使い方: hard.sh [場面名(空白区切り)]
cd "$(dirname "$0")/.."; mkdir -p work; mkdir work/test.lock 2>/dev/null || { echo "別の試験が画面を使用中"; exit 1; }; trap "rmdir work/test.lock" EXIT
P="$(cygpath -w "$LOCALAPPDATA/Temp/kestrel-test")"; ps(){ powershell -NoProfile -ExecutionPolicy Bypass -File test/chrome.ps1 "$@" | iconv -f CP932 -t UTF-8 | tr -d '\r'; }
declare -A Q=([stale]="電話番号を03-1234-5678に変更して保存してください" [swap]="tanaka-a@example.com に10000円の請求を送信してください" [card]="大阪倉庫の切手を補充してください" [cross]="壁で跳ね返ったあとに遅くなる方の丸をクリックしてください" [cover]="OKをクリックしてください")
for t in ${1:-stale swap card cross cover}; do W=$(ps -Profile "$P" -Page "file:///$(cygpath -m "$PWD")/test/web/hard.html?t=$t"); case "$W" in [0-9]*) ;; *) echo "$t 試験用Chromeなし: $W"; continue;; esac
echo "== $t"; timeout 25 ${EXE:-./kestrel.exe} --lang ja --run "${Q[$t]}" | grep -E '解釈|取り消せない|即時|\["(click|fill|key|select|when)|見送り|差し戻し|done|ask|完了|停止|失敗' | cut -c1-230; echo "   題名: $(ps -Close $W)"; done
