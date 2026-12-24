using System;
using System.Collections.Generic;

namespace Kestrel
{
    // 利用者の目に触れる言葉。標準は英語で、バーの右端から切り替える
    public static class L
    {
        public static string Code = "en"; static readonly string[] Codes = { "en", "ja", "zh", "ko" };
        public static readonly string[][] Names = { new[] { "en", "English" }, new[] { "ja", "日本語" }, new[] { "zh", "简体中文" }, new[] { "ko", "한국어" } };
        public static void Set(string c) { Code = Array.IndexOf(Codes, c) >= 0 ? c : "en"; }
        public static string Short { get { return Code == "ja" ? "日本語" : Code == "zh" ? "中文" : Code == "ko" ? "한국어" : "EN"; } }
        public static string Font { get { return "Segoe UI Variable Text, Segoe UI, " + (Code == "zh" ? "Microsoft YaHei UI, Yu Gothic UI" : Code == "ko" ? "Malgun Gothic, Yu Gothic UI" : "Yu Gothic UI, Microsoft YaHei UI, Malgun Gothic"); } }
        public static string Sec(double ms) { return (ms / 1000).ToString("0.00") + (Code == "ja" ? "秒" : Code == "zh" ? " 秒" : Code == "ko" ? "초" : " s"); }
        static readonly Dictionary<string, string[]> D = new Dictionary<string, string[]> {
            // バー
            { "idle", new[] { "What should I do?", "何をしますか", "要做什么？", "무엇을 할까요?" } },
            { "busy", new[] { "You can add instructions anytime", "途中で口を挟めます", "可以随时补充说明", "도중에 말해도 됩니다" } },
            { "yield", new[] { "Your turn. I’ll resume when you stop", "操作をお返ししています。手を止めると続けます", "先由你操作，停手后我再继续", "직접 조작하세요. 멈추면 이어서 합니다" } },
            { "fix", new[] { "Not right? Type the change, then Enter", "違うところは、ここに書いて Enter", "不对的地方写在这里，按 Enter", "다른 점은 여기에 적고 Enter" } },
            { "go", new[] { "Go ahead", "進める", "继续", "진행" } }, { "cancel", new[] { "Cancel", "やめる", "取消", "취소" } }, { "stop", new[] { "Stop", "止める", "停止", "중지" } },
            { "stopTip", new[] { "Press Esc to stop from anywhere", "どこからでも Esc で止まります", "在任何地方按 Esc 都能停止", "어디서든 Esc로 멈춥니다" } },
            { "fast", new[] { "Fast", "最速", "最快", "빠르게" } }, { "exact", new[] { "Careful", "正確", "准确", "정확히" } }, { "modeTip", new[] { "Fast: Haiku / Careful: Sonnet", "最速: Haiku / 正確: Sonnet", "最快: Haiku / 准确: Sonnet", "빠르게: Haiku / 정확히: Sonnet" } },
            { "statTip", new[] { "Last response time", "直近の反応時間", "最近一次响应时间", "최근 반응 시간" } }, { "langTip", new[] { "Language", "言語", "语言", "언어" } }, { "box", new[] { "Instruction", "指示", "指令", "지시" } },
            { "plan", new[] { "Here’s the plan: ", "こう進めます: ", "准备这样做：", "이렇게 진행합니다: " } }, { "firm", new[] { "Can’t be undone: ", "取り消せない操作: ", "无法撤销的操作：", "되돌릴 수 없는 조작: " } }, { "none", new[] { "nothing", "なし", "无", "없음" } },
            // 通知領域
            { "show", new[] { "Show / hide", "開く / 隠す", "显示 / 隐藏", "열기 / 숨기기" } }, { "settings", new[] { "Settings file", "設定ファイル", "设置文件", "설정 파일" } }, { "quit", new[] { "Quit", "終了", "退出", "종료" } },
            { "hotkey", new[] { "Another app is using Ctrl+Alt+Space. Open Kestrel from its icon in the notification area.", "Ctrl+Alt+Space は他のアプリが使用中です。通知領域のアイコンから開けます", "Ctrl+Alt+Space 已被其他应用占用。请从通知区域的图标打开。", "Ctrl+Alt+Space를 다른 앱이 쓰고 있습니다. 알림 영역의 아이콘에서 열 수 있습니다." } },
            { "nologin", new[] { "Couldn’t start Claude Code. Log in to claude, then reopen Kestrel.", "Claude Code を起動できません。claude にログインしてから開き直してください", "无法启动 Claude Code。请先登录 claude，再重新打开 Kestrel。", "Claude Code를 시작할 수 없습니다. claude에 로그인한 뒤 Kestrel을 다시 여세요." } },
            { "gone", new[] { "Claude Code stopped", "Claude Code が終了しました", "Claude Code 已退出", "Claude Code가 종료되었습니다" } },
            // 結果
            { "undone", new[] { "Ended without doing it ({0})", "実行せずに終わりました({0})", "未执行就结束了（{0}）", "실행하지 않고 끝냈습니다({0})" } }, { "stopped", new[] { "Stopped", "止めました", "已停止", "중지했습니다" } }, { "crash", new[] { "Stopped by an error: {0}", "エラーで止まりました: {0}", "因错误停止：{0}", "오류로 멈췄습니다: {0}" } },
            { "did", new[] { "Done", "済ませました", "已完成", "끝냈습니다" } }, { "didName", new[] { "Finished “{0}”", "「{0}」を済ませました", "已完成“{0}”", "‘{0}’을(를) 끝냈습니다" } },
            { "learned", new[] { "Saved as “{0}” ({1} steps)", "「{0}」を覚えました({1}手)", "已记住“{0}”（{1} 步）", "‘{0}’(으)로 저장했습니다({1}단계)" } }, { "unlearn", new[] { "Can’t save that: some of the controls have no name", "直前の操作は、名前で指せない部品を含むため覚えられません", "无法记住：其中有些控件没有名称", "이름 없는 부품이 있어 저장할 수 없습니다" } },
            { "replay", new[] { "Replay the saved steps “{0}”", "覚えた手順「{0}」を再生します", "重放已保存的步骤“{0}”", "저장한 순서 ‘{0}’을(를) 다시 실행합니다" } }, { "press", new[] { "click “{0}”", "「{0}」を押す", "点击“{0}”", "‘{0}’ 누르기" } },
            { "private", new[] { "Stopped because an app you’ve hidden is in front", "見せない設定のアプリが前面にあるため止めました", "最前面是你设为隐藏的应用，已停止", "보이지 않도록 설정한 앱이 앞에 있어 멈췄습니다" } }, { "privateApp", new[] { "you’ve hidden this app from Kestrel: {0}", "見せない設定のアプリなので触れない: {0}", "该应用已设为隐藏：{0}", "보이지 않도록 설정한 앱: {0}" } },
            { "empty", new[] { "No actions came back", "操作が返りませんでした", "没有收到任何操作", "조작이 돌아오지 않았습니다" } }, { "limit", new[] { "Stopped after 60 rounds, the limit", "上限の60往復に達したので止めました", "已达到 60 轮上限，停止", "상한인 60회에 도달해 멈췄습니다" } },
            { "noreply", new[] { "no reply to the plan; nothing has been done yet", "解釈への返事がない。まだ何も実行していない", "对方案没有回应，尚未执行任何操作", "계획에 답이 없어 아직 아무것도 하지 않았습니다" } }, { "declined", new[] { "the plan was declined", "利用者がこの進め方を断った", "方案被拒绝", "계획을 거절했습니다" } },
            // 頭脳への指示に使う
            { "tongue", new[] { "英語(English)", "日本語", "中国語(简体中文)", "韓国語(한국어)" } }, { "kinds", new[] { "Send, Publish, Buy, Delete, Account, Consent, Confirm, Command", "送信・公開・購入・削除・アカウント・同意・確定・コマンド", "发送、发布、购买、删除、账号、同意、确认、命令", "전송, 공개, 구매, 삭제, 계정, 동의, 확정, 명령" } },
            { "nudge", new[] { "Write plan, say, ask and done entirely in English. Type text into the screen exactly as the request gives it; never translate it. If the screen rejects the format, change only the format (such as removing hyphens) and retry without asking.", "plan・say・ask・done は日本語で書く。画面に入力する文字は、用件に書かれたまま入れ、訳さない。画面が書式を理由に受け付けないときは、聞かずに書式だけ(ハイフンを外すなど)直して入れ直す。", "plan、say、ask、done 全部用简体中文写，不要夹杂日文。输入到画面的文字必须与要求中的原文一致，不要翻译。如果画面因格式拒绝，不必询问，只改格式（如去掉连字符）后重新输入。", "plan, say, ask, done은 모두 한국어로 쓰고 일본어를 섞지 않는다. 화면에 입력하는 글자는 부탁에 적힌 그대로 넣고 번역하지 않는다. 화면이 형식 때문에 거절하면 묻지 말고 형식만(하이픈 빼기 등) 고쳐 다시 넣는다." } },
            // 見本
            { "demo", new[] { "Open this month’s sales sheet and email the total to Tanaka", "今月の売上表を開き、合計を田中さんにメールで送ります", "打开本月的销售表，把合计用邮件发给田中", "이번 달 매출표를 열어 합계를 다나카 씨에게 메일로 보냅니다" } }, { "demoFirm", new[] { "Send: the total only, to Tanaka", "送信: 田中さんへ、合計の金額だけ", "发送: 只把合计金额发给田中", "전송: 다나카 씨에게 합계 금액만" } } };
        public static string T(string key, params object[] a) { string s = D[key][Array.IndexOf(Codes, Code)]; return a.Length == 0 ? s : string.Format(s, a); }
        public static string Missing() { foreach (var x in D) { if (x.Value.Length != 4) return x.Key; foreach (var v in x.Value) if (string.IsNullOrWhiteSpace(v)) return x.Key; } return null; }
    }
}
