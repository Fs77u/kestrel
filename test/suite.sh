#!/bin/bash
# 性質の違う9種類の用件で、正解率と時間を測る  使い方: suite.sh <exe> <用件名(空白区切り)|all> [回数] [追加引数]
cd "$(dirname "$0")/.."; mkdir -p work; mkdir work/test.lock 2>/dev/null || { echo "別の試験が画面を使用中"; exit 1; }; trap "rmdir work/test.lock" EXIT; trap "exit 1" TERM INT
P="$(cygpath -w "$LOCALAPPDATA/Temp/kestrel-test")"; ps(){ powershell -NoProfile -ExecutionPolicy Bypass -File test/chrome.ps1 "$@" | iconv -f CP932 -t UTF-8 | tr -d '\r'; }
declare -A Q=([form]="代表者は鈴木、4名、午後で、プロジェクターも使うにして会議室を予約して" [modal]="続きを読むを開いて" [table]="在庫がいちばん少ない品物を補充して" [scroll]="手引きの最後に書いてある確認番号を入力して照合して" [slider]="音量を70にして保存して" [wizard]="届け先は職場、時間帯は夜、包装なしで最後まで進めて" [drag]="見積もりのカードを完了の箱へ移して" [motion]="いちばん速く動いている玉をクリックして" [fix]="電話番号 090-1234-5678 を登録して")
L="$2"; [ "$L" = all ] && L="form modal table scroll slider wizard drag motion fix"
for i in $(seq ${3:-1}); do for t in $L; do W=$(ps -Profile "$P" -Page "file:///$(cygpath -m "$PWD")/test/web/suite.html?t=$t"); case "$W" in [0-9]*) ;; *) echo "$t 試験用Chromeなし: $W"; continue;; esac
R=$(timeout 30 "$1" --lang ja $4 $5 --run "${Q[$t]}" | grep -E '^[0-9.]+ (完了|停止|不許可)' | sed 's/^[0-9.]* //'); T=$(ps -Close $W); case "$T" in *済み*) k=○;; *) k=×;; esac; echo "$k $t ${R:-時間切れ} | $T"; done; done
