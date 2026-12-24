#!/bin/bash
# 旧版と新版を交互に同じ用件で動かす。相手は題名が「試験場」の窓だけ(本体側でも強制)
# 使い方: compare.sh <旧版のexe> <回数> <shop|form> ["旧 新"]
cd "$(dirname "$0")/.."; mkdir -p work; mkdir work/test.lock 2>/dev/null || { echo "別の試験が画面を使用中"; exit 1; }; trap "rmdir work/test.lock" EXIT; trap "exit 1" TERM INT; P="$(cygpath -w "$LOCALAPPDATA/Temp/kestrel-test")"; ps(){ powershell -NoProfile -ExecutionPolicy Bypass -File test/chrome.ps1 "$@" | iconv -f CP932 -t UTF-8 | tr -d '\r'; }
pick(){ grep -E '^[0-9.]+ (完了|停止|不許可)' | sed 's/^[0-9.]* //'; }
for i in $(seq $2); do for v in ${4:-旧 新}; do E=./kestrel.exe; [ $v = 旧 ] && E="$1"
if [ $3 = shop ]; then W=$(ps -Profile "$P" -Page "file:///$(cygpath -m "$PWD")/test/web/index.html?$i"); case "$W" in [0-9]*) ;; *) echo "$v 試験用Chromeなし: $W"; continue;; esac
R=$(timeout 25 "$E" --run "ノートを検索して、安い順に並べて、一番安いノートをかごに入れて" | pick); echo "$v ${R:-時間切れ} | $(ps -Close $W)"
else ./test/arena.exe form 0 & A=$!; sleep 0.7; N=$(wc -l < test/arena.log); R=$(timeout 25 "$E" --run "集計を始めて、終わったら結果を開いて、結果の件数を備考に数字だけで入れて登録して" | pick); kill $A; echo "$v ${R:-時間切れ} | $(tail -n +$((N+1)) test/arena.log | grep '登録' | tail -1 | cut -d' ' -f2-)"; fi; done; done
