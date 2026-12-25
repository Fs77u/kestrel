using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace Kestrel
{
    public class Refused : Exception { public Refused(string m) : base(m) { } }
    public class Fixed : OpError { public Fixed(string m) : base(m) { } }
    // 始める前に利用者と共有した解釈と、行ってよいと決まった「取り消せない操作」の種類
    public class Deal { public string Text = ""; public HashSet<string> Kinds = new HashSet<string>(); public bool All; public double Used = Eye.Now; }

    public class Shot { public string Label; public byte[] Jpg; }
    public class View { public string Text; public List<Shot> Images = new List<Shot>(); public bool Diff; }

    // 操作の実行と、画面の報告。アプリ内の Pilot と、外から呼ばれる Mcp の両方がこれを使う
    // 接続先(Claude Code など)を通して利用者に尋ねた返事。Said が真になるまでは未回答。Lost は尋ねる手段が無かったとき
    public class Far { public volatile bool Said, Lost; public bool Yes; public string Fix; public Action Drop = () => { }; }
    // Claude のチャットの質問で返事をもらうときの控え。返事は Claude の言葉ではなく、Claude Code のフックから届く
    public class Slip { public string Q, Miss; public double At; public volatile bool Said; public bool Yes; public string Fix; }
    public class Later : Exception { public Later(string m) : base(m) { } }
    public class Ops
    {
        public Func<bool> ByChat; public volatile Slip Slip;
        // 質問は、外出先から遅れて答えられるように1日待つ。答えは、届いてから30分だけ使える
        const double Away = 86400000, Usable = 1800000; bool asked;
        static bool Live(Slip s) { return Eye.Now - s.At <= (s.Said ? Usable : Away); }
        // 質問の途中で本体が起動し直すと控えが消える。そのとき届いた返事は1つだけ取っておき、つないで最初の agree が同じ計画なら1度だけ使う
        static readonly object spare = new object(); static Slip stray;
        public static void Stray(string q, string[] labels, string answer, string note)
        {
            if (!Flat(q).StartsWith(Flat(L.T("plan")))) return; var s = new Slip { Q = q, At = Eye.Now }; if (Fill(s, labels, answer, note)) lock (spare) { stray = s; Log.W("控えの無い質問への返事を取っておく"); }
        }
        static string Flat(string s) { return Regex.Replace(s ?? "", @"\s+", ""); }
        // 質問の文がこちらの出した物と一字一句同じで、選択肢も2つきりのときだけ返事と認める
        public bool Heard(string q, string[] labels, string answer, string note)
        {
            var s = Slip; if (s == null || s.Said || !Live(s)) return false; if (Flat(q) != Flat(s.Q)) { s.Miss = "質問の文が違ったため、返事を使わなかった。"; return false; }
            return Fill(s, labels, answer, note);
        }
        static bool Fill(Slip s, string[] labels, string answer, string note)
        {
            string go = L.T("go"), no = L.T("cancel");
            if (labels.Length != 2 || !labels.Contains(go) || !labels.Contains(no) || string.IsNullOrWhiteSpace(answer)) { s.Miss = "選択肢が違ったため、返事を使わなかった。"; Log.W("チャットの返事を使わない: 選択肢か返事の形が違う"); return false; }
            note = (note ?? "").Trim(); if (answer == go && note == "") s.Yes = true; else if (answer != no) s.Fix = answer == go ? note : answer.Trim(); s.At = Eye.Now; s.Said = true; Log.W("チャットの返事: " + (s.Yes ? "進める" : s.Fix != null ? "訂正" : "やめる")); return true;
        }
        bool Chatted(string q, out string fix)
        {
            fix = null; var s = Slip; if (!asked) lock (spare) if (stray != null && Flat(stray.Q) == Flat(q)) { s = Slip = stray; s.Q = q; stray = null; } asked = true;
            if (s != null && s.Q == q && s.Said && Live(s)) { Slip = null; fix = s.Fix; return s.Yes; }
            bool again = s != null && s.Q == q && !s.Said && Live(s); if (!again) Slip = s = new Slip { Q = q, At = Eye.Now };
            throw new Later((again ? s.Miss ?? "返事がまだ届いていない。利用者がもう答えたのなら、聞き直さずに agree に bar:true を付ける。" : "") + "まだ合意していない。次の質問を AskUserQuestion で1つだけ、文も選択肢も変えずに出す。返事が来たら、同じ understanding と irreversible で agree をもう一度呼ぶ(返事はKestrelに直接届く)。AskUserQuestion が使えないときだけ、agree に bar:true を付けてPCのバーで尋ねる。\nheader: Kestrel\noptions: " + L.T("go") + " / " + L.T("cancel") + "\nquestion(下の全部の行):\n" + q);
        }
        public readonly Eye Eye; public readonly Reader Reader; public readonly Watcher Watch; public readonly IFace Face;
        public Func<bool> Halt = () => false; public bool Unattended;
        public static readonly object Turn = new object();      // マウスは1つなので、操作は同時に1つだけ
        public HashSet<string> Grants;                          // null なら制限なし(利用者が自分のバーから頼んだとき)
        public IntPtr Target; public string Who = "Claude";
        public Movers Moves; public int Parts { get { return items.Count; } } public List<Shot> Extra = new List<Shot>();
        byte[] seen; double seenAt, actAt, viewAt; int diffs; IntPtr viewWin; List<Item> items = new List<Item>(); Dictionary<int, Item> told = new Dictionary<int, Item>();
        public string LastName, LastOp = "", LastKind = ""; public Deal Deal;
        public List<object[]> Trace = new List<object[]>(); public bool Traceable = true; public string Named = ""; public int Typed; public int Done() { return Trace.Count; }

        public Ops(Eye e, Reader r, Watcher w, IFace f) { Eye = e; Reader = r; Watch = w; Face = f; Moves = new Movers(e); }

        static bool Within(IntPtr h) { string t = Native.Title(h); return Only.Split('|').Any(x => t.StartsWith(x)); }
        public static string Only;      // 自動試験用。題名がこれで始まる窓のほかは、見ることも触ることもしない
        static bool Off(IntPtr h)
        {
            if (Only == null || Within(h)) return false; if (h == IntPtr.Zero) return true; for (var w = Native.GetWindow(h, 4); w != IntPtr.Zero; w = Native.GetWindow(w, 4)) if (Within(w)) return false; if (Native.Title(h) != "" && (Native.GetWindowLong(h, -20) & 0x80) == 0) return true;      // 選択欄の一覧のような題名のない小窓は、同じプログラムのものなら含める
            uint a, b; Native.GetWindowThreadProcessId(h, out a); foreach (var w in Reader.Wins()) if (Within(w)) { Native.GetWindowThreadProcessId(w, out b); if (a == b) return false; } return true;
        }
        public static void ToTest() { if (!Off(Hand.External())) return; var h = Reader.Wins().FirstOrDefault(x => !Off(x)); if (h != IntPtr.Zero) { Hand.Activate(h); Thread.Sleep(150); } }
        // ---- 許可 ----
        public static string AppKey(IntPtr h) { string p = Native.ProcName(h); return p == "applicationframehost" ? "store:" + Native.Title(h) : p; }
        static readonly Dictionary<string, string> Friendly = new Dictionary<string, string> { { "explorer", "エクスプローラー" }, { "chrome", "Google Chrome" }, { "msedge", "Microsoft Edge" }, { "notepad", "メモ帳" }, { "windowsterminal", "ターミナル" } };
        public static string AppName(IntPtr h) { string k = AppKey(h), n; return k.StartsWith("store:") ? k.Substring(6) : Friendly.TryGetValue(k, out n) ? n : k; }
        static bool Taskbar(IntPtr h) { string c = Native.Class(h); return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd"; }
        public bool Shown(IntPtr h) { if (Off(h)) return false; return Grants == null || Grants.Contains(AppKey(h)); }
        bool held; public void Limit(bool on) { if (on != held) { held = on; Eye.Hold(on); } bool lim = on && (Grants != null || Only != null); Guard.Shown = lim ? (Func<IntPtr, bool>)(h => Shown(h)) : null; Reader.Drop(); Reader.Allowed = lim ? (Func<IntPtr, bool>)(h => Shown(h)) : null; }
        public void Gate(IntPtr h)
        {
            if (Off(h) && !(h != IntPtr.Zero && Hand.IsOwn(h))) { Log.W("試験の対象外の窓: " + Native.ProcName(h) + " " + Native.Class(h)); throw new Refused("試験の対象ではない窓なので触れない"); }
            if (h == IntPtr.Zero || Hand.IsOwn(h)) return; string k = AppKey(h);
            if (Guard.Private.Contains(k)) throw new Refused(L.T("privateApp", AppName(h)));
            if (Grants == null) return;
            if (k == "claude") throw new OpError("Claude 自身の画面は操作しない。先に open か focus で相手のアプリを出す");
            NeedDeal(); if (Grants.Add(k)) { Log.W("使い始めたアプリ: " + AppName(h)); Reader.Drop(); }     // 触っていないアプリは黒塗りのまま
        }
        // 外から呼ばれたときは、呼び出し側が待ちきれなくなる前に「返事なし」で返す
        public Func<string, Far> Abroad;       // 離れた所(スマホなど)にいる利用者にも同じ計画を見せる。バーと、先に答えたほうを採る
        bool Asked(string q, bool light, out string fix)
        {
            double t = Eye.Now; bool late = false, ok; var far = Abroad == null ? null : Abroad(q);
            try { ok = Face.Confirm(q, () => Halt() || far != null && far.Said || (late = Grants != null && Eye.Now - t > (far != null && !far.Lost ? 1500000 : 240000)), light); } finally { if (far != null) far.Drop(); }
            fix = Face.Fix; if (ok || fix != null) { Log.W("バーでの返事: " + (ok ? "進める" : "訂正")); return ok; } if (Halt()) return false;
            if (far != null && far.Said) { Log.W("離れた所からの返事: " + (far.Yes ? "進める" : far.Fix != null ? "訂正" : "やめる")); fix = far.Fix; return far.Yes; }
            if (late) throw new Refused(L.T("noreply")); return false;
        }
        void NeedDeal() { if (Deal == null) throw new OpError(Grants == null ? "まだ解釈を共有していない。最初に [\"plan\",\"解釈\",[取り消せない操作]] を書く" : "まだ解釈を共有していない。先に agree で、用件をどう受け取ったかを利用者に見せる"); }
        // 用件の解釈を利用者に見せ、合意を得る。確認はこの一度だけで、あとは最後まで止まらない
        public void Agree(string plan, object firm, bool bar = false)
        {
            plan = (plan ?? "").Trim(); if (plan == "") throw new OpError("解釈が空"); if (plan.Length > 400) throw new OpError("解釈が長すぎる。400字までにまとめる");
            var items = Texts(firm).Where(x => !Regex.IsMatch(x, @"^(上書き)?保存\s*[::]|^確定\s*[::].{0,20}保存|(^|[::]\s*)(該当)?(なし|無し|ありません|none|n/a)[。.]?\s*$", RegexOptions.IgnoreCase)).ToList(); var kinds = new HashSet<string>();
            foreach (var x in items.ToList())
            {
                var k = Guard.Kinds(x.Split(':', '：')[0]); bool form = x.IndexOfAny(new[] { ':', '：' }) >= 0; if (k.Count > 0 && form) { kinds.UnionWith(k); continue; }
                // 取り消せない操作に当たらない物(「変更: 大きさ」など)は、見せるだけにして、許しは出さない。当たるのに書き方が違う物は書き直させる
                if (Guard.Kinds(x).Count == 0) continue;
                throw new OpError("取り消せない操作は「種類: 内容」と書く。種類は " + Guard.KindList + "(英語なら " + Guard.KindListEn + ")。読めなかった物: " + x);
            }
            string q = L.T("plan") + plan + "\n" + L.T("firm") + (items.Count == 0 ? L.T("none") : string.Join(" / ", items)); Deal = null; Face.State("confirm"); Log.W("解釈: " + q);
            string fix = null; if (Unattended ? Only == null : ByChat != null && !bar && ByChat() ? !Chatted(q, out fix) : !Asked(q, items.Count == 0 && Grants == null, out fix)) { if (fix != null) throw new Fixed("利用者の訂正: " + fix + "。これに合わせて解釈を直し、もう一度見せる"); throw new Refused(L.T("declined")); }
            puts.Clear(); Deal = new Deal { Text = plan, Kinds = kinds }; Watch.LastUser = -1e9; Face.State("act"); Log.W("合意: " + (kinds.Count == 0 ? "取り消せない操作なし" : string.Join(",", kinds)));
        }
        // 開いたばかりの窓は、題名が出ても中身がまだ無いことがあり、そこへ打った文字は消える。打つ前に、文字を受け取る部品ができて画面が落ち着くまで待つ
        IntPtr born; double bornAt;
        bool Awake()
        {
            var h = born; born = IntPtr.Zero; if (h == IntPtr.Zero || Eye.Now - bornAt > 15000) return false; double t = Eye.Now; bool ready = false;
            while (Eye.Now - t < 8000 && !Halt())
            {
                var f = Reader.Focused(); bool still = Eye.Now - Math.Max(t, Eye.LastChange) > 100;
                ready = f != null && !Regex.IsMatch(f.Kind, @"\.(Window|Pane)$") && f.Box.Width > 0 && Front().IntersectsWith(f.Box); if (ready && still) break;
                if (!ready && Eye.Now - Math.Max(t, Eye.LastChange) > (Eye.Flat(Front()) > 0.8 ? 5000 : 1200) && !Eye.Spinning(Front())) break;      // ゲームのように、受け取る部品を知らせないアプリ。ほとんど空の窓は、起動の途中とみて長く待つ
                Thread.Sleep(15);
            }
            Log.W(string.Format("  開いた窓の準備待ち {0:0}ms{1}", Eye.Now - t, ready ? "" : " 受け取る部品は分からない")); return true;
        }
        // 相手の窓を前に出し、操作してよいか確かめる
        void Front1()
        {
            Hand.LeaveOwn(); var h = Hand.External();
            if (Grants != null && AppKey(h) == "claude") { if (Target != IntPtr.Zero && Native.IsWindow(Target)) { Hand.Activate(Target); h = Target; } else throw new OpError("操作する相手がない。先に [\"open\",\"アプリ名\"] か [\"focus\",\"窓の題名\"]"); }
            // 作業中に無関係なアプリが前に割り込んできたら、触らずに作業中の窓へ戻る。使いたいなら focus で指定させる
            else if (Grants != null && h != Target && !Grants.Contains(AppKey(h)) && Target != IntPtr.Zero && Native.IsWindow(Target)) { Log.W("割り込んだ窓: " + Native.ProcName(h)); if (!Hand.Activate(Target)) throw new OpError("別のアプリ「" + AppName(h) + "」が前にあり、作業中の窓へ戻れない。使うなら focus で指定する"); h = Target; }
            Gate(h); if (Grants != null) Target = h;
        }
        // 合意した解釈に、その窓のアプリか題名が出てくるか
        static bool Called(IntPtr h, string plan)
        {
            string t = Native.Title(h), p = Reader.Norm(plan); if (t == "" || t == "Program Manager") return false;
            foreach (var x in Regex.Split(t, @"\s[-–—|]\s").Concat(new[] { AppName(h) }).Select(x => x.Trim()).Where(x => x.Length > 1))
                if (x == "設定" || x == "Settings" ? Regex.IsMatch(p, "設定(アプリ|画面|」)|settings") : Regex.IsMatch(x, @"^[\x20-\x7e]+$") ? Regex.IsMatch(plan, "(?<![a-z0-9])" + Regex.Escape(x) + "(?![a-z0-9])", RegexOptions.IgnoreCase) : p.Contains(Reader.Norm(x))) return true;
            return Hand.Nick(t, plan);
        }
        double flat0;       // 操作する前の、平らなマスの割合
        // 大きく切り替わったのにほとんど空なら、中身が出るまで待つ。もともと余白の多い画面(お絵かきや白紙の文書)は当てはまらない
        public void Arrive()
        {
            var f = Front(); var a = Rectangle.Intersect(Eye.Area(actAt), f); if (Only != null) Log.W(string.Format("  平らな割合 {0:0.00} 変わった範囲 {1} 窓 {2}", Eye.Flat(f), a, f)); if (actAt <= 0 || a.Width * (double)a.Height < f.Width * (double)f.Height * 0.25 || Eye.Flat(f) <= Math.Max(0.8, flat0 + 0.08) || !Shown(Hand.External())) return; double t = Eye.Now;
            while (!Halt() && Eye.Now - t < (Eye.Spinning(f) ? 4000 : 500) && Eye.Flat(f) > 0.8) Thread.Sleep(20); if (Eye.Now - t > 25) { Log.W(string.Format("  空のページ待ち {0:0}ms", Eye.Now - t)); Eye.Settle(125, 900, Halt); }
        }
        // 押した結果がまだ画面に出ていなければ、出始めるまで少し待つ。押した物そのものの色の変化は結果とみなさない
        public void Stir(int ms) { if (LastOp != "click" || hitBox.IsEmpty || hitKind == "check" || hitKind == "radio") return; var r = hitBox; r.Inflate(48, 48); double at = 0; while (Eye.Now - actAt < ms && !Halt() && !Eye.Beyond(actAt, r)) { if (Eye.Now - at > 40 && Eye.AnyChange(actAt)) { at = Eye.Now; if (Turned()) return; } Thread.Sleep(5); } }
        // 押した物の名前が変わったか、消えた(「登録」が「登録済み」になるなど)
        bool Turned() { if (hitEl == null || hitRaw == null) return false; try { var c = hitEl.Current; return c.IsOffscreen || c.Name != hitRaw; } catch { return true; } }
        string hitRaw;
        Rectangle hitBox;
        public bool Landed;     // 直前の入力が、欄の値になったと確かめられた
        public int Blind;       // 画面を見る前に書かれた操作を行っている間は 1。まだ1つも済んでいなければ 2
        // 見る前の操作の相手を決める。前の窓の名前が解釈に出てくればそれ。違えば、名前の出てくるアプリがちょうど1つのときだけ前に出す
        public bool Aim(string plan)
        {
            var f = Hand.External(); if (f != IntPtr.Zero && !Off(f) && AppKey(f) != "claude" && Called(f, plan)) return true;
            var l = Reader.Wins().Where(h => !Hand.IsOwn(h) && !Off(h) && AppKey(h) != "claude" && !Guard.Private.Contains(AppKey(h)) && Called(h, plan)).ToList(); if (l.Select(AppKey).Distinct().Count() != 1 || !Hand.Activate(l[0])) return false;
            Log.W("  相手の窓: " + AppName(l[0])); Gate(l[0]); if (Grants != null) Target = l[0]; return true;
        }
        IntPtr WinAt(Point p)
        {
            foreach (var h in Reader.Wins()) if (!Hand.IsOwn(h) && !Native.IsIconic(h) && (Native.GetWindowLong(h, -20) & 0x20) == 0 && Native.Frame(h).Contains(p)) return h;
            return IntPtr.Zero;
        }
        void GateAt(Point p) { var h = WinAt(p); if (Taskbar(h) && Grants != null && !Grants.Contains("explorer")) throw new OpError("タスクバーは押せない。open か focus を使う"); Gate(h); }

        // 取り消せない操作は、始めに合意した種類だけ通す。合意に無ければ、途中で聞かずに見送る
        public void Check(string why)
        {
            if (why == null) return; NeedDeal(); if (Deal.All) return; var no = Guard.Kinds(why).Where(k => !Deal.Kinds.Contains(k)).ToList(); if (no.Count == 0) { Log.W("合意済み: " + why); return; }
            Log.W("見送り: " + why); throw new OpError("合意に無い取り消せない操作(" + string.Join("・", no) + ")なので行わない: " + why + "。別の方法で同じことをせず、ほかの部分を済ませて、残した事を最後に報告する");
        }

        // ---- 画面を報告する ----
        public Rectangle Whole { get { return new Rectangle(0, 0, Eye.W, Eye.H); } }
        public Rectangle Front() { var f = Rectangle.Intersect(Native.Frame(Hand.External()), Whole); return f.Width < 80 || f.Height < 40 ? Whole : f; }
        string Box(Rectangle r) { double k = 1 / Eye.Scale; return string.Format("[{0},{1},{2},{3}]", (int)(r.X * k), (int)(r.Y * k), (int)(r.Width * k), (int)(r.Height * k)); }
        // 「読み込み中」の画面は送っても無駄なので、消えるまで手元で待つ
        const string Busy = "読み込み中|読込中|お待ちください|処理中|Loading|Please wait";
        bool Waits(string s) { return Grown(BusyRx, s); }
        bool Loading(Rectangle a, bool any = false) { a.Intersect(Front()); return a.Width > 20 && a.Height > 8 && (any ? BusyRx.IsMatch(Regex.Replace(Reader.Texts(Hand.External(), a), @"\s+", "")) : Waits(Reader.Texts(Hand.External(), a))); }
        // Claude に見せたときより増えているか。終わらない「Loading」が残るページで、関係のない操作まで待たないため
        bool Grown(Regex r, string s)
        {
            Func<string, int> n = x => r.Matches(Regex.Replace(x, @"\s+", "")).Count; int now = n(s); return now > 0 && now > (old != null && old.Wait(300) ? n(string.Join(" ", old.Result)) : 0);
        }
        static readonly Regex BusyRx = new Regex(Busy.Replace(" ", ""), RegexOptions.IgnoreCase);
        public void Ready(double since)
        {
            if (since <= 0 || !Eye.AnyChange(since) || !Shown(Hand.External())) return; bool fewer = Reader.Look(300, false).Count < items.Count; double t0 = Eye.Now; long sq = -1;
            while (Eye.Now - t0 < (fewer ? 8000 : 4000) && !Halt())      // 部品が減っていなければ、一部だけの読み込み
            {
                if (sq == Eye.SeqAll) { Thread.Sleep(10); continue; } sq = Eye.SeqAll; var a = Eye.Area(since); if (!Loading(a) && !(fewer && Waits(Reader.ReadText(Rectangle.Intersect(a, Front()))))) break; Eye.Settle(60, 200, Halt);
            }
            if (Eye.Now - t0 > 250) { Log.W(string.Format("  読み込み待ち {0:0}ms", Eye.Now - t0)); Eye.Settle(60, 400, Halt); }
        }
        static readonly Regex Bad = new Regex("[エ工]ラ[ー一-]|失敗しました|[でて]きません|(入力|選択|確認)してく[だた]さい|正しくありません|無効な|必須|見つかりません|(?<![a-z])(error|invalid|failed|required)(?![a-z])", RegexOptions.IgnoreCase);
        // 直前の操作で新しく現れた文字の中に、うまくいかなかった印があれば返す
        public string Complaint()
        {
            if (LastOp != "click" && LastOp != "key" && LastOp != "type" && LastOp != "expect" && LastOp != "when") return null; double began = Eye.Now;
            again: Eye.Settle(90, 450, Halt); if (!Eye.AnyChange(actAt)) return null; var a = Rectangle.Intersect(Eye.Area(actAt), Front()); if (a.Width < 20 || a.Height < 8) return null; a.Inflate(16, 6); a.Intersect(Whole);
            string raw = Reader.Texts(Hand.External(), a), ocr = Bad.IsMatch(raw) ? "" : Reader.ReadText(a); if (Only != null) Log.W("  操作後の文字 " + a + " 部品:" + raw + " 認識:" + ocr); string s = Regex.Replace(raw + " " + ocr, @"\s+", ""); var m = Bad.Match(s);
            // まだ途中の表示なら、終わるまで待ってから読む
            if (!m.Success && (Grown(Midway, raw) || Grown(Midway, ocr)) && Eye.Now - began < 6000 && !Halt()) { double w = Eye.Now; while (!Eye.AnyChange(w) && Eye.Now - w < 2500 && !Halt()) Thread.Sleep(15); goto again; }
             if (!m.Success) return null; int i = Math.Max(0, m.Index - 12); return s.Substring(i, Math.Min(40, s.Length - i));
        }
        // 直前の操作の後に新しく現れた、うまくいった印の文字。前からあった文字や、途中・失敗の表示が混じるときは印とみなさない
        static readonly Regex Good = new Regex("(しました|されました|できました|完了|済み(?!ま)|受け付け|成功|ありがとうございま)|(?<![a-z])(saved|success|successfully|completed?|sent|submitted|booked|confirmed|added|updated|thank you)(?![a-z])|成功|已(保存|提交|发送|完成|添加|更新)|(완료|저장|전송|등록|접수|추가)(되었|했|됐)|완료", RegexOptions.IgnoreCase);
        static readonly Regex Not = new Regex("(まだ|未完了|未済み|完了して(い)?ません|完了していない|完了すると|完了後|完了まで|完了したら|(?<![a-z])(not|isn't|wasn't|unable|cannot|can't|failed)(?![a-z])|未(完成|保存|提交|发送)|실패|않)", RegexOptions.IgnoreCase);
        Task<HashSet<string>> old;      // Claude に見せたときに、隠れていた物も含めてページにあった文
        string moved = ""; Point from1, to1; static double Gap(Point a, Point b) { return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)); }
        public string Proof(double ms)
        {
            double t0 = Eye.Now; if (seen == null || actAt <= 0 || old == null || !old.Wait(500)) return null; var was = old.Result; var win = Hand.External();
            while (!Halt())
            {
                if (Eye.AnyChange(actAt) && Eye.Now - Eye.LastChange > 60)
                {
                    var every = Reader.Lines(win, Eye.Area(actAt));
                    if (LastOp == "drag" && moved != "")
                    {   // 引っ張った物は、元の場所から離れて行き先のそばにあれば移ったとみなす
                        var it = every.Where(x => Reader.Norm(x.Key) == Reader.Norm(moved)).Select(x => new Point(x.Value.X + x.Value.Width / 2, x.Value.Y + x.Value.Height / 2)).ToList();
                        if (it.Count == 1 && Gap(it[0], from1) > 40 && Gap(it[0], to1) < Gap(it[0], from1) && Math.Abs(it[0].X - to1.X) < 260 && Eye.Now - Eye.LastChange > 150) return moved + " が行き先へ移った";
                    }
                    var l = every.Where(x => x.Key.Trim() != "" && Fresh(x.Value) && !was.Contains(x.Key)).ToList();
                    if (!l.Any(x => Bad.IsMatch(x.Key) || Not.IsMatch(x.Key) || Midway.IsMatch(x.Key) || Waits(x.Key))) { var g = l.FirstOrDefault(x => x.Key.Length < 80 && Good.IsMatch(x.Key)); if (g.Key != null) return g.Key.Trim(); }
                }
                double q = Eye.Now - Math.Max(actAt, Eye.LastChange); if (Eye.Now - t0 > ms || (Eye.Now - t0 > 300 && Eye.Flowing()) || (q > (Deal != null && Deal.Kinds.Count == 0 ? 350 : 600) && Eye.Now - t0 > 250 && !Loading(Whole, true))) return null; Thread.Sleep(30);
            }
            return null;
        }
        // 選んだだけ・書いただけでは、決定のボタンを押し忘れているかもしれない。押して画面が変わったときだけ、文字の印が無くても済んだとみなす
        public bool Pressed { get { return LastOp == "key" || LastOp == "click" && !Regex.IsMatch(LastKind, "^(check|radio|edit|combo|spin|slider)$"); } }
        public Sight Seen; public double Acted { get { return actAt; } }
        public void Forget() { diffs = 99; seen = null; items = new List<Item>(); told.Clear(); viewAt = 0; }

        // 相手の窓が別の画面にあれば、見る画面をそちらへ移す
        void Follow(IntPtr h)
        {
            var all = System.Windows.Forms.Screen.AllScreens; if (all.Length < 2 || Fixed || h == IntPtr.Zero || Native.IsIconic(h)) return; var f = Native.Frame(h); f.Offset(Eye.Org); var s = System.Windows.Forms.Screen.FromRectangle(f);
            if (s.Bounds.Location != Eye.Org) { Eye.Switch(s.Bounds); Forget(); }
        }
        bool Fixed;
        // 長い文章は、打つと文字が前後する欄がある。貼り付けて、届いたのを見てから利用者のクリップボードを戻す
        static bool Long(string s) { return s.Length > 30 && Native.Class(Hand.External()).StartsWith("Chrome_"); }
        bool Paste(string s, System.Windows.Automation.AutomationElement el, bool whole, string was = null)
        {
            string keep = null; bool other = false, put = false; Sta(() => { try { var d = System.Windows.Forms.Clipboard.GetDataObject(); if (System.Windows.Forms.Clipboard.ContainsText()) keep = System.Windows.Forms.Clipboard.GetText(); else other = d != null && d.GetFormats().Length > 0; } catch { other = true; } });
            if (other) return false; Sta(() => { try { System.Windows.Forms.Clipboard.SetText(s); put = true; } catch { } }); if (!put) return false;       // 画像などが入っていれば壊さない
            Hand.Chord("ctrl+v"); double t = Eye.Now; if (el != null) Reader.Arrived(el, s, whole, 2500, was); while (Eye.Now - t < 400 && !Halt()) Thread.Sleep(10);
            Sta(() => { try { if (keep != null) System.Windows.Forms.Clipboard.SetText(keep); else System.Windows.Forms.Clipboard.Clear(); } catch { } }); return true;
        }
        // 画面を見せる前に操作するときの、操作前の姿。結果を見せるときに、何が変わったかを添えるため
        byte[] basePx; double baseAt; List<Item> baseIn;
        public void Before(bool parts) { basePx = Eye.Snapshot(); baseAt = Eye.Now; baseIn = parts ? Reader.Look(400, false) : null; }
        static string Shift(Item a, Item b) { return b.Name + ": " + (a.Off != b.Off ? (b.Off ? "使える→無効" : "無効→使える") : a.State != b.State ? (a.State == "" ? "なし" : a.State) + "→" + (b.State == "" ? "なし" : b.State) : "\"" + a.Value + "\"→\"" + b.Value + "\""); }
        string Since(View v, byte[] px)
        {
            double t = baseAt; var was = basePx; var wi = baseIn; basePx = null; baseIn = null; baseAt = 0; if (t <= 0 || was == null || was.Length != px.Length) return "-"; var a = Rectangle.Intersect(Eye.Area(t), Front()); var sb = new StringBuilder(a.Width < 4 ? "操作しても画面は変わっていない" : Eye.MotionText(t, Eye.Flowing())); int turn = 0;
            if (wi != null && wi.Count > 0)
            {
                var k0 = wi.Where(i => i.Key != null).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First()); var mod = items.Where(i => i.Key != null && !i.Secret && k0.ContainsKey(i.Key) && (k0[i.Key].Off != i.Off || k0[i.Key].State != i.State || k0[i.Key].Value != i.Value)).Take(8).ToList(); var k1 = new HashSet<string>(items.Select(i => i.Key ?? "")); turn = items.Count(i => i.Key != null && !k0.ContainsKey(i.Key)) + k0.Keys.Count(k => !k1.Contains(k));
                if (mod.Count > 0) sb.Append("\n操作で変わった部品: ").Append(string.Join(", ", mod.Select(i => Shift(k0[i.Key], i))));
            }
            if (a.Width > 60 && a.Height > 40 && turn < 12) { double z = Math.Min(1, Math.Min(560.0 / a.Width, 400.0 / a.Height)); v.Images.Add(new Shot { Label = "操作する前の " + Box(a) + "(今と見比べる用)", Jpg = Eye.Jpeg(was, a, (int)(a.Width * z), (int)(a.Height * z)) }); }
            return sb.ToString();
        }
        public View Look(string mode, bool film, int budget, int again = 0)
        {
            double t = Eye.Now; if (Grants != null) Eye.Calm(900); double calm = Eye.Now - t; var fg = Hand.External(); Follow(fg); if (Grants != null) { if (AppKey(fg) == "claude" && Native.IsWindow(Target)) fg = Target; }
            double since = viewAt; bool full = mode == "full" || seen == null || fg != viewWin || diffs >= 4;
            old = Task.Run(() => new HashSet<string>(Reader.Lines(fg, Whole).Select(x => x.Key)));
            var task = Task.Run(() => Reader.Look(budget, true)); var px = Eye.Snapshot(); double cut = Eye.Now; var v = new View(); var sb = new StringBuilder();
            var area = since > 0 ? Eye.Area(since) : Whole; area.Intersect(Whole); bool any = since > 0 && Eye.AnyChange(since);
            if (area.Width * (double)area.Height > Eye.W * (double)Eye.H * 0.5) full = true;
            double m1 = Eye.Now; byte[] strip = null; int n = 0; Rectangle sv = Rectangle.Empty; if (since > 0 && (film || Eye.Moving(since))) strip = Eye.Filmstrip(since, film ? 9 : 6, out n, out sv);
            if (full) v.Images.Add(new Shot { Label = "画面", Jpg = Eye.Jpeg(px, Whole, Eye.OutW, Eye.OutH) });
            else if (any)
            {
                if (area.Width < 420) { area.Inflate((420 - area.Width) / 2, 0); area.Intersect(Whole); } if (area.Height < 160) { area.Inflate(0, (160 - area.Height) / 2); area.Intersect(Whole); }
                double z = Math.Min(1, 1280.0 / area.Width); v.Images.Add(new Shot { Label = "変化した所 " + Box(area), Jpg = Eye.Jpeg(px, area, (int)(area.Width * z), (int)(area.Height * z)) });
            }
            if (strip != null) v.Images.Add(new Shot { Label = string.Format("コマ割り(番号順に古→新。画面の{0}を拡大)", Box(sv)), Jpg = strip });
            double m2 = Eye.Now;
            // 切り替わりの途中で部品が1つも読めなかったら、落ち着くのを待って見直す。番号の無い画面を返すと、往復が1つ増える
            if (again < 2 && fg == viewWin && told.Count > 3 && task.Result.Count == 0 && !Eye.Flowing()) { Eye.Settle(90, 700, Halt); return Look(mode, film, 1200, again + 1); }
            // 読んでいる間に画面が大きく変わったら、絵と部品が食い違う。落ち着いた姿を見せ直す
            if (again < 2 && task.Wait(budget) && Eye.LastChange > cut && Eye.Now - t < 1200 && !Eye.Flowing()) { var ch = Rectangle.Intersect(Eye.Area(cut), Whole); if (ch.Width * (double)ch.Height > Eye.W * (double)Eye.H * 0.03) { Log.W("  見直す: 読んでいる間に変わった " + Box(ch)); Eye.Settle(90, 700, Halt); return Look(mode, film, budget, again + 1); } }
            // 部品はあるのに絵がまだ出ていないなら、描かれてから見せる
            if (again < 2 && Eye.Now - actAt < 3000 && Shown(fg))
            {
                var due = task.Result.Where(i => Drawn.Contains(i.Kind) && i.Name != "" && i.Box.Width >= 8 && i.Box.Height >= 8).ToList(); int no = due.Count(i => Eye.Blank(px, i.Box)); string room = AppKey(fg) + "|" + Native.Title(fg);
                if (no >= 4 && no * 5 >= due.Count && !bare.Contains(room)) { double w = Eye.Now; while (Eye.Now - w < 700 && !Eye.AnyChange(cut) && !Halt()) Thread.Sleep(6); if (!Eye.AnyChange(cut)) bare.Add(room); else { Eye.Settle(110, 1200, Halt); Log.W(string.Format("  絵がまだ出ていなかった 部品{0}/{1} 待ち{2:0}ms", no, due.Count, Eye.Now - w)); return Look(mode, film, budget, again + 1); } }
            }
            v.Images.AddRange(Extra); Extra.Clear(); items = task.Result; seen = px; seenAt = cut; viewAt = cut; viewWin = fg; v.Diff = !full; diffs = full ? 0 : diffs + 1;

            double m3 = Eye.Now; sb.Append("前面: ").Append(Shown(fg) ? Native.Title(fg) + " (" + Native.ProcName(fg) + ")" : "(許可されていないアプリ)"); if (Eye.Org != Point.Empty) sb.Append(" 別の画面を表示中");
            if (full) { sb.Append("\n画面: ").Append(Eye.W).Append('×').Append(Eye.H).Append(" 拡大率").Append(Native.Zoom(fg)).Append('%'); var o = Reader.Wins().Where(h => h != fg && !Hand.IsOwn(h) && Shown(h) && Native.Title(h) != "" && Native.Title(h) != "Program Manager" && !Native.Class(h).Contains("Popup")).Take(8).Select(Native.Title).ToList(); if (o.Count > 0) sb.Append("\n他の窓: ").Append(string.Join(" / ", o)); }
            sb.Append("\n動き: ").Append(since > 0 ? Eye.MotionText(since, film || actAt < since || Eye.Flowing()) : Since(v, px)); if (Eye.Roaming()) sb.Append(Moves.Report(Front()));
            if (v.Images.Count > 0) sb.Append("\n画像: ").Append(string.Join(" / ", v.Images.Select((x, i) => (i + 1) + "枚目=" + x.Label))); if (v.Images.Any(x => x.Label != "画面")) sb.Append("\n座標[x,y]は拡大図や切り抜きの中ではなく、常に画面全体(幅1280)で指定する");
            var now = new Dictionary<int, Item>(); foreach (var i in items) now[i.Id] = i;
            if (full) { if (items.Count == 0) sb.Append("\n部品: 取得できず。画像の[x,y]か文字で指定"); else sb.Append("\n部品([番号] 種類 \"名前\"=\"値\" @中心x,y。click などには [ ] の中の番号を書く):\n").Append(Reader.Describe(items, Inner)); }
            else if (items.Count > 0)
            {
                var add = items.Where(i => !told.ContainsKey(i.Id)).ToList(); var gone = told.Values.Where(i => !now.ContainsKey(i.Id)).ToList();
                var mod = items.Where(i => told.ContainsKey(i.Id) && Differs(told[i.Id], i)).ToList();
                bool same = add.Count + gone.Count + mod.Count == 0; if (same) sb.Append("\n部品の変化なし(前の番号のまま使える)");
                bool every = items.Count <= 70; Func<List<Item>, string> brief = l => every ? " " + string.Join(", ", l.Take(40).Select(i => "[" + i.Id + "]" + i.Name)) : "\n" + Reader.Describe(l);
                if (add.Count > 0) sb.Append("\n増えた部品:").Append(brief(add)); if (mod.Count > 0) sb.Append("\n変わった部品:").Append(brief(mod));
                if (gone.Count > 0) sb.Append("\n消えた部品: ").Append(string.Join(", ", gone.Take(40).Select(i => "[" + i.Id + "]" + i.Name))); if (same) { } else if (every) sb.Append("\nいまの部品すべて:\n").Append(Reader.Describe(items, Inner)); else sb.Append("\nほかの部品は前の番号のまま");
            }
            double m4 = Eye.Now; if (Only != null && m4 - t > 150) Log.W(string.Format("  見る内訳: 写し{0:0} 絵{1:0} 部品待ち{2:0} 文{3:0}", m1 - t, m2 - m1, m3 - m2, m4 - m3)); told = now; loose = false; v.Text = sb.ToString(); Learn(items); before.Clear();
            var fr = Rectangle.Intersect(Native.Frame(fg), Whole); int wide = Eye.W; var foc = items.FirstOrDefault(i => i.Focus); var cp = System.Windows.Forms.Cursor.Position; cp.Offset(-Eye.Org.X, -Eye.Org.Y); var und = items.Where(i => i.Box.Contains(cp) && i.Box.Width * i.Box.Height < 40000).OrderBy(i => i.Box.Width * i.Box.Height).FirstOrDefault() ?? items.FirstOrDefault(i => (i.Kind == "check" || i.Kind == "radio") && cp.X > i.Box.Right && cp.X < i.Box.Right + 400 && cp.Y >= i.Box.Top - 6 && cp.Y <= i.Box.Bottom + 6);      // 添え字に載っても丸や四角の色が変わる
            Seen = fr.Width < 80 || fr.Height < 40 || fr.X < 0 || fr.Y < 0 ? null : new Sight { Win = fr, Moving = Eye.Flowing(), Lines = old, Ids = items.Select(i => i.Id).ToArray(), Under = und == null ? Rectangle.Empty : und.Box, Focus = foc == null || foc.Kind != "edit" ? Rectangle.Empty : foc.Box, Look = Task.Run(() => Sight.Tiles(px, wide, fr)),
                Parts = Native.ProcName(fg) + "|" + Native.Title(fg) + "|" + string.Join("\n", items.Select(i => i.Kind + "\t" + i.Name + "\t" + i.Value + "\t" + i.State + "\t" + i.Near + "\t" + i.Off + i.Focus + i.Secret + i.Box)) };
            Log.W(string.Format("見る {0:0}ms 並び待ち{4:0}ms 部品{1}({2:0}ms) {3}", Eye.Now - t, items.Count, Reader.ItemsMs, full ? "全体" : any ? "変化のみ " + Box(area) : "変化なし", calm)); return v;
        }
        // 前に開いて中身を知っているメニューなら、その項目名
        string Inner(Item i) { if (Paged || !(i.Folded || i.Kind == "button" && Opener.IsMatch(i.Name))) return null; var l = Known(Tag(i)); return l == null ? null : string.Join(", ", l); }
        static bool Differs(Item a, Item b) { return a.Name != b.Name || a.Value != b.Value || a.State != b.State || a.Off != b.Off || a.Focus != b.Focus || Math.Abs(a.Center.X - b.Center.X) + Math.Abs(a.Center.Y - b.Center.Y) > 6; }

        // ---- 対象を座標にする ----
        public class Hit { public AutomationElement El; public Point P; public string Name, Kind = "", Via; public bool Secret; public Rectangle Box; public double At = Eye.Now; }
        public static bool Num(object o) { return o is int || o is double || o is decimal || o is long; }
        public static int I(object o) { return (int)Math.Round(Convert.ToDouble(o)); }
        public static object[] Arr(object o) { return o is ArrayList ? ((ArrayList)o).ToArray() : o as object[]; }
        public Point Real(object[] a) { if (a == null || a.Length < 2 || !Num(a[0]) || !Num(a[1])) throw new OpError("座標は[x,y]"); return new Point(Math.Max(0, Math.Min(Eye.W - 1, (int)(Convert.ToDouble(a[0]) * Eye.Scale))), Math.Max(0, Math.Min(Eye.H - 1, (int)(Convert.ToDouble(a[1]) * Eye.Scale)))); }
        public Rectangle RealBox(object o) { var a = Arr(o); if (a == null || a.Length < 4) throw new OpError("範囲は[x,y,幅,高さ]"); var p = Real(a); return Rectangle.Intersect(new Rectangle(p.X, p.Y, Math.Max(4, (int)(Convert.ToDouble(a[2]) * Eye.Scale)), Math.Max(4, (int)(Convert.ToDouble(a[3]) * Eye.Scale))), Whole); }

        // 見せたときの部品が同じ名前で同じ場所にあるか。押した後の色の変化を、中身の変化と取り違えないため
        bool Stays(Point p)
        {
            var it = items.Where(i => i.Name != "" && i.Kind != "canvas" && i.Box.Contains(p)).OrderBy(i => (long)i.Box.Width * i.Box.Height).FirstOrDefault(); if (it == null) return false;
            try { var c = it.El.Current; return !c.IsOffscreen && Reader.Norm(c.Name).Contains(Reader.Norm(it.Name)) && Reader.BoxOf(c.BoundingRectangle).Contains(p); } catch { return false; }
        }
        // ---- 閉じたメニューの中 ----
        // 「アプリ|部品」を開くと出てくる項目の名前。動いている間だけ覚え、ファイルには残さない
        static readonly Dictionary<string, List<string>> inside = new Dictionary<string, List<string>>(); static readonly Dictionary<string, double> learnt = new Dictionary<string, double>(); HashSet<string> before = new HashSet<string>();
        static readonly Regex Opener = new Regex(@"^(ナビゲーション(を開く| ?メニュー)?|(アプリ ?)?メニュー|その他|(その他|詳細)の?オプション|もっと見る|(open )?navigation( menu)?|menu|more( options)?|see more)$", RegexOptions.IgnoreCase);
        static string Room(string name) { return AppKey(Hand.External()) + "|" + Reader.Norm(name); }
        static bool Paged { get { return Native.Class(Hand.External()).StartsWith("Chrome_"); } }       // Web の画面。中身がページごとに変わるので、覚えも探しもしない
        HashSet<string> Stage() { var l = Reader.Items; return new HashSet<string>(l.Select(i => (i.Kind == "doc" ? "doc " : "") + (i.Key ?? i.Name))); }
        static HashSet<string> Keys(List<Item> l) { return new HashSet<string>(l.Select(i => i.Key ?? i.Name)); }
        static void Keep(string name, List<string> l) { l = l.Where(x => x != "").Distinct().Take(16).ToList(); if (l.Count == 0) return; lock (inside) { if (inside.Count > 300) inside.Clear(); inside[Room(name)] = l; learnt[Room(name)] = Eye.Now; } }
        static bool Fresh(string name) { double t; lock (inside) return learnt.TryGetValue(Room(name), out t) && Eye.Now - t < 600000; }      // メニューの中身はめったに変わらない。開け閉めはアプリを重くするので、何度も繰り返さない
        static List<string> Known(string name) { List<string> l; lock (inside) return inside.TryGetValue(Room(name), out l) ? l : null; }
        // 押した物の先に新しく出てきた項目を覚える
        void Learn(List<Item> now)
        {
            if (hitName == null || before.Count == 0 || Paged || !Regex.IsMatch(hitKind, "^(button|menu|item|tab)$")) return; var l = now.Where(i => !before.Contains(i.Key ?? i.Name) && i.Name != hitName && !i.Secret && i.Kind != "doc").ToList(); if (l.Count > 1 && l.Count < 60 && hitRoom == Room(hitName)) Keep(hitName, l.Select(i => i.Name).ToList());
        }
        // 共通の語(英字)か、共通の2文字(かな漢字)があるか
        static bool Kin(string a, string b)
        {
            a = a.ToLowerInvariant(); b = b.ToLowerInvariant(); if (Regex.Matches(a, "[a-z]{3,}").Cast<Match>().Any(m => Regex.IsMatch(b, "(?<![a-z])" + m.Value + "(?![a-z])"))) return true;
            for (int i = 0; i + 1 < a.Length; i++) if (a[i] > 0x3000 && a[i + 1] > 0x3000 && b.Contains(a.Substring(i, 2))) return true; return false;
        }
        public string[] Next;       // 見る前に書いた手順で、続けて押す物の名前
        List<Item> dugIn; double dugAt; string via;
        static readonly Regex Outer = new Regex("copilot|共有|share|サインイン|sign ?in|アカウント|account|通知|notification", RegexOptions.IgnoreCase);       // 開くだけで外とやり取りしうる物は、探すためには開かない
        bool Holds(string s) { return !Paged && Reader.Items.Any(i => !i.Off && (i.Folded || Opener.IsMatch(i.Name)) && !(prevOp == "click" && i.Name == hitName) && (Known(Tag(i)) ?? new List<string>()).Any(x => Reader.Alike(x, s))); }
        static string Tag(Item i) { return i.Near == null ? i.Name : i.Name + " " + i.Near; }
        // 画面に見当たらない名前を、閉じたメニューの中から探す。開くだけで、何も選ばない。見つかれば開いたまま返す
        Item Dig(string s)
        {
            if (Paged || Reader.Norm(s).Length < 2) return null; double t0 = Eye.Now; var was = Reader.Look(400, false); dugIn = was; dugAt = t0; via = null; var keys = Keys(was); var wins = new HashSet<IntPtr>(Reader.Wins()); bool open = false;
            Func<Item, int> near = i => { var l = Known(Tag(i)); if (l != null && l.Any(x => Reader.Alike(x, s))) return 9; if (l != null && Fresh(Tag(i))) return 0; return i.Folded && (Kin(Tag(i), s) || Next != null && Next.Any(x => Kin(Tag(i), x))) ? 4 : Opener.IsMatch(i.Name) ? 3 : i.Folded && i.Kind == "button" ? 2 : i.Folded && i.Kind == "menu" ? 1 : 0; };
            var all = was.Where(i => !i.Off && i.Name != "" && Regex.IsMatch(i.Kind, "^(button|menu|item|tab)$") && Guard.Click(i.Name) == null && !Outer.IsMatch(i.Name) && !(i.Kind == "menu" && Regex.IsMatch(i.Name, "^(システム|system)$", RegexOptions.IgnoreCase))).Select(i => new { i, v = near(i) }).Where(x => x.v > 0).OrderByDescending(x => x.v).Take(12).Select(x => x.i).ToList(); Item last = null; var pops = new List<IntPtr>(); Action close = () => { if (!open) return; Open(last, false); open = false; foreach (var p in pops) Reader.Shut(p); pops.Clear(); };
            if (Next != null && was.Any(i => (i.Folded || Opener.IsMatch(i.Name)) && !i.Off && (Known(Tag(i)) ?? new List<string>()).Any(x => Next.Any(w => (Kin(Tag(i), w) || Kin(Tag(i), s)) && Reader.Alike(x, w))))) return null;      // 続きの物のありかを、もう知っている
            Log.W(string.Format("  閉じたメニューを探し始める: {0} ({1:0}ms 後)", s, t0 - actAt));
            foreach (var i in all)
            {
                if (Halt() || Eye.Now - t0 > 1300 || Watch.LastUser > t0) break; double t = Eye.Now; close(); foreach (var w in Reader.Wins()) wins.Add(w); open = Open(i, true); last = i; if (!open) continue; List<Item> fresh = new List<Item>(); Item m = null; IntPtr pop = IntPtr.Zero;
                while (Eye.Now - t < (pop != IntPtr.Zero ? 250 : 400) && !Halt())
                {   // 開いた中身は、たいてい別の小窓に出る。小窓だけを読めば速い
                    if (pop == IntPtr.Zero) pop = Reader.Wins().FirstOrDefault(w => !wins.Contains(w) && !Hand.IsOwn(w) && Regex.IsMatch(Native.Class(w), "Popup|^#32768$")); if (pop != IntPtr.Zero && !pops.Contains(pop)) pops.Add(pop);
                    if (pop != IntPtr.Zero) fresh = Reader.Peek(pop); else if (Eye.Now - t > 160) { Reader.Drop(); fresh = Reader.Look(400, false).Where(x => !keys.Contains(x.Key ?? x.Name)).ToList(); }
                    m = Reader.Match(fresh, s) ?? Reader.Loose(fresh, s); if (m != null || fresh.Count > 1) break; Thread.Sleep(10);
                }
                Log.W(string.Format("  「{0}」の中を探す: {1} {2:0}ms {3}項目", i.Name, m == null ? "なし" : m.Name, Eye.Now - t, fresh.Count)); if (fresh.Count > 0) Keep(Tag(i), fresh.Select(x => x.Name).ToList());
                if (m != null) { t = Eye.Now; while (Eye.Now - t < 160 && Eye.Now - Eye.LastChange < 40) Thread.Sleep(5); via = i.Near ?? i.Name; return m; }
                if (Next != null && Next.Any(w => (Kin(Tag(i), w) || Kin(Tag(i), s)) && fresh.Any(x => Reader.Alike(x.Name, w)))) break;       // 探している物は無くても、続きの物が見つかった
            }
            close(); Reader.Drop(); return null;
        }
        // 見る前に書いた手順で、開くボタンの名前だけが違っていたか。続けて押す物が、名前の通じる閉じたメニューの中にあるなら、その1手は要らない。
        // 押せていない操作を飛ばして先へ進むので、続きの物が今の画面に見えている場合(前の1手が開くボタンだったとは限らない)は飛ばさない
        public string Past(string x, string y, string z)
        {
            if (y == null || Paged) return null; var now = dugIn != null && Eye.Now - dugAt < 2500 ? dugIn : Reader.Look(400, false); Func<string, string, bool> holds = (m, w) => { var l = Known(m); return w != null && l != null && l.Any(n => Reader.Alike(n, w)) && (Kin(m, w) || Kin(m, x)); };
            var v = Reader.Match(now, y) ?? Reader.Loose(now, y); if (v != null) return v.Folded && holds(Tag(v), z) ? v.Name : null; var i = now.FirstOrDefault(q => !q.Off && (q.Folded || Opener.IsMatch(q.Name)) && holds(Tag(q), y)); return i == null ? null : i.Name;
        }
        // マウスを使わずに開く・閉じる。開閉の仕組みが無い物は、押した物と同じ扱いにする
        static bool Open(Item i, bool on)
        {
            var t = Task.Run(() => { try { object p; if (i.El.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) { if (on) ((ExpandCollapsePattern)p).Expand(); else ((ExpandCollapsePattern)p).Collapse(); return true; } if (!on && i.Kind != "button") return true; if (i.El.TryGetCurrentPattern(InvokePattern.Pattern, out p)) { ((InvokePattern)p).Invoke(); return true; } if (on && i.El.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) { ((SelectionItemPattern)p).Select(); return true; } } catch { } return false; });
            return t.Wait(600) && t.Result;
        }
        static Hit Of(Item i) { return new Hit { P = i.Center, Name = i.Name, Kind = i.Kind, Secret = i.Secret, Box = i.Box, El = i.El }; }
        public Hit Find(object t, int ms, bool deep = false, bool field = false)
        {
            var a = Arr(t);
            if (a != null && a.Length == 3 && a[0] is string && Num(a[1]) && Num(a[2]))
            {   // 部品の中の位置(横%,縦%)
                var w = Find(a[0], ms); if (w.Box.Width < 4 || w.Box.Height < 4) throw new OpError("大きさの分からない物の中は指せない: " + a[0]); Func<object, int, int, int> part = (v, from, size) => from + (int)Math.Round((size - 1) * Math.Max(0, Math.Min(100, Convert.ToDouble(v))) / 100);
                var at = new Point(part(a[1], w.Box.X, w.Box.Width), part(a[2], w.Box.Y, w.Box.Height)); return new Hit { P = at, Box = new Rectangle(at.X - 20, at.Y - 20, 40, 40), Secret = w.Secret };
            }
            if (a != null && a.Length >= 2)
            {
                var p = Real(a); if (seen == null || seen.Length != Eye.W * Eye.H * 4) return new Hit { P = p, Box = new Rectangle(p.X - 20, p.Y - 20, 40, 40) };
                Point q; var f = Eye.Track(seen, p, p, 260, out q);
                if (f == Eye.Found.Moved)
                {   // 動いている物は、次のコマとの差から少し先を狙う
                    double t1 = Eye.Now; long fr = Eye.Frames; while (Eye.Frames == fr && Eye.Now - t1 < 40) Thread.Sleep(1);
                    Point q2; double dt = Math.Max(4, Eye.Now - t1);
                    if (Eye.Track(seen, p, q, 60, out q2) == Eye.Found.Moved) { double lead = Math.Min(2.0, 22 / dt); q = new Point(q2.X + (int)((q2.X - q.X) * lead), q2.Y + (int)((q2.Y - q.Y) * lead)); }
                    Log.W(string.Format("  追尾 {0},{1} → {2},{3}", p.X, p.Y, q.X, q.Y)); return new Hit { P = q, Box = new Rectangle(q.X - 20, q.Y - 20, 40, 40) };
                }
                if (f == Eye.Found.Lost && Eye.ChangedSince(seenAt, new Rectangle(p.X - 20, p.Y - 20, 40, 40)) != null && !Stays(p)) throw new OpError("その場所の表示はもう変わっている");
                return new Hit { P = p, Box = new Rectangle(p.X - 20, p.Y - 20, 40, 40) };
            }
            if (Num(t))
            {
                var it = items.FirstOrDefault(i => i.Id == I(t)); if (it == null) { items = Reader.Look(450, true); it = items.FirstOrDefault(i => i.Id == I(t)); }   // 背面で見た番号も同じ部品なら使える
                if (it == null) throw new OpError("その番号の部品はない: " + I(t));
                try { var c = it.El.Current; var r = c.BoundingRectangle; if (r.IsEmpty || c.IsOffscreen) throw new OpError("部品はもう見えない: " + it.Name); it.Box = Rectangle.Intersect(Reader.BoxOf(r), Whole); }
                catch (Exception) { if (it.Name == "") throw new OpError("部品はもうない"); return Find(it.Name, 1500); }   // 作り直された一覧では同じ名前で探し直す
                return new Hit { P = it.Center, Name = it.Name, Kind = it.Kind, Secret = it.Secret, Box = it.Box, El = it.El };
            }
            string s = t as string; if (string.IsNullOrEmpty(s)) throw new OpError("対象が読めない");
            var mv = Regex.Match(s, @"^動く物\s*(\d+)$"); if (mv.Success) { bool twin; var at = Moves.Aim(int.Parse(mv.Groups[1].Value), Front(), out twin); if (twin) throw new OpError("同じ色と大きさの動く物が複数あり、番号の相手がどれか確かめられない。まだ押していない。見分けが付かないなら、当てずっぽうで押さずに利用者へ知らせる"); if (at == null) throw new OpError("その動く物はもう見えない"); return new Hit { P = at.Value, Box = new Rectangle(at.Value.X - 20, at.Value.Y - 20, 40, 40) }; }
            bool dug = false; int far = 0; long farSeq = -1; Func<bool> bring = () => { if (!(deep || field) || far > 1 || farSeq == Eye.SeqAll) return false; far++; farSeq = Eye.SeqAll; return Bring(s, field); };
            bool rivaled = false; Func<Rectangle, bool> rival = b => { if (!Paged || rivaled || !(deep || field)) return false; rivaled = true; return Rival(s, field, b); };
            double t0 = Eye.Now, still = 0; Func<bool> calm = () => Eye.Now - Math.Max(prevAt, Eye.LastChange) > 350 || Blind > 0 && !Paged && Eye.Ticking(prevAt + 100) && !Eye.Spinning(Whole);       // しばらく何も起きていない画面なら、これから現れる物もない
            Func<Hit> dig = () => { dug = true; still = Eye.LastChange; var d = Dig(s); return d == null ? null : new Hit { P = d.Center, Name = d.Name, Kind = d.Kind, Secret = d.Secret, Box = d.Box, El = d.El, Via = via }; }; long ocrSeq = -1; var num = Regex.Match(s, @"^#?(\d{1,3})$");
            while (true)
            {
                var all = Reader.Look(400, false); var m = Reader.Match(all, s); if (m == null && Reader.Late && Eye.Now - t0 < ms && !Halt()) continue;      // 古い一覧で「無い」と決めない
                if (m == null && field) { m = Reader.Field(Reader.Items, s); if (m != null) Log.W("  呼び方の違い: " + s + " → " + m.Name); } if (m == null && Blind == 0 && num.Success && items.Any(i => i.Id == int.Parse(num.Groups[1].Value))) return Find(int.Parse(num.Groups[1].Value), ms);     // 番号を文字で渡されたとき
                if (m != null && Reader.Norm(m.Name) == Reader.Norm(s))
                {   // 同じ名前が並ぶときに黙って先頭を押すと、押し間違いになる
                    var tw = Reader.Twins(all, m); if (tw.Count > 1) throw new OpError("「" + s + "」が" + tw.Count + "個ある。番号で指す: " + string.Join(", ", tw.Take(14).Select(i => i.Id + (i.Near != null ? "〔" + i.Near + "〕" : "(" + (int)(i.Center.X / Eye.Scale) + "," + (int)(i.Center.Y / Eye.Scale) + ")"))));
                }
                if (m != null) { try { var r = m.El.Current.BoundingRectangle; if (!r.IsEmpty) { var b = Reader.BoxOf(r); return new Hit { P = new Point(b.X + b.Width / 2, b.Y + b.Height / 2), Name = m.Name, Kind = m.Kind, Secret = m.Secret, Box = b, El = m.El }; } } catch { } }
                if ((deep || field) && known == s) { known = null; if (bring()) { t0 = Eye.Now; continue; } }      // 直前の when が画面の外で見つけている
                if (deep && !dug && Holds(s)) { var d = dig(); if (d != null) return d; }
                if (ocrSeq != Eye.SeqAll && Eye.Now - Eye.LastChange > 60)
                {
                    ocrSeq = Eye.SeqAll; var b = Reader.FindText(s, Eye.Snapshot(), Front()); if (b == null && Grants == null && Eye.Now - t0 > 1200)
                    {   // 窓の外は、前の窓が出したメニューとタスクバーだけ。後ろにある別のアプリの文字を押さない
                        b = Reader.FindText(s, Eye.Snapshot()); if (b != null) { var fw = Hand.External(); var bw = WinAt(new Point(b.Value.X + b.Value.Width / 2, b.Value.Y + b.Value.Height / 2)); if (bw != fw && !Taskbar(bw) && Native.GetWindow(bw, 4) != fw) b = null; }
                    }
                    if (b != null && rival(b.Value)) { t0 = Eye.Now; continue; }
                    if (b != null) Log.W(string.Format("  絵の文字で見つけた: {0} 部品{1} {2:0}ms", Box(b.Value), Reader.Items.Count, Eye.Now - t0)); if (b != null) return new Hit { P = new Point(b.Value.X + b.Value.Width / 2, b.Value.Y + b.Value.Height / 2), Name = s, Box = b.Value };
                }
                if (Halt()) throw new OpError("中断");
                if (calm() || Eye.Now - t0 > 250 && Eye.Now - Eye.LastChange > 120) { var near = Reader.Loose(Reader.Look(400, false), s); if (near != null) { Log.W("  呼び方の違い: " + s + " → " + near.Name); return Find(near.Id, ms); } }
                bool idle = Eye.Now - Math.Max(t0, dug ? still : Eye.LastChange) > (Blind == 2 ? 300 : Blind == 1 && !Paged ? 600 : 900) && !Loading(Whole, true);      // 画面が止まっていて見つからないなら早めに諦める。読み込み中なら待つ
                if (Eye.Spinning(Front()) && Eye.Now - t0 < ms) { Thread.Sleep(20); continue; }      // ページの中身がまだ出ていない
                bool rest = calm(); if ((deep || field) && !dug && (rest || Eye.Now - t0 > 280 && Eye.Now - Eye.LastChange > 150) && !Loading(Whole, true))
                {   // 絵からは読み違えた文字も、部品の側の文字なら正確
                    if (rest && !calm()) continue;       // 確かめている間に、待っていた画面が出た
                    var ln = Reader.Lines(Hand.External(), Front()).Where(x => Reader.Norm(x.Key) == Reader.Norm(s)).ToList(); if (field && ln.Count > 0) { var fd = Reader.Beside(Reader.Items, ln[0].Value); if (fd != null) return Of(fd); } else if (ln.Count == 1) { var b = ln[0].Value; if (rival(b)) { t0 = Eye.Now; continue; } return new Hit { P = new Point(b.X + b.Width / 2, b.Y + b.Height / 2), Name = s, Box = b }; }
                    if (Paged && bring()) { t0 = Eye.Now; continue; }
                    dug = true; still = Eye.LastChange; var d = deep ? dig() : null; if (d != null) return d; if (!Paged && bring()) { t0 = Eye.Now; continue; } if (rest && Blind > 0 && !Paged && calm()) throw new OpError("見つからない: " + s); }      // 見てから書かれた名前や Web の画面では、遅れて出てくる物をもう少し待つ
                if (Eye.Now - t0 > ms || idle) { if (bring()) { t0 = Eye.Now; continue; } throw new OpError("見つからない: " + s); } Thread.Sleep(12);
            }
        }
        // ---- 画面の外 ----
        string hauled, known; HashSet<string> stage = new HashSet<string>();      // 直前の操作をする前に見えていた部品。ページが入れ替わったかを見分ける
        static readonly HashSet<string> Pushes = new HashSet<string> { "button", "link", "menu", "tab", "check", "radio", "combo", "edit" }, Enters = new HashSet<string> { "edit", "combo", "check", "radio", "slider", "spin" };
        // 名前がぴったり同じ物が画面の外に1つだけあれば、見える所まで送る。押すかどうかは、このあと画面の中で探し直してから、いつもの確かめを通して決める
        bool Bring(string s, bool field)
        {
            var l = Reader.Far(Hand.External(), s, 1800); if (l.Count == 0 || Halt()) return false; var g = l.Where(i => (field ? Enters : Pushes).Contains(i.Kind)).ToList(); if (g.Count == 0) g = l;
            var one = new List<Item>(); foreach (var i in g.OrderByDescending(x => (long)x.Box.Width * x.Box.Height)) if (!one.Any(x => x.Box.IntersectsWith(i.Box))) one.Add(i);      // 見出しと、その中の文字のように、重なっている物は1つに数える
            if (one.Count > 1) throw new OpError("「" + s + "」は今の画面に無く、画面の外に" + one.Count + "個ある。どれか決められないので、scroll で見える所まで送って番号で指す");
            if (!Haul(one[0].El)) return false; hauled = s; return true;
        }
        // 見えているのはただの文字(見出しなど)で、同じ名前のボタンや欄が画面の外に1つだけあるなら、そちらが相手。文字そのものが押せる作り(指の形のカーソル)なら、見えている方を採る
        bool Rival(string s, bool field, Rectangle b)
        {
            if (field && Reader.Beside(Reader.Items, b) != null) return false; var one = new List<Item>(); foreach (var i in Reader.Far(Hand.External(), s, 900).Where(i => (field ? Enters : Pushes).Contains(i.Kind))) if (!one.Any(x => x.Box.IntersectsWith(i.Box))) one.Add(i); if (one.Count != 1 || Halt()) return false;
            if (!field) { var p = new Point(b.X + b.Width / 2, b.Y + b.Height / 2); GateAt(p); Hand.Glide(p, Halt); for (int k = 0; k < 5 && !Halt(); k++) { Thread.Sleep(20); if (Native.HandCursor()) return false; } }
            if (Halt() || !Haul(one[0].El)) return false; Log.W("  見出しではなく、画面の外の " + one[0].Kind + " を採る"); hauled = s; return true;
        }
        // 部品を見える所まで送り、止まるのを待つ
        bool Haul(AutomationElement e)
        {
            double t = Eye.Now; Func<bool> send = () => { var go = Task.Run(() => { try { object p; if (!e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p)) return false; ((ScrollItemPattern)p).ScrollIntoView(); return true; } catch { return false; } }); return go.Wait(900) && go.Result; }; if (!send()) return false;
            Func<Rectangle> at = () => { try { var c = e.Current; return c.IsOffscreen ? Rectangle.Empty : Reader.BoxOf(c.BoundingRectangle); } catch { return Rectangle.Empty; } }; Func<Rectangle> rest = () => { double u = Eye.Now, since = u, sent = u; var b = at(); while (Eye.Now - u < 1600 && !Halt()) { Thread.Sleep(20); var c = at(); if (c.IsEmpty && Eye.Now - sent > 250) { sent = Eye.Now; send(); }      // ブラウザは、中身を知らせ始めた直後の指示を黙って捨てることがある
                if (c != b) { b = c; since = Eye.Now; } else if (!b.IsEmpty && Eye.Now - since > 90) break; } return b; };
            var box = rest(); if (box.IsEmpty) return false; var f = Front();
            // ページの上や下に固定された帯の裏に入ることがある。隠れていたら、窓の中央の側へ少しずつ送る
            for (int k = 0; k < 3 && !Halt(); k++)
            {
                var mid = new Point(box.X + box.Width / 2, box.Y + Math.Min(box.Height / 2, 40)); string by = f.Contains(mid) ? Reader.Covered(e, mid) : "窓の外"; if (box.Height > f.Height * 0.6 || by == null || by == "手前の画面" && mid.Y > f.Y + 220 && mid.Y < f.Bottom - 140) break;      // 端から離れていて、相手の名前も無いなら、背景を大まかに返しただけ
                var c = new Point(f.X + f.Width / 2, f.Y + f.Height / 2); GateAt(c); Hand.Glide(c, Halt); Hand.Scroll(mid.Y > c.Y ? "down" : "up", 2); Thread.Sleep(60); var b = rest(); if (b.IsEmpty || b == box) break; box = b;
            }
            Eye.Settle(60, 400, Halt); Reader.Drop(); Log.W(string.Format("  見える所まで送った {0:0}ms {1}", Eye.Now - t, Box(box))); return true;
        }

        // ---- 操作 ----
        // 書きかけの物を持たない道具のアプリ。もう開いていれば、もう1つ開かずにそれを使う
        static readonly Regex Plain = new Regex("^(電卓|calculator|設定|settings|文字コード表|character map|クロック|clock|タスク マネージャー|task manager)$", RegexOptions.IgnoreCase);
        static readonly HashSet<string> Quiet = new HashSet<string> { "expect", "when", "say", "clear", "circle", "arrow", "zoom", "shot", "watch", "wait", "cursor", "confirm", "clip", "display", "windows" };
        // 別の窓として開いたメニューが残っていると、外を押した最初の1回は、メニューを閉じるだけで終わる。先に閉じておく
        // 開いたままで、まだ何も選ばれていないメニューの項目
        public List<string> Menu()
        {
            var fore = Hand.External(); var f = Reader.Wins().Where(w => w != fore && Native.Class(w).Contains("Popup") && Native.GetWindow(w, 4) == fore).Select(w => Native.Frame(w)).ToList(); if (f.Count == 0) return new List<string>();
            var l = Reader.Look(60, false).Where(i => i.Kind == "menu" && i.Name != "" && f.Any(r => r.Contains(i.Center))).Select(i => i.Name).Distinct().ToList(); return l.Count > 1 ? l : new List<string>();
        }
        void Unpicked() { var left = Menu(); if (left.Count > 0) throw new OpError("メニューが開いたままで、項目がまだ選ばれていない。項目を押してから続ける。いまの項目: " + string.Join(", ", left.Take(20))); }
        // 部品の情報だけが先に届いて、絵がまだ無い物は、押しても効かない。描かれるまで少し待つ
        bool Undrawn(Hit h)
        {
            if (h.El == null || !Drawn.Contains(h.Kind) || Eye.Now - Math.Max(prevAt, Eye.LastChange) > 1500 || !Eye.Blank(null, h.Box)) return false; double t = Eye.Now; while (Eye.Now - t < 600 && !Halt() && Eye.Blank(null, h.Box)) Thread.Sleep(6);
            Log.W(string.Format("  描かれるのを待った {0:0}ms", Eye.Now - t)); return true;
        }
        // 同じ部品がまだあれば、今の位置に合わせる。名前で探し直すと、開いたメニューの中の物を見失うことがある
        bool Again(Hit h)
        {
            try { var c = h.El.Current; var r = c.BoundingRectangle; if (r.IsEmpty || c.IsOffscreen) return false; var b = Rectangle.Intersect(Reader.BoxOf(r), Whole); if (b.Width < 3 || b.Height < 3) return false; h.P = new Point(h.P.X + b.X - h.Box.X, h.P.Y + b.Y - h.Box.Y); h.Box = b; return b.Contains(h.P); }
            catch { return false; }
        }
        // 見つけてから押すまでの間に表示がずれると、前の位置にある隣の物を押してしまう。寄せたあとで位置を読み直し、ずれていれば追いかける
        // 部品の位置の知らせは絵より少し遅れるので、まわりごと動いた直後なら、落ち着くまで待ってから読む
        void Close(Hit h)
        {
            if (h.El == null) return; double t = Eye.Now, seenShift = 0;
            for (int k = 0; k < 8 && !Halt(); k++)
            {
                double last = Eye.Around(h.At, h.Box); while (last > 0 && Eye.Now - last < 70 && Eye.Now - t < 600 && !Halt()) { Thread.Sleep(5); last = Eye.Around(h.At, h.Box); }
                var p = h.P; bool still = !Again(h) || Math.Abs(h.P.X - p.X) + Math.Abs(h.P.Y - p.Y) < 4; if (still && last > seenShift && Eye.Now - last < 160 && Eye.Now - t < 600) { Thread.Sleep(15); continue; } seenShift = last;
                if (still) return; Log.W("  直前にずれたので追いかける " + p + " → " + h.P); h.At = Eye.Now; GateAt(h.P); Hand.Glide(h.P, Halt);
            }
        }
        // 欄を押して、本当にその欄に入ったかを確かめる。別の欄に入っていたら、何も打たずにやり直す
        void Into(Hit h)
        {
            string other = null;
            for (int k = 0; k < 4 && !Halt(); k++)
            {
                if (k > 0 && h.El != null && !Again(h)) { Haul(h.El); Again(h); } GateAt(h.P); Hand.Glide(h.P, Halt); Close(h); if (Halt()) return; if (h.El != null && k > 0) h.P = Reader.Reach(h.El, h.Box, h.P);
                Hand.Click(h.P, ""); Thread.Sleep(20); if (h.El == null || Reader.HasFocus(h.El, k == 0 ? 120 : 200)) return; other = Stranger(h); if (other == null && k > 0) return; if (other != null) Log.W("  別の欄に入った: " + other);
                if (k == 2) try { h.El.SetFocus(); if (Reader.HasFocus(h.El, 200)) return; } catch { }
            }
            if (!Halt()) throw new OpError("「" + h.Name + "」を押しても、別の欄(" + other + ")に入る。まだ何も入力していない");
        }
        // いま入力を受け取るのが、目当ての欄とは別の欄なら、その名前。中と外の入れ物の違いだけなら null
        string Stranger(Hit h)
        {
            var f = Reader.Focused(); if (f == null || f.El == null || !Regex.IsMatch(f.Kind, @"\.(Edit|ComboBox|Spinner)$") || f.Box.IsEmpty) return null; var c = Rectangle.Intersect(f.Box, h.Box); if (c.Width > 2 && c.Height > 2) return null;
            try { for (int k = 0; k < 2; k++) { var e = k == 0 ? f.El : h.El; var top = k == 0 ? h.El : f.El; for (int i = 0; i < 6 && e != null; i++) { if (Automation.Compare(e, top)) return null; e = TreeWalker.RawViewWalker.GetParent(e); } } } catch { } return f.Name == "" ? "名前なし" : f.Name;
        }
        static readonly HashSet<string> Drawn = new HashSet<string> { "button", "link", "menu", "tab", "item", "check", "radio", "combo" };
        static readonly HashSet<string> bare = new HashSet<string>();       // 待っても絵の出ない部品が多い窓
        double lap; void Lap(string what) { if (Only == null) return; double n = Eye.Now; if (what != null && n - lap > 60) Log.W(string.Format("    {0} {1:0}ms", what, n - lap)); lap = n; }
        void Closing()
        {
            if (prevOp != "click" || Eye.Now - prevAt > 1500 || hitEl == null || !Regex.IsMatch(hitName ?? "", @"^(OK|はい|適用|保存|完了|決定|閉じる|確定|キャンセル|yes|apply|save|done|close|cancel)$", RegexOptions.IgnoreCase)) return;
            double t = Eye.Now; bool gone = false; while (Eye.Now - t < 500 && !Halt() && !gone) { try { gone = hitEl.Current.IsOffscreen || hitEl.Current.BoundingRectangle.IsEmpty; } catch { gone = true; } if (!gone) Thread.Sleep(15); } if (gone) Eye.Settle(120, 600, Halt);
        }
        void Shut(Hit h)
        {
            var fore = Hand.External(); var pops = Reader.Wins().Where(w => w != fore && Native.Class(w).Contains("Popup") && Native.GetWindow(w, 4) == fore).ToList(); if (pops.Count == 0) return; if (pops.Any(w => Native.Frame(w).Contains(h.P))) { if (h.El == null || h.Kind == "menu") return; var top = Reader.At(h.P); if (top == null || Reader.Same(top.Name, h.Name) || Reader.Same(h.Name, top.Name)) return; }
            var menu = pops.FirstOrDefault(w => { var f = Native.Frame(w); return Reader.Look(400, false).Count(i => i.Kind == "menu" && f.Contains(i.Center)) > 1; }); if (menu == IntPtr.Zero) return;
            if (prevOp == "click" && Eye.Now - prevAt < 1500 && h.El != null && Folded(h.El) == null) Unpicked();      // 開いたばかりのメニューを放って別の操作へ移るのは、選び忘れ
            Log.W("  開いたままのメニューを閉じる"); double t = Eye.Now; Hand.Chord("escape"); while (Reader.Wins().Contains(menu) && Eye.Now - t < 300 && !Halt()) Thread.Sleep(8); Thread.Sleep(30);
        }
        static ExpandCollapseState? Folded(AutomationElement e) { try { object p; return e != null && e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p) ? ((ExpandCollapsePattern)p).Current.ExpandCollapseState : (ExpandCollapseState?)null; } catch { return null; } }
        AutomationElement hitEl; string hitName, hitKind = "", hitRoom; double prevAt; string prevOp = "";
        public string Do(string n, object[] a)
        {
            LastName = null; if (n == "clip" || !Quiet.Contains(n)) NeedDeal(); if (n == "drag" && a.Length == 5 && a.Skip(1).All(Num)) a = new object[] { n, new[] { a[1], a[2] }, new[] { a[3], a[4] } }; else if (n == "drag" && a.Length == 4 && a[1] is string && Arr(a[2]) != null && Arr(a[3]) != null) { var q = new[] { Arr(a[2]), Arr(a[3]) }; if (q.All(x => x.Length == 2 && x.All(Num))) a = q.All(x => x.All(y => Convert.ToDouble(y) <= 100)) ? new object[] { n, new[] { a[1], q[0][0], q[0][1] }, new[] { a[1], q[1][0], q[1][1] } } : new object[] { n, a[2], a[3] }; }
            else if ((n == "click" || n == "move") && a.Length == 4 && a[1] is string && Num(a[2]) && Num(a[3])) a = new object[] { n, new[] { a[1], a[2], a[3] } }; else if ((n == "click" || n == "move" || (n == "fill" || n == "scroll") && a.Length > 3) && a.Length > 2 && Num(a[1]) && Num(a[2])) a = new object[] { n, new[] { a[1], a[2] } }.Concat(a.Skip(3)).ToArray();     // 座標のかっこを忘れた物
            if (Only != null && (n == "open" && !Only.Split('|').Contains(Hand.Real(Convert.ToString(a.Length > 1 ? a[1] : ""))) && !Reader.Wins().Any(h => !Off(h) && Plain.IsMatch(Native.Title(h)) && Native.Title(h) == Hand.Real(Convert.ToString(a.Length > 1 ? a[1] : ""))) || (n == "focus" && !Reader.Wins().Any(h => !Off(h) && Native.Title(h).Contains(Convert.ToString(a.Length > 1 ? a[1] : "")))) || ((n == "key" || n == "hold") && a.Length > 1 && System.Text.RegularExpressions.Regex.IsMatch(Convert.ToString(a[1]), "win|alt.*tab", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))) throw new Refused("試験中は試験場の外へ出ない"); via = null; hauled = null; if (!Quiet.Contains(n)) { prevAt = actAt; prevOp = LastOp; actAt = Eye.Now; LastOp = n; Landed = false; flat0 = Eye.Flat(Front()); stage = Stage(); } string r = Do1(n, a); if (via != null && LastName != null) r = (r == null ? "" : r + "\n") + "「" + LastName + "」は「" + via + "」を開いて押した"; if (hauled != null) { r = (r == null ? "" : r + "\n") + "「" + hauled + "」は画面の外にあったので、見える所まで送った"; hauled = null; } Named += " " + LastName; if (n == "type" || n == "fill" || n == "clip") Typed++; Note(n, a); return r;
        }
        // あとで Claude なしでも再生できるよう、番号を名前に置き換えて控える
        void Note(string n, object[] a)
        {
            if (n == "say" || n == "circle" || n == "arrow" || n == "clear" || n == "zoom" || n == "watch" || n == "shot") return;
            var b = (object[])a.Clone(); if ((n == "click" || n == "fill" || n == "scroll") && b.Length > 1 && !(b[1] is string)) { if (string.IsNullOrEmpty(LastName)) { Traceable = false; return; } b[1] = LastName; } if (n == "drag" || n == "down" || n == "up" || n == "move" || n == "reflex" || n == "aim") Traceable = false; Trace.Add(b);
        }
        // 書き込んだ欄の値が、押す直前に別の値へ変わっていないかを確かめる。宛先や金額のすり替わりを、押す前に見つけるため
        class Put { public AutomationElement El; public string Name, Want, Pick; public bool Seen; } readonly List<Put> puts = new List<Put>(); bool loose;
        // 取り消せない操作のある用件では、書き込んでいない欄も見張る。Claude が最後に見た値と比べ、途中でほかの操作を挟んでいれば今の値を基準にする
        void Base()
        {
            if (Deal == null || Deal.Kinds.Count == 0) return; var l = told.Values.Where(i => i.El != null && !i.Secret && (i.Kind == "edit" || i.Kind == "combo") && !(i.Kind == "edit" && Reader.UrlBar(i.El)) && !puts.Any(x => Automation.Compare(x.El, i.El))).Take(12).ToList(); if (l.Count == 0) return; bool live = loose;
            var t = System.Threading.Tasks.Task.Run(() => l.Select(i => { try { return live ? Reader.ValueOf(i.El) : i.Value; } catch { return null; } }).ToList()); if (!t.Wait(300)) return;
            for (int k = 0; k < l.Count; k++) if (!string.IsNullOrEmpty(t.Result[k]) && t.Result[k].Length < 60) puts.Add(new Put { El = l[k].El, Name = l[k].Name, Want = t.Result[k], Seen = true });
        }
        static string Core(string s) { return Regex.Replace((s ?? "").Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"[^\p{L}\p{N}]", ""); }
        void Still(bool hovered)
        {
            if (puts.Count == 0) return; if (hovered) { Hand.Nudge(); Thread.Sleep(50); } var l = puts.ToList(); puts.Clear();
            var t = System.Threading.Tasks.Task.Run(() => l.Select(x => { try { return Reader.ValueOf(x.El); } catch { return null; } }).ToList()); if (!t.Wait(400)) return;
            var bad = l.Select((x, i) => new { x, v = t.Result[i] }).Where(y => y.v != null && Core(y.v) != Core(y.x.Want) && !Reader.Part(y.v, y.x.Want) && !(y.x.Pick != null && y.x.Pick != "" && Core(y.v).Contains(y.x.Pick))).Select(y => "「" + y.x.Name + "」は " + y.x.Want + (y.x.Seen ? " だったのに、今は " : " と入れたのに、今は ") + y.v).ToList(); if (bad.Count == 0) return;
            Log.W("  値の変化: " + bad.Count + "件"); throw new OpError("押す直前に、入力した値が変わっていた。まだ押していない。" + string.Join("。", bad) + "。書式だけの違いなら続けてよい。ほかの欄と連動して変わったのなら(縦横比の維持など)、用件に沿ってその設定を外すか合わせるかし、入れ直して進める。中身が違うなら押さずに、利用者へ知らせて終える");
        }
        string Do1(string n, object[] a)
        {
            Func<int, object> A = i => a.Length > i ? a[i] : null; Func<int, string> S = i => A(i) == null ? "" : Convert.ToString(A(i)); Func<int, double, double> D = (i, d) => Num(A(i)) ? Convert.ToDouble(A(i)) : d;
            if (n == "key" || n == "type" || n == "drag" || n == "scroll" || n == "clip" || n == "focus") loose = true;
            switch (n)
            {
                case "click":
                    {
                        Lap(null); Closing(); Front1(); Lap("前面の確かめ"); // 窓の題名を押そうとしたときは、その窓を前に出す
                        if (A(1) is string && S(2) == "" && Reader.Wins().Any(x => !Hand.IsOwn(x) && Native.Title(x) == S(1)) && Reader.Match(Reader.Look(400, false), S(1)) == null) return Do1("focus", new object[] { "focus", S(1) });
                        var words = (S(2) + " " + S(3)).ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries); string how = words.FirstOrDefault(w => w == "right" || w == "middle" || w == "double" || w == "triple" || w == "hover") ?? ""; string mods = string.Join("+", words.Where(w => w != how && w != "left"));
                        Lap("名前の下調べ"); var h = Find(A(1), 3500, how == ""); Lap("相手探し"); if (Undrawn(h)) { if (!Again(h)) h = Find(A(1), 3500, how == ""); Lap("描かれるのを待つ"); } if (via == null) Learn(Reader.Items); LastName = h.Name; LastKind = h.Kind ?? ""; hitEl = h.El; hitName = h.Name; hitKind = LastKind; hitBox = how == "hover" ? Rectangle.Empty : h.Box; hitRoom = h.Name == null ? null : Room(h.Name); before = Keys(Reader.Items); stage = Stage(); GateAt(h.P); if (how == "") Shut(h); Lap("残ったメニュー"); if (how != "hover" && how != "right") Pressing(h, A(1)); bool pushes = how != "hover" && how != "right" && (h.Kind == "button" && !(Reader.Picked(h.El) is bool) || h.Kind == "link" || h.El == null); if (pushes) Base(); Lap("押してよいか"); loose = true;
                        if (h.El != null && (h.Kind == "button" || h.Kind == "link" || h.Kind == "check") && Native.Class(Hand.External()).StartsWith("Chrome_WidgetWin")) { string by = Reader.Covered(h.El, h.P); for (int k = 0; k < 7 && by != null && !Halt(); k++) { Thread.Sleep(110); by = Reader.Covered(h.El, h.P); } 
                            // 名前の無い物が当たったときは、背景を大まかに返しただけのことがある。実際に重ねてみて指の形になれば、押せる
                            if (by == "手前の画面") { Hand.Glide(h.P, Halt); for (int k = 0; k < 6 && by != null && !Halt(); k++) { Thread.Sleep(20); if (Native.HandCursor()) { by = null; Log.W("  重なり: カーソルが指の形なので押せる"); } } }
                            if (by != null) throw new OpError("「" + h.Name + "」は手前の物(" + by + ")に隠れていて押せない。先に手前の物を閉じる"); }
                        bool moving = h.Name == null && (Arr(A(1)) != null || S(1).StartsWith("動く物")) && Eye.Now - Eye.LastChange < 80; if (!moving) Hand.Glide(h.P, Halt); if (Halt()) return null; Lap("寄せる"); if (pushes) Still(true); Lap("止まるのを待つ"); hitRaw = null; if (h.El != null && how == "") try { hitRaw = h.El.Current.Name; } catch { } if (moving) { h = Find(A(1), 3500); GateAt(h.P); } actAt = Eye.Now;      // 確かめている間にも動くので、押す瞬間に狙い直す
                        object was = how == "" && mods == "" && h.El != null ? Reader.Picked(h.El) : null; bool folds = how == "" && h.Kind == "button" && Folded(h.El) == ExpandCollapseState.Collapsed; if (!moving) { Close(h); if (Halt()) return null; actAt = Eye.Now; } if (mods == "") Hand.Click(h.P, how); else Hand.With(mods, () => Hand.Click(h.P, how));
                        Lap("押す"); if (folds) for (int k = 0; k < 2; k++)
                        {
                            double t = Eye.Now; while (Eye.Now - t < 300 && !Halt() && Folded(h.El) == ExpandCollapseState.Collapsed) Thread.Sleep(10); if (Eye.Now - t < 300 || k > 0 || mods != "" || Halt()) break;
                            var top = Hand.External(); if (Reader.Wins().Any(w => w != top && Native.Class(w).Contains("Popup") && Native.GetWindow(w, 4) == top) || WinAt(h.P) != top) break; Log.W("  開かなかったので押し直す"); Hand.Click(h.P, "");      // 前の小窓が閉じる途中だと、最初の1回は閉じるだけに使われる
                        } Lap("開くのを待つ");      // 開く途中に次を押すと、開くのと閉じるのが混ざる
                        if (was != null) for (int k = 0; k < 2; k++)
                        {
                            double t = Eye.Now; object now; do { now = Reader.Picked(h.El); if (now == null || (was is bool ? true.Equals(now) : !was.Equals(now))) return null; Thread.Sleep(8); } while (Eye.Now - t < 260 && !Halt());
                            if (k == 1 || !(was is bool)) throw new OpError("押したが「" + h.Name + "」が切り替わらなかった"); Hand.Click(h.P, "");      // 選択ボタンは二度押しても害がない
                        } return null;
                    }
                case "fill":
                    {
                        Front1(); var h = Find(A(1), 3500, A(2) is bool || Regex.IsMatch(S(2), "^(オン|オフ|on|off)$", RegexOptions.IgnoreCase), true); LastName = h.Name; bool? side = A(2) is bool ? (bool)A(2) : Regex.IsMatch(S(2), "^(オン|on|true)$", RegexOptions.IgnoreCase) ? true : Regex.IsMatch(S(2), "^(オフ|off|false)$", RegexOptions.IgnoreCase) ? false : (bool?)null, on = side == null || h.Kind == "edit" || h.Kind == "combo" ? null : Reader.Lit(h.El);
                        if (on != null) return on == side ? "「" + h.Name + "」はもう" + (on.Value ? "オン" : "オフ") : Do1("click", new[] { "click", A(1) });
                        if (h.El != null) h.P = Reader.Reach(h.El, h.Box, h.P); GateAt(h.P); if (h.El == null) { var fd = h.Name == null ? null : Reader.Beside(Reader.Look(400, false), h.Box); if (fd != null) { h = Of(fd); h.P = Reader.Reach(h.El, h.Box, h.P); } else { var at = Reader.At(h.P); if (at != null) { h.El = at.El; h.Secret = at.Secret; } } }       // 見出しの文字に当たったときは、そのそばの欄へ
                        if (h.Secret) throw new OpError("秘密の欄には入力しない。利用者に任せる"); string s = S(2); Check(Guard.Text(s, s.Contains("\n")));
                        if (h.El != null) { puts.RemoveAll(x => Automation.Compare(x.El, h.El)); if (!Reader.UrlBar(h.El)) puts.Add(new Put { El = h.El, Name = h.Name, Want = s }); }
                        if (h.El != null && Reader.Slide(h.El, s)) return null;
                        if (h.El != null && Reader.Choose(h.El, s)) { var c = puts.LastOrDefault(); if (c != null) c.Pick = Core(s); return null; }      // 「4」で「4名」を選ぶこともあるので、選択欄は含まれていれば同じとみなす
                        Into(h); if (Halt()) return null; Hand.LeaveOwn();
                        if (h.Kind != "edit" && h.Kind != "combo" && h.Kind != "spin")
                        {   // 見出しやボタンに当たったまま打つと、文字はどこにも入らない
                            double t = Eye.Now; bool can; while (!(can = Reader.Writable()) && Eye.Now - t < 300 && !Halt()) Thread.Sleep(20);
                            if (!can) { puts.RemoveAll(x => h.El != null && Automation.Compare(x.El, h.El)); var near = Reader.Look(400, false).Where(i => !i.Off && i.Kind == "edit" && Reader.Norm(i.Name) != "" && !Reader.UrlBar(i.El)).Take(6).Select(i => i.Id + "「" + i.Name + "」").ToList(); throw new OpError("「" + h.Name + "」は文字を入れる欄ではない。まだ何も入力していない" + (near.Count > 0 ? "。今見える欄: " + string.Join(", ", near) : "")); }
                        }
                        string was = Reader.ValueOf(h.El); Hand.Chord("ctrl+a"); if (!Long(s) || !Paste(s, h.El, true, was)) Hand.Type(s, Halt); string now = Reader.Arrived(h.El, s, true, 400, was); Landed = now == ""; if (string.IsNullOrEmpty(now) || Halt()) return null;
                        if (Hand.External() != IntPtr.Zero && s.Length > 8 && now != was && !Halt() && Reader.HasFocus(h.El, 150))
                        {   // 装飾つきの入力欄は、速い打ち込みで文字が前後することがある。貼り付けで入れ直す
                            Hand.Chord("ctrl+a"); Paste(s, h.El, true, was); now = Reader.Arrived(h.El, s, true, 900, was); if (string.IsNullOrEmpty(now) || Halt()) return "打ち込みが崩れたので貼り付けで入れ直した";
                        }
                        if (was != null && (now == was || now == "(空)")) throw new OpError("入力が欄に届かなかった。今の値: " + now); throw new OpError("欄の値が「" + now + "」になり、入力した文字と違う");
                    }
                case "type":
                    {
                        Front1(); bool first = Awake(); var f = Reader.Focused(); if (f != null && f.Secret) throw new OpError("秘密の欄には入力しない。利用者に任せる"); string s = S(1); bool nl = s.Contains("\n");
                        Check(Guard.Text(s, nl) ?? (nl && (f == null || !f.Kind.EndsWith(".Document")) ? Guard.Pressing("enter", Reader) : null)); Front1(); double sent = Eye.Now; if (!Long(s) || !Paste(s, f == null ? null : f.El, false)) Hand.Type(s, Halt); if (!nl && f != null && s.Length < 400) Landed = Reader.Arrived(f.El, s, false, 250) == "";
                        if (first && !Landed && s.Trim() != "") { while (!Eye.AnyChange(sent) && Eye.Now - sent < 900 && !Halt()) Thread.Sleep(5); if (!Eye.AnyChange(sent) && !Halt()) throw new OpError("開いたばかりの窓に文字を打ったが、画面が変わらなかった。届いていないかもしれないので、画面を見てから打ち直す"); } return null;
                    }
                case "key":
                    {
                        string k = S(1); if (Guard.Never(k)) throw new OpError("音声入力や録音のキーは押さない"); if (born != IntPtr.Zero) { Front1(); Awake(); }
                        // 押した直後は小窓が閉じる途中のことがあり、そこへ送った ctrl+s などは消える。変化が起きて収まるのを少しだけ待つ
                        if ((prevOp == "click" || prevOp == "drag") && Regex.IsMatch(k, "ctrl|alt", RegexOptions.IgnoreCase) && Eye.Now - prevAt < 1500) { while (!Eye.AnyChange(prevAt) && Eye.Now - actAt < 250 && !Halt()) Thread.Sleep(4);
                            // 小窓を閉じるボタンなら、そのボタンが消えるまで待つ
                            Closing(); if (prevOp == "click" && Regex.IsMatch(k, "ctrl", RegexOptions.IgnoreCase)) Unpicked();
                            Eye.Settle(120, 700, Halt); }
                        Front1();
                        Check(Guard.Key(k) ?? (Grants != null ? Guard.System(k) : null) ?? Guard.Pressing(k, Reader)); Front1(); if (k.ToLowerInvariant().EndsWith("enter")) Still(false); int rep = Math.Max(1, Math.Min(100, (int)D(2, 1))); actAt = Eye.Now;
                        for (int i = 0; i < rep && !Halt(); i++) { Hand.Chord(k); Thread.Sleep(15); } return null;
                    }
                case "hold": { string k = S(1); if (Guard.Never(k)) throw new OpError("音声入力や録音のキーは押さない"); Front1(); Awake(); Check(Guard.Key(k) ?? (Grants != null ? Guard.System(k) : null) ?? Guard.Pressing(k, Reader)); Front1(); Hand.Hold(k, Math.Min(100, Math.Max(0, D(2, 1))) * 1000, Halt); return null; }
                case "move": { Front1(); var h = Find(A(1), 2000); GateAt(h.P); Hand.Glide(h.P, Halt); return null; }
                case "down": { Front1(); var c = Hand.Cursor(); GateAt(c); var at = Reader.At(c); if (at != null) Check(Guard.Click(at.Name)); Hand.Button(true); return null; }
                case "up": Hand.Button(false); return null;
                case "cursor": { var c = Hand.Cursor(); return string.Format("カーソル [{0},{1}]", (int)(c.X / Eye.Scale), (int)(c.Y / Eye.Scale)); }
                case "scroll": { Front1(); var h = Find(A(1), 2000); LastName = h.Name; GateAt(h.P); Hand.Glide(h.P, Halt); if (Halt()) return null; string dir = S(2) == "" || S(2) == "end" ? "down" : S(2); int c = (int)D(3, 5); double t = Eye.Now;
                        if (S(3) == "end" || S(2) == "end")
                        {   // 動かなくなるまで回す
                            int turned = 0; Queue<Point> next = null; roll:
                            for (int k = 0; k < 60 && !Halt(); k++) { double u = Eye.Now; Hand.Scroll(dir, 20); bool go = false; while (Eye.Now - u < 260) { var w = Eye.ChangedSince(u, Front()); if (w != null && w.Box.Width * (double)w.Box.Height > 9000) { go = true; break; } Thread.Sleep(4); } if (!go) break; turned++; }
                            if (turned == 0 && !Halt())
                            {   // 見出しなど回らない所を指されたら、回せる欄、すぐ下、窓の中央の順に移ってやり直す
                                var fr1 = Front(); if (next == null) { next = new Queue<Point>(); var pane = Reader.Pane(Hand.External(), dir); if (pane != null) next.Enqueue(new Point(pane.Value.X + pane.Value.Width / 2, pane.Value.Y + pane.Value.Height / 2)); next.Enqueue(new Point(h.P.X, h.Box.Bottom + 120)); next.Enqueue(new Point(fr1.X + fr1.Width / 2, fr1.Y + fr1.Height / 2)); }
                                while (next.Count > 0 && !fr1.Contains(next.Peek())) next.Dequeue(); if (next.Count == 0) return "スクロールしても動かなかった(端に着いたか、そこはスクロールできない)";
                                var c1 = next.Dequeue(); GateAt(c1); Hand.Glide(c1, Halt); Log.W("  回せる所を探す " + c1); goto roll;
                            }
                            Eye.Settle(80, 600, Halt); return null;
                        } if (S(4) == "") Hand.Scroll(dir, c); else { Hand.With(S(4), () => Hand.Scroll(dir, c)); return null; }
                        // 本当に動いたかを見る。端に着いたのに回し続けるのを防ぐ
                        double end = Eye.Now + 350; var fr = Front(); while (Eye.Now < end && !Halt()) { var ch = Eye.ChangedSince(t, fr); if (ch != null && ch.Box.Width * (double)ch.Box.Height > 9000) return null; Thread.Sleep(5); } return "スクロールしても動かなかった(端に着いたか、そこはスクロールできない)"; }
                case "aim": Front1(); Hand.Aim(I(A(1)), I(A(2)), D(3, 120), Halt); return null;
                case "drag": { Front1(); var p = Find(A(1), 2000); var q = Find(A(2), 2000); GateAt(p.P); GateAt(q.P); var to = Reader.At(q.P); if (to != null && Regex.IsMatch(to.Name ?? "", "ごみ箱|Recycle|Trash")) Check("「" + to.Name + "」へ移します(削除)"); moved = S(1); from1 = p.P; to1 = q.P; Hand.Drag(p.P, q.P, Halt); return null; }
                case "open":
                    {
                        born = IntPtr.Zero;
                        if (Grants != null) { string w = S(1), key, name; if (!Hand.Resolve(w, out key, out name)) throw new OpError("アプリが見つからない: " + w); if (Regex.IsMatch(name, "^(コマンド|Windows PowerShell|ターミナル|Git Bash|Git CMD|レジストリ)")) Check("コマンド画面「" + name + "」を開きます");
                            bool url = name.StartsWith("http", StringComparison.OrdinalIgnoreCase); if (!url) { string nk = "name:" + (Directory.Exists(name) ? "エクスプローラー" : name.ToLowerInvariant()); Grants.Add(nk); } }
                        string plain = Hand.Real(S(1)); var there = Plain.IsMatch(plain) && !Hand.Page.IsMatch(S(1).Trim()) ? Reader.Wins().FirstOrDefault(w => !Hand.IsOwn(w) && Native.Title(w) == plain) : IntPtr.Zero; if (there != IntPtr.Zero && Hand.Activate(there)) { Gate(there); if (Grants != null) Target = there; return "もう開いていたので前に出した: " + plain; }
                        var was = Native.GetForegroundWindow(); string got = Hand.Open(S(1)); var h = Hand.External();
                        if (Grants != null && h == was && AppKey(h) == "claude") throw new OpError("開いたが前に出てこない: " + got + "。focus で題名を指定する"); if (Grants != null && h != was && AppKey(h) != "claude" && Grants.Contains("name:" + (Directory.Exists(got) ? "エクスプローラー" : got.ToLowerInvariant()))) Grants.Add(AppKey(h)); Gate(h); if (Grants != null) Target = h; if (h != was || got.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { born = h; bornAt = Eye.Now; } return "開いた: " + got;
                    }
                case "focus": { Hand.Focus(S(1)); var h = Hand.External(); Gate(h); if (Grants != null) Target = h; return null; }
                case "windows": return "窓:\n" + Back.List(this);
                case "expect": return Expect(A(1), D(2, 3000));
                case "when": return When(A(1) as Dictionary<string, object>);
                case "reflex": Front1(); return new Reflex(this).Run(A(1) as Dictionary<string, object>);
                case "wait":
                    {   // 操作の結果を待つ短い待ちは、画面が変わって落ち着いたら切り上げる
                        double t = Eye.Now, ms = Math.Min(100, Math.Max(0, D(1, 1))) * 1000; bool soon = ms >= 300 && ms <= 3000 && !Quiet.Contains(LastOp) && LastOp != ""; while (Eye.Now - t < ms && !Halt()) { if (soon && Eye.Now - t > 120 && Eye.AnyChange(actAt) && Eye.Now - Eye.LastChange > 160 && !Loading(Whole, true)) break; Thread.Sleep(5); } return null;
                    }
                case "watch": { Moves.Follow(Front()); double t = Eye.Now, ms = Math.Min(20, Math.Max(0.3, D(1, 2))) * 1000; while (Eye.Now - t < ms && !Halt()) Thread.Sleep(10); return null; }
                case "zoom": { var z = RealBox(A(1)); int zh = Math.Max(80, Math.Min(900, 1280 * z.Height / z.Width)); Extra.Add(new Shot { Label = "拡大図 " + Box(z), Jpg = Eye.Jpeg(Eye.Snapshot(), z, 1280, zh) }); return null; }
                case "shot": Eye.Settle(60, 600, Halt); Extra.Add(new Shot { Label = "途中の画面", Jpg = Eye.Jpeg(Eye.Snapshot(), Whole, Eye.OutW, Eye.OutH) }); return null;
                case "clip":
                    if (a.Length > 1) { string s = S(1); Sta(() => { if (s == "") System.Windows.Forms.Clipboard.Clear(); else System.Windows.Forms.Clipboard.SetText(s); }); return "クリップボードに入れた"; }
                    string got1 = ""; Sta(() => got1 = System.Windows.Forms.Clipboard.GetText()); return "クリップボード: " + got1;
                case "display":
                    {
                        var all = System.Windows.Forms.Screen.AllScreens; string w = S(1); Fixed = w != "" && w != "auto"; var s = all.FirstOrDefault(x => x.DeviceName.TrimStart('\\', '.') == w) ?? (w == "" || w == "auto" ? all.First(x => x.Primary) : null);
                        string names = string.Join(", ", all.Select(x => x.DeviceName.TrimStart('\\', '.') + " " + x.Bounds.Width + "x" + x.Bounds.Height + (x.Primary ? " 主画面" : ""))); if (s == null) throw new OpError("その画面はない。あるのは: " + names);
                        if (s.Bounds.Location != Eye.Org || s.Bounds.Width != Eye.W) { Eye.Switch(s.Bounds); Forget(); } return "表示する画面: " + s.DeviceName.TrimStart('\\', '.') + "(全部: " + names + ")";
                    }
                case "circle": { var h = Find(A(1), 2000); Face.Mark("circle", h.Box, h.P, S(2)); return null; }
                case "arrow": { var p = Find(A(1), 2000);
                        // 説明だけで行き先が省かれた矢印は、斜め上から対象を指す
                        if (a.Length == 3 && A(2) is string) { var from = new Point(p.P.X + (p.P.X > Eye.W - 300 ? -170 : 170), Math.Max(20, p.P.Y - 110)); Face.Mark("arrow", new Rectangle(from, new Size(1, 1)), p.P, S(2)); return null; }
                        var q = Find(A(2), 1500); Face.Mark("arrow", new Rectangle(p.P, new Size(1, 1)), q.P, S(3)); return null; }
                case "clear": Face.ClearMarks(); return null;
                case "say": Face.Say(S(1)); return null;
                case "confirm": Check(S(1)); return null;
                default: throw new OpError("知らない操作: " + n);
            }
        }
        public void Pressing(Hit h, object asked)
        {
            string nm = h.Name; if (nm == null || nm == asked as string) { var at = Reader.At(h.P); if (at != null && (Guard.Click(at.Name) != null || Guard.IsVague(at.Name))) nm = at.Name; }
            Check(Guard.Click(nm) ?? (Guard.IsVague(nm) ? Guard.Dialog(nm, Reader.TextNear(h.P)) : null));
        }
        static void Sta(Action act) { Exception er = null; var t = new Thread(() => { try { act(); } catch (Exception e) { er = e; } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(3000); if (er != null) throw new OpError("クリップボード: " + er.Message); }

        // ---- 予告と変化の照合 ----
        static List<string> Texts(object o) { if (o is string) return new List<string> { (string)o }; var a = Arr(o); return a == null ? new List<string>() : a.Select(Convert.ToString).Where(x => x != "").ToList(); }
        // 「登録しました」と「登録済み」のような、済んだことを表す言い方の違いは同じとみなす
        const string Fin = "(が|を)?(完了しました|しました|されました|できました|済みです|済み|完了)$";
        static bool Said(string s, Func<string, bool> on)
        {
            if (on(s)) return true; string stem = Regex.Replace(s, Fin, ""); if (stem == s || stem.Length < 2) return false;
            return new[] { "済み", "しました", "されました", "完了", "が完了しました" }.Any(x => stem + x != s && on(stem + x));
        }
        bool Fresh(Rectangle r) { r.Intersect(Whole); return seen == null || r.Width < 2 || r.Height < 2 || Eye.PixelsChanged(seen, r); }
        static readonly Regex Midway = new Regex("処理中|送信中|保存中|読み込み中|読込中|お待ち[くだ下]|(?<![a-z])(loading|saving|sending|processing|please wait)|处理中|加载中|保存中|发送中|처리 ?중|저장 ?중|전송 ?중", RegexOptions.IgnoreCase);
        string Expect(object spec, double ms)
        {
            var w = spec as Dictionary<string, object>; object v; List<string> ok, ng = new List<string>(); if (w == null) ok = Texts(spec); else { ok = w.TryGetValue("ok", out v) ? Texts(v) : new List<string>(); if (w.TryGetValue("ng", out v)) ng = Texts(v); if (w.TryGetValue("ms", out v) && Num(v)) ms = Convert.ToDouble(v); }
            if (ok.Count + ng.Count == 0) throw new OpError("expect は {\"ok\":\"成功の印\",\"ng\":\"失敗の印\"}"); ms = Math.Min(60000, ms);
            double from = actAt, t0 = Eye.Now, lined = -1; long sq = -1;
            while (true)
            {
                if (lined != Eye.LastChange && Eye.AnyChange(from) && Eye.Now - Eye.LastChange > 60)
                {   // 絵から読み違える文字も、部品の側の文字なら正確
                    lined = Eye.LastChange; var ln = Reader.Lines(Hand.External(), Rectangle.Intersect(Eye.Area(from), Front())); Func<string, bool> has = s0 => Said(s0, s => ln.Any(x => Reader.Same(x.Key, s) && Fresh(x.Value)));
                    string no = ng.FirstOrDefault(has); if (no != null) throw new OpError("失敗の印「" + no + "」が出た"); if (ok.Any(has)) { seen = Eye.Snapshot(); seenAt = Eye.Now; return null; }
                }
                if (Eye.SeqAll != sq && Eye.AnyChange(from))
                {
                    sq = Eye.SeqAll; var area = Eye.Area(from); var read = Rectangle.Intersect(area, Front()); var l = Reader.Look(300, false); byte[] px = null;
                    Func<string, bool> there = s0 => Said(s0, s =>
                    {   // 変わった場所にあるものだけを「この操作の結果」と数える。前に見たときから同じ場所に出ていた文字は、結果ではない
                        if (l.Any(i => i.Box.IntersectsWith(area) && (Reader.Same(i.Name, s) || Reader.Same(i.Value, s)) && Fresh(i.Box))) return true; if (px == null) px = Eye.Snapshot(); var at = Reader.FindText(s, px, read); return at != null && Fresh(at.Value);
                    });
                    string bad = ng.FirstOrDefault(there); if (bad != null) throw new OpError("失敗の印「" + bad + "」が出た");
                    string good = ok.FirstOrDefault(there); if (good != null) { seen = Eye.Snapshot(); seenAt = Eye.Now; return null; }
                    if (ok.Count == 0 && Eye.Now - t0 > ms) return null;
                }
                if (Halt()) return null;
                bool settled = Eye.AnyChange(from) && Eye.Now - Eye.LastChange > 600 && Eye.Now - t0 > 900 && ms <= 4000;     // 変化が起きて静まったのに予告と違うなら、上限まで待たない
                if (Eye.Now - t0 > ms || settled) { if (ok.Count == 0) return null; throw new OpError(Eye.AnyChange(from) ? "予告「" + string.Join("/", ok) + "」は出なかったが、画面は変わった。届いた画面が成功を示していれば、そのまま先へ進む" : "操作しても画面が変わらなかった"); }
                Thread.Sleep(3);
            }
        }
        string When(Dictionary<string, object> w)
        {
            if (w == null) throw new OpError("when の条件が読めない"); object v; double t0 = Eye.Now, ms = w.TryGetValue("ms", out v) && Num(v) ? Convert.ToDouble(v) : 7000; ms = Math.Min(ms, 600000);
            Func<bool> hit; string outside = null;
            if (w.TryGetValue("color", out v))
            {
                object at; if (!w.TryGetValue("at", out at) || Arr(at) == null) throw new OpError("color には at:[x,y] が要る");
                Color c; try { c = ColorTranslator.FromHtml(Convert.ToString(v)); } catch { throw new OpError("色が読めない"); } var p = Real(Arr(at)); hit = () => Eye.Alike(Eye.At(p), c);
            }
            else if (w.TryGetValue("change", out v))
            {
                Eye.Settle(70, 400, Halt);     // 直前の自分の操作による変化を基準に含めない
                var r = RealBox(v); var before = Eye.Snapshot(); long fr = -1; hit = () => { if (Eye.Frames == fr) return false; fr = Eye.Frames; return Eye.PixelsChanged(before, r); };
            }
            else if (w.TryGetValue("still", out v)) { double q = Convert.ToDouble(v); hit = () => Eye.Now - Math.Max(Eye.LastChange, t0) >= q; }
            else if (w.ContainsKey("text") || w.ContainsKey("gone"))
            {
                bool want = w.ContainsKey("text"); string s = Convert.ToString(want ? w["text"] : w["gone"]); long sq = -1; double next = 0, from = -1;
                hit = () => { if (Eye.SeqAll == sq || Eye.Now < next) return false; sq = Eye.SeqAll; next = Eye.Now + 60;
                    // 「出るまで」は変わった所だけ読めば足りる。「消えるまで」は全体を確かめる
                    double at = Eye.Now; var area = from < 0 || !want ? Front() : Rectangle.Intersect(Eye.Area(from), Front()); from = at - 30;
                    bool there = Reader.FindText(s, Eye.Snapshot(), area) != null || Reader.Match(Reader.Look(300, false), s) != null; return there == want; };
            }
            else throw new OpError("when の条件が読めない");
            // 「出るまで」の文字は、画面の外に出ることもある。自分の操作の前からそこにあった文字は、出たとはみなさない
            known = null; string ahead = w.ContainsKey("text") && !w.ContainsKey("color") && !w.ContainsKey("change") && !w.ContainsKey("still") ? Convert.ToString(w["text"]) : null; Task<List<Item>> look = null; HashSet<string> old = null; double again = 0; var page = Hand.External();
            Func<bool> beyond = () =>
            {
                if (ahead == null || Eye.Now < again) return false; if (look == null) { look = Task.Run(() => Reader.Far(page, ahead, 5000)); return false; } if (!look.IsCompleted) return false; var l = look.Result; look = null; again = Eye.Now + 400; if (Hand.External() != page) { page = Hand.External(); old = null; return false; }
                if (old == null) { var now = Reader.Look(400, false); var ks = Keys(now); bool turned = LastOp == "open" || LastOp == "focus" || LastOp == "scroll" || LastOp == "" || stage.Any(k => k.StartsWith("doc ")) && !now.Any(i => i.Kind == "doc" && stage.Contains("doc " + (i.Key ?? i.Name))) || stage.Count > 4 && stage.Count(k => ks.Contains(k) || k.StartsWith("doc ")) < stage.Count * 0.6; old = turned ? new HashSet<string>() : Ids(l); }
                if (!l.Any(i => !old.Contains(i.Key ?? i.Name)) || Eye.Now - Eye.LastChange < 150 && Eye.Now - t0 < 2000 || Loading(Whole, true)) return false; outside = known = ahead; return true;
            };
            while (!hit() && !beyond()) { if (Halt()) return null; if (Eye.Now - t0 > ms) throw new OpError("時間内に条件が満たされなかった" + (old != null && old.Count > 0 ? "。同じ文字は、操作の前から画面の外にある" : ""));
                // 上限の指定がなく、画面がとうに落ち着いていて読み込み中でもないなら、待つ文字が違う。早めに返して見直してもらう
                if (!w.ContainsKey("ms") && (w.ContainsKey("text") || w.ContainsKey("gone") && Reader.Look(400, false).Any(i => (i.Kind == "button" || i.Kind == "menu") && Reader.Same(i.Name, Convert.ToString(w["gone"])))) && Eye.Now - Math.Max(t0, Eye.LastChange) > 2500 && !Loading(Whole, true)) throw new OpError("画面は落ち着いたが、条件は満たされていない(消えるのを待つ文字なら、ずっと出ているボタンの名前かもしれない)。長くかかる物を待つなら ms を付ける"); Thread.Sleep(1); }
            seen = Eye.Snapshot(); seenAt = Eye.Now; return outside == null ? null : "「" + outside + "」は画面の外に出ている。名前で指せば、自動で見える所まで送る";
        }
        static HashSet<string> Ids(List<Item> l) { return new HashSet<string>(l.Select(i => i.Key ?? i.Name)); }
        // 利用者が触っている間は待つ。長引いたら諦める
        public bool Yield(double max) { double t = Eye.Now; while (!Halt() && (Eye.Now - Watch.LastUser < 700 || Face.Composing)) { Face.State("yield"); if (Eye.Now - t > max) return false; Thread.Sleep(15); } return true; }
    }

    // Claude が書いた規則を、手元で毎コマ実行する
    public class Reflex
    {
        readonly Ops o; public Reflex(Ops x) { o = x; }
        class Rule { public List<Dictionary<string, object>> If; public object[] Do; public double Cool, Next; public Rectangle Last; public double LastAt; public int N; }
        static List<Dictionary<string, object>> Conds(object v) { var l = new List<Dictionary<string, object>>(); if (v is Dictionary<string, object>) l.Add((Dictionary<string, object>)v); else foreach (var x in Ops.Arr(v) ?? new object[0]) if (x is Dictionary<string, object>) l.Add((Dictionary<string, object>)x); return l; }
        long textSeq = -1; readonly Dictionary<string, Rectangle?> texts = new Dictionary<string, Rectangle?>();

        // 当たれば場所を返す。none は「条件は成立したが場所はない」
        bool Test(Dictionary<string, object> c, out Rectangle at)
        {
            at = Rectangle.Empty; object v; if (c.TryGetValue("not", out v)) { Rectangle x; foreach (var k in Conds(v)) if (Test(k, out x)) return false; return true; }
            var area = c.TryGetValue("in", out v) ? o.RealBox(v) : o.Front();
            if (c.TryGetValue("color", out v)) { double min = c.TryGetValue("min", out min0) && Ops.Num(min0) ? Convert.ToDouble(min0) : 60; Color w; try { w = ColorTranslator.FromHtml(Convert.ToString(v)); } catch { throw new OpError("色が読めない: " + v); } var b = o.Eye.Blobs(w, area, (int)(Math.Max(40, min) * o.Eye.Scale)); if (b.Count == 0) return false; at = b[0]; return true; }
            if (c.TryGetValue("text", out v)) { string s = Convert.ToString(v), key = s + area; if (textSeq != o.Eye.SeqAll) { textSeq = o.Eye.SeqAll; texts.Clear(); } Rectangle? r; if (!texts.TryGetValue(key, out r)) texts[key] = r = o.Reader.FindText(s, o.Eye.Snapshot(), area); if (r == null) return false; at = r.Value; return true; }
            if (c.TryGetValue("moving", out v)) { var ch = o.Eye.ChangedSince(Eye.Now - 60, area); if (ch == null) return false; at = Rectangle.Intersect(ch.Box, area); return true; }
            throw new OpError("reflex の条件は color / text / moving / not");
        }
        object min0;
        public string Run(Dictionary<string, object> w)
        {
            if (w == null) throw new OpError("reflex の形が読めない"); object v; var rules = new List<Rule>();
            foreach (var x in Ops.Arr(w.TryGetValue("rules", out v) ? v : null) ?? new object[0])
            {
                var d = x as Dictionary<string, object>; if (d == null) continue; object c, f, k; var r = new Rule { If = Conds(d.TryGetValue("if", out c) ? c : null), Do = Ops.Arr(d.TryGetValue("do", out f) ? f : null), Cool = d.TryGetValue("cooldown", out k) && Ops.Num(k) ? Math.Max(20, Convert.ToDouble(k)) : 120 };
                if (r.If.Count == 0 || r.Do == null || r.Do.Length < 2) throw new OpError("規則には if と do が要る"); rules.Add(r);
            }
            if (rules.Count == 0) throw new OpError("規則がない"); double ms = w.TryGetValue("ms", out v) && Ops.Num(v) ? Math.Min(600000, Convert.ToDouble(v)) : 20000; int max = w.TryGetValue("max", out v) && Ops.Num(v) ? Ops.I(v) : 500; var until = w.TryGetValue("until", out v) ? Conds(v) : new List<Dictionary<string, object>>();
            var win = Hand.External(); o.Gate(win); var frame = o.Front();
            // 速さのため実行中は一つずつ聞けないので、始める前に、押すかもしれないボタンを調べて確認を取る
            foreach (var r in rules)
            {
                string kind = Convert.ToString(r.Do[0]); if (kind != "click" && kind != "key" && kind != "drag") throw new OpError("reflex の操作は click / key / drag");
                if (kind == "key") { string k = Convert.ToString(r.Do[1]); if (Guard.Never(k)) throw new OpError("音声入力や録音のキーは押さない"); string why = Guard.Text(k, true) ?? Guard.Key(k) ?? Guard.System(k) ?? Guard.Pressing(k, o.Reader); if (why != null) o.Check(why + "(条件に合うたび繰り返します)"); }
                else foreach (var c in r.If) { object ar; var box = c.TryGetValue("in", out ar) ? o.RealBox(ar) : frame; box.Intersect(frame); var risky = o.Reader.Look(600, false).Where(i => i.Box.IntersectsWith(box) && (Guard.Click(i.Name) != null || Guard.IsVague(i.Name))).Select(i => i.Name).Take(5).ToList(); if (risky.Count > 0) o.Check("自動で押す範囲に「" + string.Join("」「", risky) + "」があります。続けますか"); }
            }
            double t0 = Eye.Now; long fr = -1; int total = 0; string why2 = "時間切れ";
            while (Eye.Now - t0 < ms)
            {
                if (o.Halt()) { why2 = "中断"; break; } if (Eye.Now - o.Watch.LastUser < 300) { why2 = "利用者が操作した"; break; }
                if (Hand.External() != win) { why2 = "前面の窓が変わった"; break; }
                if (o.Eye.Frames == fr && Eye.Now - t0 > 50) { if (!rules.Any(r => Eye.Now >= r.Next && Eye.Now - r.Next < 5)) { Thread.Sleep(1); continue; } } fr = o.Eye.Frames; double now = Eye.Now; Rectangle at;
                foreach (var r in rules)
                {
                    if (now < r.Next) continue; Rectangle m = Rectangle.Empty; bool all = true; foreach (var c in r.If) { if (!Test(c, out at)) { all = false; break; } if (m.IsEmpty) m = at; } if (!all) continue;
                    var p = new Point(m.X + m.Width / 2, m.Y + m.Height / 2); if (r.LastAt > 0 && now - r.LastAt < 150 && now > r.LastAt) { double dt = now - r.LastAt; int vx = p.X - (r.Last.X + r.Last.Width / 2), vy = p.Y - (r.Last.Y + r.Last.Height / 2); if (Math.Abs(vx) + Math.Abs(vy) < 200) p = new Point(p.X + (int)(vx / dt * 20), p.Y + (int)(vy / dt * 20)); } r.Last = m; r.LastAt = now;
                    string kind = (string)r.Do[0]; if (kind == "key") Hand.Chord(Convert.ToString(r.Do[1]));
                    else { if (m.IsEmpty) throw new OpError("not だけの規則では押す場所が決まらない"); if (!frame.Contains(p)) continue; if (kind == "click") Hand.Click(p, r.Do.Length > 2 ? Convert.ToString(r.Do[2]) : ""); else { var q = r.Do.Length > 2 ? o.Real(Ops.Arr(r.Do[2])) : p; if (!frame.Contains(q)) throw new OpError("窓の外へは運ばない"); Hand.Drag(p, q, o.Halt); } }
                    r.Next = Eye.Now + r.Cool; r.N++; total++; if (total >= max) break;
                }
                if (total >= max) { why2 = "回数の上限"; break; }
                bool end = false; foreach (var c in until) if (Test(c, out at)) end = true; if (end) { why2 = "終了条件を満たした"; break; }
            }
            string res = string.Format("反射 {0}回 {1:0.0}秒 {2}", total, (Eye.Now - t0) / 1000, why2); Log.W("  " + res); return res;
        }
    }

    // 覚えた手順。名前か文字で相手を指すので、Claude なしで再生できる
    public static class Recipes
    {
        static string file; static Dictionary<string, object> all = new Dictionary<string, object>(); static readonly JavaScriptSerializer J = new JavaScriptSerializer { MaxJsonLength = 10000000 };
        public static void Init(string f) { file = f; try { if (File.Exists(f)) all = J.Deserialize<Dictionary<string, object>>(File.ReadAllText(f)); } catch (Exception e) { Log.W("手順: " + e.Message); } }
        public static void Save(string name, IList steps) { lock (all) { all[name] = steps; File.WriteAllText(file, J.Serialize(all), new UTF8Encoding(false)); } }
        public static bool Delete(string name) { lock (all) { bool r = all.Remove(name); File.WriteAllText(file, J.Serialize(all), new UTF8Encoding(false)); return r; } }
        public static string List() { lock (all) return all.Count == 0 ? "覚えた手順はない" : string.Join("\n", all.Select(x => x.Key + ": " + J.Serialize(x.Value))); }
        public static List<object[]> Get(string name, Dictionary<string, object> with)
        {
            object v; lock (all) if (!all.TryGetValue(name, out v)) return null; string s = J.Serialize(v);
            if (with != null) foreach (var x in with) { string q = J.Serialize(Convert.ToString(x.Value)); s = s.Replace("{" + x.Key + "}", q.Substring(1, q.Length - 2)); }
            return Ops.Arr(J.Deserialize<object>(s)).Select(Ops.Arr).Where(x => x != null && x.Length > 0).ToList();
        }
    }
}
