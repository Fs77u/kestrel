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
        static string Flat(string s) { return Regex.Replace(s ?? "", @"\s+", ""); }
        // 質問の文がこちらの出した物と一字一句同じで、選択肢も2つきりのときだけ返事と認める
        public bool Heard(string q, string[] labels, string answer, string note)
        {
            var s = Slip; string go = L.T("go"), no = L.T("cancel"); if (s == null || s.Said || Eye.Now - s.At > 1800000 ) return false; if (Flat(q) != Flat(s.Q)) { s.Miss = "質問の文が違ったため、返事を使わなかった。"; return false; }
            if (labels.Length != 2 || !labels.Contains(go) || !labels.Contains(no) || string.IsNullOrWhiteSpace(answer)) { s.Miss = "選択肢が違ったため、返事を使わなかった。"; Log.W("チャットの返事を使わない: 選択肢か返事の形が違う"); return false; }
            note = (note ?? "").Trim(); if (answer == go && note == "") s.Yes = true; else if (answer != no) s.Fix = answer == go ? note : answer.Trim(); s.Said = true; Log.W("チャットの返事: " + (s.Yes ? "進める" : s.Fix != null ? "訂正" : "やめる")); return true;
        }
        bool Chatted(string q, out string fix)
        {
            fix = null; var s = Slip; if (s != null && s.Q == q && s.Said && Eye.Now - s.At <= 1800000) { Slip = null; fix = s.Fix; return s.Yes; }
            bool again = s != null && s.Q == q && !s.Said && Eye.Now - s.At <= 1800000; if (!again) Slip = s = new Slip { Q = q, At = Eye.Now };
            throw new Later((again ? s.Miss ?? "返事がまだ届いていない。" : "") + "まだ合意していない。次の質問を AskUserQuestion で1つだけ、文も選択肢も変えずに出す。返事が来たら、同じ understanding と irreversible で agree をもう一度呼ぶ(返事はKestrelに直接届く)。AskUserQuestion が使えないときだけ、agree に bar:true を付けてPCのバーで尋ねる。\nheader: Kestrel\noptions: " + L.T("go") + " / " + L.T("cancel") + "\nquestion(下の全部の行):\n" + q);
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

        public static string Only;      // 自動試験用。題名がこれで始まる窓のほかは、見ることも触ることもしない
        static bool Off(IntPtr h)
        {
            if (Only == null || Native.Title(h).StartsWith(Only)) return false; if (Native.Title(h) != "" || h == IntPtr.Zero) return true;      // 選択欄の一覧のような題名のない小窓は、同じプログラムのものなら含める
            uint a, b; Native.GetWindowThreadProcessId(h, out a); foreach (var w in Reader.Wins()) if (Native.Title(w).StartsWith(Only)) { Native.GetWindowThreadProcessId(w, out b); if (a == b) return false; } return true;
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
            NeedDeal(); if (Grants.Add(k)) Log.W("使い始めたアプリ: " + AppName(h));     // 触っていないアプリは黒塗りのまま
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
            var items = Texts(firm); var kinds = new HashSet<string>();
            foreach (var x in items) { var k = Guard.Kinds(x.Split(':', '：')[0]); if (k.Count == 0 || x.IndexOfAny(new[] { ':', '：' }) < 0) throw new OpError("取り消せない操作は「種類: 内容」と書く。種類は " + Guard.KindList + "(英語なら " + Guard.KindListEn + ")。読めなかった物: " + x); kinds.UnionWith(k); }
            string q = L.T("plan") + plan + "\n" + L.T("firm") + (items.Count == 0 ? L.T("none") : string.Join(" / ", items)); Deal = null; Face.State("confirm"); Log.W("解釈: " + q);
            string fix = null; if (Unattended ? Only == null : ByChat != null && !bar && ByChat() ? !Chatted(q, out fix) : !Asked(q, items.Count == 0 && Grants == null, out fix)) { if (fix != null) throw new Fixed("利用者の訂正: " + fix + "。これに合わせて解釈を直し、もう一度見せる"); throw new Refused(L.T("declined")); }
            puts.Clear(); Deal = new Deal { Text = plan, Kinds = kinds }; Watch.LastUser = -1e9; Face.State("act"); Log.W("合意: " + (kinds.Count == 0 ? "取り消せない操作なし" : string.Join(",", kinds)));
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
            if (since <= 0 || !Eye.AnyChange(since)) return; bool fewer = Reader.Look(300, false).Count < items.Count; double t0 = Eye.Now; long sq = -1;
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
        public View Look(string mode, bool film, int budget)
        {
            double t = Eye.Now; if (Grants != null) Eye.Calm(900); var fg = Hand.External(); Follow(fg); if (Grants != null) { if (AppKey(fg) == "claude" && Native.IsWindow(Target)) fg = Target; }
            double since = viewAt; bool full = mode == "full" || seen == null || fg != viewWin || diffs >= 4;
            old = Task.Run(() => new HashSet<string>(Reader.Lines(fg, Whole).Select(x => x.Key)));
            var task = Task.Run(() => Reader.Look(budget, true)); var px = Eye.Snapshot(); double cut = Eye.Now; var v = new View(); var sb = new StringBuilder();
            var area = since > 0 ? Eye.Area(since) : Whole; area.Intersect(Whole); bool any = since > 0 && Eye.AnyChange(since);
            if (area.Width * (double)area.Height > Eye.W * (double)Eye.H * 0.5) full = true;
            byte[] strip = null; int n = 0; Rectangle sv = Rectangle.Empty; if (since > 0 && (film || Eye.Moving(since))) strip = Eye.Filmstrip(since, film ? 9 : 6, out n, out sv);
            if (full) v.Images.Add(new Shot { Label = "画面", Jpg = Eye.Jpeg(px, Whole, Eye.OutW, Eye.OutH) });
            else if (any)
            {
                if (area.Width < 420) { area.Inflate((420 - area.Width) / 2, 0); area.Intersect(Whole); } if (area.Height < 160) { area.Inflate(0, (160 - area.Height) / 2); area.Intersect(Whole); }
                double z = Math.Min(1, 1280.0 / area.Width); v.Images.Add(new Shot { Label = "変化した所 " + Box(area), Jpg = Eye.Jpeg(px, area, (int)(area.Width * z), (int)(area.Height * z)) });
            }
            if (strip != null) v.Images.Add(new Shot { Label = string.Format("コマ割り(番号順に古→新。画面の{0}を拡大)", Box(sv)), Jpg = strip });
            v.Images.AddRange(Extra); Extra.Clear(); items = task.Result; seen = px; seenAt = cut; viewAt = cut; viewWin = fg; v.Diff = !full; diffs = full ? 0 : diffs + 1;

            sb.Append("前面: ").Append(Shown(fg) ? Native.Title(fg) + " (" + Native.ProcName(fg) + ")" : "(許可されていないアプリ)"); if (Eye.Org != Point.Empty) sb.Append(" 別の画面を表示中");
            if (full) { var o = Reader.Wins().Where(h => h != fg && !Hand.IsOwn(h) && Shown(h) && Native.Title(h) != "" && Native.Title(h) != "Program Manager").Take(8).Select(Native.Title).ToList(); if (o.Count > 0) sb.Append("\n他の窓: ").Append(string.Join(" / ", o)); }
            sb.Append("\n動き: ").Append(since > 0 ? Eye.MotionText(since) : "-"); if (Eye.Flowing()) sb.Append(Moves.Report(Front()));
            if (v.Images.Count > 0) sb.Append("\n画像: ").Append(string.Join(" / ", v.Images.Select((x, i) => (i + 1) + "枚目=" + x.Label))); if (v.Images.Any(x => x.Label != "画面")) sb.Append("\n座標[x,y]は拡大図や切り抜きの中ではなく、常に画面全体(幅1280)で指定する");
            var now = new Dictionary<int, Item>(); foreach (var i in items) now[i.Id] = i;
            if (full) { if (items.Count == 0) sb.Append("\n部品: 取得できず。画像の[x,y]か文字で指定"); else sb.Append("\n部品(番号 種類 \"名前\"=\"値\" 中心x,y):\n").Append(Reader.Describe(items)); }
            else if (items.Count > 0)
            {
                var add = items.Where(i => !told.ContainsKey(i.Id)).ToList(); var gone = told.Values.Where(i => !now.ContainsKey(i.Id)).ToList();
                var mod = items.Where(i => told.ContainsKey(i.Id) && Differs(told[i.Id], i)).ToList();
                if (add.Count + gone.Count + mod.Count == 0) sb.Append("\n部品の変化なし(前の番号のまま使える)");
                bool every = items.Count <= 70; Func<List<Item>, string> brief = l => every ? " " + string.Join(", ", l.Take(40).Select(i => i.Id + " " + i.Name)) : "\n" + Reader.Describe(l);
                if (add.Count > 0) sb.Append("\n増えた部品:").Append(brief(add)); if (mod.Count > 0) sb.Append("\n変わった部品:").Append(brief(mod));
                if (gone.Count > 0) sb.Append("\n消えた部品: ").Append(string.Join(", ", gone.Take(40).Select(i => i.Id + " " + i.Name))); if (every) sb.Append("\nいまの部品すべて:\n").Append(Reader.Describe(items)); else sb.Append("\nほかの部品は前の番号のまま");
            }
            told = now; loose = false; v.Text = sb.ToString();
            var fr = Rectangle.Intersect(Native.Frame(fg), Whole); int wide = Eye.W; var foc = items.FirstOrDefault(i => i.Focus); var cp = System.Windows.Forms.Cursor.Position; cp.Offset(-Eye.Org.X, -Eye.Org.Y); var und = items.Where(i => i.Box.Contains(cp) && i.Box.Width * i.Box.Height < 40000).OrderBy(i => i.Box.Width * i.Box.Height).FirstOrDefault() ?? items.FirstOrDefault(i => (i.Kind == "check" || i.Kind == "radio") && cp.X > i.Box.Right && cp.X < i.Box.Right + 400 && cp.Y >= i.Box.Top - 6 && cp.Y <= i.Box.Bottom + 6);      // 添え字に載っても丸や四角の色が変わる
            Seen = fr.Width < 80 || fr.Height < 40 || fr.X < 0 || fr.Y < 0 ? null : new Sight { Win = fr, Moving = Eye.Flowing(), Lines = old, Ids = items.Select(i => i.Id).ToArray(), Under = und == null ? Rectangle.Empty : und.Box, Focus = foc == null || foc.Kind != "edit" ? Rectangle.Empty : foc.Box, Look = Task.Run(() => Sight.Tiles(px, wide, fr)),
                Parts = Native.ProcName(fg) + "|" + Native.Title(fg) + "|" + string.Join("\n", items.Select(i => i.Kind + "\t" + i.Name + "\t" + i.Value + "\t" + i.State + "\t" + i.Near + "\t" + i.Off + i.Focus + i.Secret + i.Box)) };
            Log.W(string.Format("見る {0:0}ms 部品{1}({2:0}ms) {3}", Eye.Now - t, items.Count, Reader.ItemsMs, full ? "全体" : any ? "変化のみ " + Box(area) : "変化なし")); return v;
        }
        static bool Differs(Item a, Item b) { return a.Name != b.Name || a.Value != b.Value || a.State != b.State || a.Off != b.Off || a.Focus != b.Focus || Math.Abs(a.Center.X - b.Center.X) + Math.Abs(a.Center.Y - b.Center.Y) > 6; }

        // ---- 対象を座標にする ----
        public class Hit { public AutomationElement El; public Point P; public string Name, Kind = ""; public bool Secret; public Rectangle Box; }
        public static bool Num(object o) { return o is int || o is double || o is decimal || o is long; }
        public static int I(object o) { return (int)Math.Round(Convert.ToDouble(o)); }
        public static object[] Arr(object o) { return o is ArrayList ? ((ArrayList)o).ToArray() : o as object[]; }
        public Point Real(object[] a) { if (a == null || a.Length < 2 || !Num(a[0]) || !Num(a[1])) throw new OpError("座標は[x,y]"); return new Point(Math.Max(0, Math.Min(Eye.W - 1, (int)(Convert.ToDouble(a[0]) * Eye.Scale))), Math.Max(0, Math.Min(Eye.H - 1, (int)(Convert.ToDouble(a[1]) * Eye.Scale)))); }
        public Rectangle RealBox(object o) { var a = Arr(o); if (a == null || a.Length < 4) throw new OpError("範囲は[x,y,幅,高さ]"); var p = Real(a); return Rectangle.Intersect(new Rectangle(p.X, p.Y, Math.Max(4, (int)(Convert.ToDouble(a[2]) * Eye.Scale)), Math.Max(4, (int)(Convert.ToDouble(a[3]) * Eye.Scale))), Whole); }

        public Hit Find(object t, int ms)
        {
            var a = Arr(t);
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
                if (f == Eye.Found.Lost && Eye.ChangedSince(seenAt, new Rectangle(p.X - 20, p.Y - 20, 40, 40)) != null) throw new OpError("その場所の表示はもう変わっている");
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
            double t0 = Eye.Now; long ocrSeq = -1;
            while (true)
            {
                var m = Reader.Match(Reader.Look(400, false), s);
                if (m != null && Reader.Norm(m.Name) == Reader.Norm(s))
                {   // 同じ名前が並ぶときに黙って先頭を押すと、押し間違いになる
                    var tw = Reader.Twins(Reader.Look(400, false), m); if (tw.Count > 1) throw new OpError("「" + s + "」が" + tw.Count + "個ある。番号で指す: " + string.Join(", ", tw.Take(14).Select(i => i.Id + (i.Near != null ? "〔" + i.Near + "〕" : "(" + (int)(i.Center.X / Eye.Scale) + "," + (int)(i.Center.Y / Eye.Scale) + ")"))));
                }
                if (m != null) { try { var r = m.El.Current.BoundingRectangle; if (!r.IsEmpty) { var b = Reader.BoxOf(r); return new Hit { P = new Point(b.X + b.Width / 2, b.Y + b.Height / 2), Name = m.Name, Kind = m.Kind, Secret = m.Secret, Box = b, El = m.El }; } } catch { } }
                if (ocrSeq != Eye.SeqAll && Eye.Now - Eye.LastChange > 60)
                {
                    ocrSeq = Eye.SeqAll; var b = Reader.FindText(s, Eye.Snapshot(), Front()); if (b == null && Grants == null && Eye.Now - t0 > 1200)
                    {   // 窓の外は、前の窓が出したメニューとタスクバーだけ。後ろにある別のアプリの文字を押さない
                        b = Reader.FindText(s, Eye.Snapshot()); if (b != null) { var fw = Hand.External(); var bw = WinAt(new Point(b.Value.X + b.Value.Width / 2, b.Value.Y + b.Value.Height / 2)); if (bw != fw && !Taskbar(bw) && Native.GetWindow(bw, 4) != fw) b = null; }
                    }
                    if (b != null) return new Hit { P = new Point(b.Value.X + b.Value.Width / 2, b.Value.Y + b.Value.Height / 2), Name = s, Box = b.Value };
                }
                if (Halt()) throw new OpError("中断");
                bool idle = Eye.Now - Math.Max(t0, Eye.LastChange) > 900 && !Loading(Whole, true);      // 画面が止まっていて見つからないなら早めに諦める。読み込み中なら待つ
                if (Eye.Now - t0 > ms || idle) throw new OpError("見つからない: " + s); Thread.Sleep(12);
            }
        }

        // ---- 操作 ----
        static readonly HashSet<string> Quiet = new HashSet<string> { "expect", "when", "say", "clear", "circle", "arrow", "zoom", "shot", "watch", "wait", "cursor", "confirm", "clip", "display", "windows" };
        public string Do(string n, object[] a)
        {
            LastName = null; if (n == "clip" || !Quiet.Contains(n)) NeedDeal();
            if (Only != null && (n == "open" || (n == "focus" && !Reader.Wins().Any(h => !Off(h) && Native.Title(h).Contains(Convert.ToString(a.Length > 1 ? a[1] : "")))) || ((n == "key" || n == "hold") && a.Length > 1 && System.Text.RegularExpressions.Regex.IsMatch(Convert.ToString(a[1]), "win|alt.*tab", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))) throw new Refused("試験中は試験場の外へ出ない"); if (!Quiet.Contains(n)) { actAt = Eye.Now; LastOp = n; } string r = Do1(n, a); Named += " " + LastName; if (n == "type" || n == "fill" || n == "clip") Typed++; Note(n, a); return r;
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
            Log.W("  値の変化: " + bad.Count + "件"); throw new OpError("押す直前に、入力した値が変わっていた。まだ押していない。" + string.Join("。", bad) + "。書式だけの違いなら続けてよい。中身が違うなら押さずに、利用者へ知らせて終える");
        }
        string Do1(string n, object[] a)
        {
            Func<int, object> A = i => a.Length > i ? a[i] : null; Func<int, string> S = i => A(i) == null ? "" : Convert.ToString(A(i)); Func<int, double, double> D = (i, d) => Num(A(i)) ? Convert.ToDouble(A(i)) : d;
            if (n == "key" || n == "type" || n == "drag" || n == "scroll" || n == "clip" || n == "focus") loose = true;
            switch (n)
            {
                case "click":
                    {
                        Front1(); // 窓の題名を押そうとしたときは、その窓を前に出す
                        if (A(1) is string && S(2) == "" && Reader.Match(Reader.Look(400, false), S(1)) == null && Reader.Wins().Any(x => !Hand.IsOwn(x) && Native.Title(x) == S(1))) return Do1("focus", new object[] { "focus", S(1) });
                        var words = (S(2) + " " + S(3)).ToLowerInvariant().Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries); string how = words.FirstOrDefault(w => w == "right" || w == "middle" || w == "double" || w == "triple" || w == "hover") ?? ""; string mods = string.Join("+", words.Where(w => w != how && w != "left"));
                        var h = Find(A(1), 3500); LastName = h.Name; LastKind = h.Kind ?? ""; GateAt(h.P); if (how != "hover" && how != "right") Pressing(h, A(1)); bool pushes = how != "hover" && how != "right" && (h.Kind == "button" || h.Kind == "link" || h.El == null); if (pushes) Base(); loose = true;
                        if (h.El != null && (h.Kind == "button" || h.Kind == "link" || h.Kind == "check") && Native.Class(Hand.External()).StartsWith("Chrome_WidgetWin")) { string by = Reader.Covered(h.El, h.P); for (int k = 0; k < 7 && by != null && !Halt(); k++) { Thread.Sleep(110); by = Reader.Covered(h.El, h.P); } 
                            // 名前の無い物が当たったときは、背景を大まかに返しただけのことがある。実際に重ねてみて指の形になれば、押せる
                            if (by == "手前の画面") { Hand.Glide(h.P, Halt); for (int k = 0; k < 6 && by != null && !Halt(); k++) { Thread.Sleep(20); if (Native.HandCursor()) { by = null; Log.W("  重なり: カーソルが指の形なので押せる"); } } }
                            if (by != null) throw new OpError("「" + h.Name + "」は手前の物(" + by + ")に隠れていて押せない。先に手前の物を閉じる"); }
                        bool moving = h.Name == null && (Arr(A(1)) != null || S(1).StartsWith("動く物")) && Eye.Now - Eye.LastChange < 80; if (!moving) Hand.Glide(h.P, Halt); if (Halt()) return null; if (pushes) Still(true); if (moving) { h = Find(A(1), 3500); GateAt(h.P); } actAt = Eye.Now;      // 確かめている間にも動くので、押す瞬間に狙い直す
                        object was = how == "" && mods == "" && h.El != null ? Reader.Picked(h.El) : null; if (mods == "") Hand.Click(h.P, how); else Hand.With(mods, () => Hand.Click(h.P, how));
                        if (was != null) for (int k = 0; k < 2; k++)
                        {
                            double t = Eye.Now; object now; do { now = Reader.Picked(h.El); if (now == null || (was is bool ? true.Equals(now) : !was.Equals(now))) return null; Thread.Sleep(8); } while (Eye.Now - t < 260 && !Halt());
                            if (k == 1 || !(was is bool)) throw new OpError("押したが「" + h.Name + "」が切り替わらなかった"); Hand.Click(h.P, "");      // 選択ボタンは二度押しても害がない
                        } return null;
                    }
                case "fill":
                    {
                        Front1(); var h = Find(A(1), 3500); LastName = h.Name; if (h.El != null) h.P = Reader.Reach(h.El, h.Box, h.P); GateAt(h.P); if (h.El == null) { var at = Reader.At(h.P); if (at != null) { h.El = at.El; h.Secret = at.Secret; } } if (h.Secret) throw new OpError("秘密の欄には入力しない。利用者に任せる"); string s = S(2); Check(Guard.Text(s, s.Contains("\n")));
                        if (h.El != null) { puts.RemoveAll(x => Automation.Compare(x.El, h.El)); if (!Reader.UrlBar(h.El)) puts.Add(new Put { El = h.El, Name = h.Name, Want = s }); }
                        if (h.El != null && Reader.Slide(h.El, s)) return null;
                        if (h.El != null && Reader.Choose(h.El, s)) { var c = puts.LastOrDefault(); if (c != null) c.Pick = Core(s); return null; }      // 「4」で「4名」を選ぶこともあるので、選択欄は含まれていれば同じとみなす
                        Hand.Glide(h.P, Halt); if (Halt()) return null; Hand.Click(h.P, ""); Thread.Sleep(20); if (h.El != null && !Reader.HasFocus(h.El, 120)) { Hand.Click(h.P, ""); Reader.HasFocus(h.El, 150); } Hand.LeaveOwn(); string was = Reader.ValueOf(h.El); Hand.Chord("ctrl+a"); if (!Long(s) || !Paste(s, h.El, true, was)) Hand.Type(s, Halt); string now = Reader.Arrived(h.El, s, true, 400, was); if (string.IsNullOrEmpty(now) || Halt()) return null;
                        if (Hand.External() != IntPtr.Zero && s.Length > 8 && now != was && !Halt() && Reader.HasFocus(h.El, 150))
                        {   // 装飾つきの入力欄は、速い打ち込みで文字が前後することがある。貼り付けで入れ直す
                            Hand.Chord("ctrl+a"); Paste(s, h.El, true, was); now = Reader.Arrived(h.El, s, true, 900, was); if (string.IsNullOrEmpty(now) || Halt()) return "打ち込みが崩れたので貼り付けで入れ直した";
                        }
                        if (was != null && (now == was || now == "(空)")) throw new OpError("入力が欄に届かなかった。今の値: " + now); throw new OpError("欄の値が「" + now + "」になり、入力した文字と違う");
                    }
                case "type":
                    {
                        Front1(); var f = Reader.Focused(); if (f != null && f.Secret) throw new OpError("秘密の欄には入力しない。利用者に任せる"); string s = S(1); bool nl = s.Contains("\n");
                        Check(Guard.Text(s, nl) ?? (nl && (f == null || !f.Kind.EndsWith(".Document")) ? Guard.Pressing("enter", Reader) : null)); Front1(); if (!Long(s) || !Paste(s, f == null ? null : f.El, false)) Hand.Type(s, Halt); if (!nl && f != null && s.Length < 400) Reader.Arrived(f.El, s, false, 250); return null;
                    }
                case "key":
                    {
                        string k = S(1); if (Guard.Never(k)) throw new OpError("音声入力や録音のキーは押さない"); Front1();
                        Check(Guard.Key(k) ?? (Grants != null ? Guard.System(k) : null) ?? Guard.Pressing(k, Reader)); Front1(); if (k.ToLowerInvariant().EndsWith("enter")) Still(false); int rep = Math.Max(1, Math.Min(100, (int)D(2, 1))); actAt = Eye.Now;
                        for (int i = 0; i < rep && !Halt(); i++) { Hand.Chord(k); Thread.Sleep(15); } return null;
                    }
                case "hold": { string k = S(1); if (Guard.Never(k)) throw new OpError("音声入力や録音のキーは押さない"); Front1(); Check(Guard.Key(k) ?? (Grants != null ? Guard.System(k) : null) ?? Guard.Pressing(k, Reader)); Front1(); Hand.Hold(k, Math.Min(100, Math.Max(0, D(2, 1))) * 1000, Halt); return null; }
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
                        if (Grants != null) { string w = S(1), key, name; if (!Hand.Resolve(w, out key, out name)) throw new OpError("アプリが見つからない: " + w); if (Regex.IsMatch(name, "^(コマンド|Windows PowerShell|ターミナル|Git Bash|Git CMD|レジストリ)")) Check("コマンド画面「" + name + "」を開きます");
                            bool url = name.StartsWith("http", StringComparison.OrdinalIgnoreCase); if (!url) { string nk = "name:" + (Directory.Exists(name) ? "エクスプローラー" : name.ToLowerInvariant()); Grants.Add(nk); } }
                        var was = Native.GetForegroundWindow(); string got = Hand.Open(S(1)); var h = Hand.External();
                        if (Grants != null && h == was && AppKey(h) == "claude") throw new OpError("開いたが前に出てこない: " + got + "。focus で題名を指定する"); if (Grants != null && h != was && AppKey(h) != "claude" && Grants.Contains("name:" + (Directory.Exists(got) ? "エクスプローラー" : got.ToLowerInvariant()))) Grants.Add(AppKey(h)); Gate(h); if (Grants != null) Target = h; return "開いた: " + got;
                    }
                case "focus": { Hand.Focus(S(1)); var h = Hand.External(); Gate(h); if (Grants != null) Target = h; return null; }
                case "windows": return "窓:\n" + Back.List(this);
                case "expect": return Expect(A(1), D(2, 3000));
                case "when": return When(A(1) as Dictionary<string, object>);
                case "reflex": Front1(); return new Reflex(this).Run(A(1) as Dictionary<string, object>);
                case "wait": { double t = Eye.Now, ms = Math.Min(100, Math.Max(0, D(1, 1))) * 1000; while (Eye.Now - t < ms && !Halt()) Thread.Sleep(5); return null; }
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
            double from = actAt, t0 = Eye.Now; long sq = -1;
            while (true)
            {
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
            Func<bool> hit;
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
            while (!hit()) { if (Halt()) return null; if (Eye.Now - t0 > ms) throw new OpError("時間内に条件が満たされなかった"); Thread.Sleep(1); }
            seen = Eye.Snapshot(); seenAt = Eye.Now; return null;
        }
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
