using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Kestrel
{
    // マウス・キーボード・窓の操作
    public static class Hand
    {
        static readonly int Own = Process.GetCurrentProcess().Id;
        static IntPtr lastExternal;
        public static int GlideMs = 60;                  // 0 で瞬間移動
        public static Action<Point> Moved;
        public static Action<Point, bool> PassThrough;   // 自分の操作バーの上を押すとき、バーを素通しにする

        public static bool IsOwn(IntPtr h) { return Native.Pid(h) == Own; }
        public static IntPtr External()
        {
            var h = Native.GetForegroundWindow();
            if (h != IntPtr.Zero && !IsOwn(h)) { lastExternal = h; return h; }
            if (lastExternal != IntPtr.Zero && Native.IsWindow(lastExternal)) return lastExternal;
            foreach (var w in Reader.Wins()) if (!IsOwn(w) && Native.Title(w) != "" && !Native.IsIconic(w)) return w;
            return h;
        }
        public static bool Activate(IntPtr h)
        {
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            for (int i = 0; i < 6; i++)
            {
                if (Native.GetForegroundWindow() == h) return true;
                if (i == 0) { Native.SetForegroundWindow(h); Thread.Sleep(4); if (Native.GetForegroundWindow() == h) return true; }      // しばらく入力が無ければ、頼むだけで出せる。先にキーを送ると、その機会を逃す
                Key(0xFC, true); Key(0xFC, false);       // 前面切替の許可を得るための無害なキー
                if ((i == 2 || i == 4) && Regex.IsMatch(Native.Class(Native.GetForegroundWindow()), "^(XamlExplorerHostIslandWindow|MultitaskingViewFrame|TaskListThumbnailWnd)$")) { Key(0x1B, true); Key(0x1B, false); var o = Native.GetForegroundWindow(); for (int k = 0; k < 30 && Native.GetForegroundWindow() == o; k++) Thread.Sleep(20); }      // 窓の切り替え画面が開いていると、どの窓も前に出せない
                Native.SetForegroundWindow(h); Thread.Sleep(i == 0 ? 8 : 30);
            }
            return Native.GetForegroundWindow() == h;
        }
        public static void LeaveOwn() { var f = Native.GetForegroundWindow(); if (IsOwn(f)) { var e = External(); if (!IsOwn(e)) Activate(e); } }

        static void Send(params Native.INPUT[] i)
        {
            if (Native.SendInput((uint)i.Length, i, Marshal.SizeOf(typeof(Native.INPUT))) != i.Length)
                throw new OpError("Windowsが入力を拒否した(管理者権限の画面の可能性)");
        }
        static Native.INPUT M(uint f, int x, int y, int data)
        { var i = new Native.INPUT { type = 0 }; i.u.m = new Native.MOUSEINPUT { dx = x, dy = y, flags = f, mouseData = data }; return i; }
        static Native.INPUT K(ushort vk, ushort scan, uint f)
        { var i = new Native.INPUT { type = 1 }; i.u.k = new Native.KEYBDINPUT { vk = vk, scan = scan == 0 && vk != 0 ? (ushort)Native.MapVirtualKey(vk, 0) : scan, flags = f }; return i; }
        static void Key(ushort vk, bool down) { Send(K(vk, 0, down ? 0u : 2u)); }

        static Native.INPUT MoveTo(Point p)
        {
            int x = Native.GetSystemMetrics(76), y = Native.GetSystemMetrics(77), w = Native.GetSystemMetrics(78), h = Native.GetSystemMetrics(79);
            return M(0xC001, (int)((p.X + Eye.Org.X - x + 0.5) * 65536 / w), (int)((p.Y + Eye.Org.Y - y + 0.5) * 65536 / h), 0);
        }
        public static void Glide(Point to, Func<bool> stop)
        {
            var a = Cursor(); double t0 = Eye.Now, d = Math.Sqrt(Math.Pow(a.X - to.X, 2) + Math.Pow(a.Y - to.Y, 2));
            double ms = GlideMs * Math.Min(1, d / 500);
            while (ms > 4 && !stop())
            {
                double k = (Eye.Now - t0) / ms; if (k >= 1) break; k = 1 - Math.Pow(1 - k, 3);
                var p = new Point((int)(a.X + (to.X - a.X) * k), (int)(a.Y + (to.Y - a.Y) * k));
                Send(MoveTo(p)); if (Moved != null) Moved(p); Thread.Sleep(4);
            }
            if (stop()) return;
            Send(MoveTo(to)); if (Moved != null) Moved(to);
        }
        // 同じ場所に居続けると「重ねた」と伝わらないので、1点だけ動かして戻す
        public static void Nudge() { var p = Cursor(); Send(MoveTo(new Point(p.X + 1, p.Y))); Thread.Sleep(8); Send(MoveTo(p)); }
        public static Point Cursor() { POINT a; Native.GetCursorPos(out a); return new Point(a.X - Eye.Org.X, a.Y - Eye.Org.Y); }
        public static bool Held; public static void Button(bool down) { if (down == Held) { if (down) throw new OpError("ボタンはもう押している"); return; } Send(M(down ? 2u : 4u, 0, 0, 0)); Held = down; }
        // 修飾キーを押したまま動作する。例外が出ても必ず離す
        public static void With(string mods, Action act)
        {
            var ks = Keys(mods); foreach (var k in ks) { if (k != 0x10 && k != 0x11 && k != 0x12) throw new OpError("クリックと一緒に押せるのは ctrl/shift/alt"); }
            foreach (var k in ks) Send(K(k, 0, 0)); try { act(); } finally { foreach (var k in ks) Send(K(k, 0, 2)); }
        }
        public static void Hold(string s, double ms, Func<bool> stop)
        {
            var ks = Keys(s); double t = Eye.Now; try { foreach (var k in ks) Send(K(k, 0, Ext(k) ? 1u : 0u)); while (Eye.Now - t < ms && !stop()) { Thread.Sleep(30); if (Eye.Now - t > 400) Send(K(ks[ks.Count - 1], 0, Ext(ks[ks.Count - 1]) ? 1u : 0u)); } }
            finally { ks.Reverse(); foreach (var k in ks) Send(K(k, 0, Ext(k) ? 3u : 2u)); }
        }
        public static void Click(Point p, string how)
        {
            if (PassThrough != null) PassThrough(p, true);
            try
            {
                if (how == "hover") { Send(MoveTo(p)); return; }
                uint dn = 2, up = 4; if (how == "right") { dn = 8; up = 16; } if (how == "middle") { dn = 32; up = 64; }
                int n = how == "double" ? 2 : how == "triple" ? 3 : 1;
                Send(MoveTo(p));
                for (int i = 0; i < n; i++) { Send(M(dn, 0, 0, 0)); Thread.Sleep(8); Send(M(up, 0, 0, 0)); if (i < n - 1) Thread.Sleep(25); }
            }
            finally { if (PassThrough != null) { Thread.Sleep(5); PassThrough(p, false); } }
        }
        public static void Drag(Point a, Point b, Func<bool> stop)
        {
            Glide(a, stop); if (stop()) return; Send(M(2, 0, 0, 0));
            try { Thread.Sleep(40); for (int i = 1; i <= 14 && !stop(); i++) { Send(MoveTo(new Point(a.X + (b.X - a.X) * i / 14, a.Y + (b.Y - a.Y) * i / 14))); Thread.Sleep(9); } Thread.Sleep(40); }
            finally { Send(M(4, 0, 0, 0)); }
        }
        public static void Scroll(string dir, int n)
        {
            bool hz = dir == "left" || dir == "right"; int s = (dir == "up" || dir == "right") ? 120 : -120;
            for (int i = 0; i < Math.Min(60, n); i++) { Send(M(hz ? 0x1000u : 0x800u, 0, 0, s)); Thread.Sleep(5); }
        }
        public static void Type(string s, Func<bool> stop)
        {
            var b = new List<Native.INPUT>(); int since = 0;
            foreach (char c in s.Replace("\r\n", "\n"))
            {
                if (c == '\n') { b.Add(K(0x0D, 0, 0)); b.Add(K(0x0D, 0, 2)); }
                else if (c == '\t') { b.Add(K(9, 0, 0)); b.Add(K(9, 0, 2)); }
                else { b.Add(K(0, c, 4)); b.Add(K(0, c, 6)); }
                if (++since >= 16) { Send(b.ToArray()); b.Clear(); since = 0; Thread.Sleep(4); if (stop()) return; }
            }
            if (b.Count > 0) Send(b.ToArray());
        }
        static readonly Dictionary<string, ushort> Names = new Dictionary<string, ushort> {
            {"ctrl",0x11},{"control",0x11},{"shift",0x10},{"alt",0x12},{"win",0x5B},{"enter",0x0D},{"return",0x0D},{"esc",0x1B},{"escape",0x1B},{"tab",9},{"space",0x20},
            {"backspace",8},{"delete",0x2E},{"del",0x2E},{"insert",0x2D},{"home",0x24},{"end",0x23},{"pageup",0x21},{"pagedown",0x22},{"left",0x25},{"up",0x26},{"right",0x27},{"down",0x28},
            {"plus",0xBB},{"minus",0xBD},{"comma",0xBC},{"period",0xBE},{"slash",0xBF},{"printscreen",0x2C},{"apps",0x5D} };
        static bool Ext(ushort v) { return (v >= 0x21 && v <= 0x2E) || v == 0x5B || v == 0x5D; }
        public static List<ushort> Keys(string s)
        {
            var ks = new List<ushort>();
            foreach (var raw in s.ToLowerInvariant().Split('+'))
            {
                string k = raw.Trim(); ushort v; int f;
                if (Names.TryGetValue(k, out v)) ks.Add(v);
                else if (k.Length == 1 && char.IsLetterOrDigit(k[0]) && k[0] < 128) ks.Add(char.ToUpperInvariant(k[0]));
                else if (k.StartsWith("f") && int.TryParse(k.Substring(1), out f) && f >= 1 && f <= 24) ks.Add((ushort)(0x6F + f));
                else throw new OpError("知らないキー: " + raw);
            }
            return ks;
        }
        public static void Chord(string s)
        {
            var ks = Keys(s);
            var l = new List<Native.INPUT>();
            foreach (var k in ks) l.Add(K(k, 0, Ext(k) ? 1u : 0u));
            ks.Reverse(); foreach (var k in ks) l.Add(K(k, 0, Ext(k) ? 3u : 2u));
            Send(l.ToArray());
        }

        // ---- アプリの起動。名前の一致したスタートメニュー項目・http(s)・実在フォルダだけを開く ----
        static List<KeyValuePair<string, string>> apps;
        static readonly Dictionary<string, string> Alias = new Dictionary<string, string> {
            {"notepad","メモ帳"},{"calculator","電卓"},{"calc","電卓"},{"explorer","エクスプローラー"},{"file explorer","エクスプローラー"},{"paint","ペイント"},{"settings","設定"},{"chrome","google chrome"},{"edge","microsoft edge"} };
        // 窓の題名と、用件の中の呼び名(メモ帳 と Notepad など)が同じアプリを指すか
        public static bool Nick(string title, string plan)
        {
            string t = title.ToLowerInvariant(), p = plan.ToLowerInvariant(); Func<string, string, bool> has = (s, w) => Regex.IsMatch(w, "^[a-z ]+$") ? Regex.IsMatch(s, "(?<![a-z])" + w + "(?![a-z])") : s.Contains(w);
            return Alias.Any(a => a.Key != "settings" && (has(p, a.Key) && has(t, a.Value) || has(p, a.Value) && has(t, a.Key)));
        }
        public static void LoadApps()
        {
            var l = new List<KeyValuePair<string, string>>();
            try
            {
                Func<object, string, bool, object[], object> of = (o, n, call, a) => o.GetType().InvokeMember(n, call ? System.Reflection.BindingFlags.InvokeMethod : System.Reflection.BindingFlags.GetProperty, null, o, a);
                object sh = Activator.CreateInstance(System.Type.GetTypeFromProgID("Shell.Application")), list = of(of(sh, "NameSpace", true, new object[] { "shell:AppsFolder" }), "Items", true, null);
                foreach (object i in (System.Collections.IEnumerable)list) l.Add(new KeyValuePair<string, string>((string)of(i, "Name", false, null), (string)of(i, "Path", false, null)));
            }
            catch (Exception e) { Log.W("アプリ一覧: " + e.Message); }
            apps = l;
        }
        // 開く前に、何が開くのかを確かめる
        public static readonly Regex Page = new Regex("^ms-settings:[a-z0-9-]*$", RegexOptions.IgnoreCase);      // 設定アプリの中の画面
        public static string Real(string w) { string al; if (Page.IsMatch(w.Trim())) w = "設定"; return Alias.TryGetValue(w.Trim().ToLowerInvariant(), out al) ? al : w; }
        // マウスを相対量で動かす。視点をマウスで回すゲーム用
        public static void Aim(int dx, int dy, double ms, Func<bool> stop)
        {
            int n = Math.Max(1, (int)(ms / 8)), x = 0, y = 0; for (int i = 1; i <= n && !stop(); i++) { int nx = dx * i / n, ny = dy * i / n; Send(M(1, nx - x, ny - y, 0)); x = nx; y = ny; if (i < n) Thread.Sleep(8); }
        }
        public static bool Resolve(string what, out string key, out string name)
        {
            string w = what.Trim(); if (Page.IsMatch(w)) return Resolve("設定", out key, out name) || Resolve("settings", out key, out name); key = name = w; if (Regex.IsMatch(w, @"^https?://[^\s""]+$", RegexOptions.IgnoreCase) || (w.Length > 2 && w[1] == ':' && Directory.Exists(w))) return true;
            for (int i = 0; apps == null && i < 100; i++) Thread.Sleep(30); string n = w.ToLowerInvariant(), al; if (Alias.TryGetValue(n, out al) && !(apps ?? new List<KeyValuePair<string, string>>()).Any(a => a.Key.ToLowerInvariant() == n)) n = al;
            var hit = (apps ?? new List<KeyValuePair<string, string>>()).Where(a => a.Key.ToLowerInvariant().Contains(n)).OrderBy(a => a.Key.Length).FirstOrDefault(); if (hit.Key == null) return false; key = hit.Value; name = hit.Key; return true;
        }
        static readonly Regex Browsers = new Regex("^(chrome|msedge|firefox|brave|vivaldi|opera)$");
        // ページの題名が付くまで待つ。題名がアドレスや「無題」の間は、まだ中身が届いていない
        static void Titled(IntPtr h)
        {
            double t = Eye.Now, since = t; string was = null; while (Eye.Now - t < 4000 && Native.GetForegroundWindow() == h) { string now = Native.Title(h), p = Regex.Replace(now, @"\s[-–—]\s(Google Chrome|Chrome|Brave|Vivaldi|Opera|Mozilla Firefox|([^-–—]+[-–—]\s*)?Microsoft\W*Edge)$", "").Trim(); if (now != was) { was = now; since = Eye.Now; }
                if (Eye.Now - since > 60 && p != "" && !Regex.IsMatch(p, @"^(無題|Untitled|新しいタブ|New Tab|about:blank|読み込み中.*|Loading.*|(https?://)?[\w-]+(\.[\w-]+)+(:\d+)?([/?#]\S*)?)$", RegexOptions.IgnoreCase)) return; Thread.Sleep(10); }
        }
        public static string Open(string what)
        {
            IntPtr before = Native.GetForegroundWindow(), back = IntPtr.Zero; var had = new HashSet<IntPtr>(Reader.Wins()); string w = what.Trim(), leaf = null, t1 = Native.Title(before); bool url = Regex.IsMatch(w, @"^https?://[^\s""]+$", RegexOptions.IgnoreCase), tab = url && Browsers.IsMatch(Native.ProcName(before));
            if (url) Process.Start(new ProcessStartInfo(w) { UseShellExecute = true });
            else if (Page.IsMatch(w)) { string k, app; if (!Resolve(w, out k, out app)) app = "設定"; Process.Start(new ProcessStartInfo(w) { UseShellExecute = true }); w = app; if (Native.Title(before) == app) { Thread.Sleep(120); return w; } }
            else if (w.Length > 2 && w[1] == ':' && Directory.Exists(w)) { leaf = Path.GetFileName(w.TrimEnd('\\')); Process.Start("explorer.exe", "\"" + w.TrimEnd('\\') + "\""); }
            else
            {
                for (int i = 0; apps == null && i < 100; i++) Thread.Sleep(30);
                string n = w.ToLowerInvariant(), al; if (Alias.TryGetValue(n, out al) && !(apps ?? new List<KeyValuePair<string, string>>()).Any(a => a.Key.ToLowerInvariant() == n)) n = al;
                var hit = (apps ?? new List<KeyValuePair<string, string>>()).Where(a => a.Key.ToLowerInvariant().Contains(n)).OrderBy(a => a.Key.Length).ToList();
                if (hit.Count == 0) throw new OpError("アプリが見つからない: " + what);
                Process.Start("explorer.exe", "\"shell:AppsFolder\\" + hit[0].Value + "\""); w = hit[0].Key;
            }
            double t0 = Eye.Now, tried = 0;
            while (Eye.Now - t0 < 6000) { var h = Native.GetForegroundWindow(); if (h != before && h != IntPtr.Zero && !IsOwn(h) && Native.Title(h) != "") { if (url) Titled(h); return w; }
                if (tab && h == before && (Native.Title(h) != t1 || Eye.Now - t0 > 1500)) { Titled(h); return w; } Thread.Sleep(10);      // もう前にあるブラウザには新しいタブで開くので、窓は入れ替わらない
                // 管理者権限のアプリなどが前面を離さないと、開いた窓は後ろに出る。名前の合う窓があれば、こちらで前に出す
                if (Eye.Now - t0 > 700 && Eye.Now - tried > 500) { tried = Eye.Now; back = leaf != null ? Reader.Wins().Where(x => x != before && Native.Class(x) == "CabinetWClass" && (Native.Title(x) == leaf || Native.Title(x).StartsWith(leaf + " - ") || leaf == "" && !had.Contains(x))).OrderBy(x => had.Contains(x)).FirstOrDefault() : Reader.Wins().FirstOrDefault(x => x != before && !IsOwn(x) && (had.Contains(x) ? Native.Title(x) == w || Native.Title(x).EndsWith(" - " + w) : Native.Title(x).Contains(w))); if (back != IntPtr.Zero && Activate(back)) { Log.W("  後ろに開いた窓を前に出した"); return w; } } }
            if (back != IntPtr.Zero) throw new OpError("「" + w + "」は開いたが、前面に出せない。「" + Native.ProcName(Native.GetForegroundWindow()) + "」が前面を離さない。管理者権限のアプリなら、利用者に、ほかの窓を一度クリックしてもらう");
            return w;
        }
        public static void Focus(string title)
        {
            string n = title.ToLowerInvariant();
            foreach (var h in Reader.Wins().OrderBy(x => { string t = Native.Title(x).ToLowerInvariant(); return t == n || t.StartsWith(n + " - ") ? 0 : 1; })) if (!IsOwn(h) && Native.Title(h).ToLowerInvariant().Contains(n)) { if (Activate(h)) return; throw new OpError("前面に出せない: " + title + "。「" + Native.ProcName(Native.GetForegroundWindow()) + "」が前面を離さない。管理者権限のアプリなら、こちらからは動かせない。利用者に、ほかの窓を一度クリックしてもらう"); }
            throw new OpError("窓がない: " + title);
        }
    }

    public class OpError : Exception { public OpError(string m) : base(m) { } }

    // 本人の操作を見張る。自分が送った入力(注入フラグつき)は数えない
    public class Watcher
    {
        public double LastUser = -1e9; public Action Esc; int px = -1, py; double moved, movedAt;
        Native.HookProc mp, kp;
        public void Start()
        {
            var t = new Thread(() => {
                mp = Mouse; kp = Keyb; var m = Native.GetModuleHandle(null);
                Native.SetWindowsHookEx(14, mp, m, 0); Native.SetWindowsHookEx(13, kp, m, 0);
                System.Windows.Forms.Application.Run();
            }) { IsBackground = true, Priority = ThreadPriority.Highest }; t.SetApartmentState(ApartmentState.STA); t.Start();
        }
        IntPtr Mouse(int c, IntPtr w, IntPtr l)
        {
            if (c >= 0)
            {
                int x = Marshal.ReadInt32(l), y = Marshal.ReadInt32(l, 4), f = Marshal.ReadInt32(l, 12);
                if ((f & 1) == 0)
                {
                    if (w.ToInt32() == 0x200) { if (px >= 0) { if (Eye.Now - movedAt > 300) moved = 0; moved += Math.Abs(x - px) + Math.Abs(y - py); movedAt = Eye.Now; } if (moved > 12) LastUser = Eye.Now; }
                    else LastUser = Eye.Now;
                }
                px = x; py = y;
            }
            return Native.CallNextHookEx(IntPtr.Zero, c, w, l);
        }
        IntPtr Keyb(int c, IntPtr w, IntPtr l)
        {
            if (c >= 0 && (Marshal.ReadInt32(l, 8) & 0x10) == 0 && (w.ToInt32() == 0x100 || w.ToInt32() == 0x104))
            {
                if (Marshal.ReadInt32(l) == 0x1B) { if (Esc != null && Eye.Now - LastUser > 1500) Esc(); }
                else if (!Hand.IsOwn(Native.GetForegroundWindow())) LastUser = Eye.Now;
            }
            return Native.CallNextHookEx(IntPtr.Zero, c, w, l);
        }
    }

    // モデルの判断とは別に、手元で必ず効く安全確認
    public static class Guard
    {
        static readonly Regex Risky = new Regex(@"发送|回复|보내기|전송|답장|发布|发表|게시|공개|발행|올리기|购买|下单|支付|付款|结算|转账|预订|구매|주문|결제|송금|이체|예약 확정|删除|清空|卸载|格式化|覆盖|放弃更改|삭제|지우기|초기화|포맷|제거|덮어쓰기|비우기|登录|注销|退出登录|同步|取消订阅|로그인|로그아웃|탈퇴|해지|동기화|接受|允许|授权|批准|条款|隐私|启用|开启|동의|승인|허용|허가|약관|개인정보|켜기|확정|送信|送る|投稿|公開|ツイート|ポストする|返信する|購入|注文|支払|決済|振込|送金|申し込|申込|予約を確定|確定する|完全に削除|削除|消去|ごみ箱を空|初期化|フォーマット|アンインストール|退会|解約|サインアウト|ログアウト|同意|承認|許可|同期|サインイン|ログイン|有効にする|オンにする|\b(send|post|publish|tweet|reply|buy|purchase|order|pay|checkout|transfer|delete|remove|erase|discard|format|uninstall|unsubscribe|sign out|log out|sync|sign in|log in|turn on|enable|agree|accept|allow|approve|confirm|submit)\b", RegexOptions.IgnoreCase);
        static readonly HashSet<string> Terminals = new HashSet<string> { "cmd", "powershell", "pwsh", "windowsterminal", "openconsole", "conhost", "wsl", "bash", "mintty", "regedit", "powershell_ise" };
        static readonly HashSet<string> Chats = new HashSet<string> { "slack", "discord", "ms-teams", "teams", "line", "telegram", "whatsapp", "whatsapp.root", "outlook", "olk", "claude", "chatgpt", "signal", "messenger" };
        static readonly Regex ChatTitle = new Regex(@"gmail|slack|discord|teams|messenger|/ x\b|whatsapp|instagram|facebook|chatgpt|claude|gemini|outlook|chatwork|メール|受信トレイ", RegexOptions.IgnoreCase);
        // OK・はい・続行 のように名前だけでは中身が分からないボタンは、窓の文章で判断する
        static readonly Regex Vague = new Regex(@"^(确定|确认|好|是|继续|下一步|完成|开始|확인|예|계속|다음|완료|시작|ok|はい|yes|続行|次へ|continue|完了|開始する|始める|got it)$", RegexOptions.IgnoreCase);
        static readonly Regex Grave = new Regex(@"发送|回复|보내기|전송|답장|发布|发表|게시|공개|발행|올리기|购买|下单|支付|付款|结算|转账|预订|구매|주문|결제|송금|이체|예약 확정|删除|清空|卸载|格式化|覆盖|放弃更改|삭제|지우기|초기화|포맷|제거|덮어쓰기|비우기|账号|账户|登录|注销|退出登录|同步|取消订阅|계정|로그인|로그아웃|탈퇴|해지|동기화|接受|允许|授权|批准|条款|隐私|启用|开启|동의|승인|허용|허가|약관|개인정보|켜기|확정|同期|サインイン|同意|規約|プライバシー|削除|支払|購入|許可|送信|上書き(?!保存)|変更を破棄|\b(sync|sign in|consent|terms|privacy|delete|pay|purchase|permission|overwrite|discard)\b", RegexOptions.IgnoreCase);
        public static bool IsVague(string n) { return n != null && Vague.IsMatch(Regex.Replace(n, @"[\s(（].*$", "").Trim()); }
        static readonly Regex VoiceKeys = new Regex(@"^(win\+h|(win\+ctrl|ctrl\+win)\+[ls]|(win\+alt|alt\+win)\+[mk])$"), SystemKeys = new Regex(@"win|^alt\+(shift\+)?(tab|f4|esc)$|^ctrl\+(shift\+)?(esc|escape)$|^ctrl\+alt\+");
        public static bool Never(string k) { return VoiceKeys.IsMatch(k.ToLowerInvariant().Replace(" ", "")); }
        public static string System(string k) { return SystemKeys.IsMatch(k.ToLowerInvariant().Replace(" ", "")) ? "Windows 全体に効くキー「" + k + "」を押します" : null; }
        // Enter・Space・Alt+文字 で実際に押されるボタンを調べる。名前だけでは分からない押し方の抜け道をふさぐ
        public static string Pressing(string k, Reader r)
        {
            k = k.ToLowerInvariant().Replace(" ", ""); bool enter = k.EndsWith("enter") || k.EndsWith("return"), space = k == "space", alt = Regex.IsMatch(k, @"^alt\+[a-z0-9]$"), one = Regex.IsMatch(k, @"^[a-z]$");
            if (!enter && !space && !alt && !one) return null;
            var h = Hand.External(); var f = r.Focused(); bool dialog = Native.Class(h) == "#32770" || Native.GetWindow(h, 4) != IntPtr.Zero;
            if (one && !(dialog && (f == null || !(f.Kind.EndsWith(".Edit") || f.Kind.EndsWith(".Document"))))) return null;
            bool press = f != null && Regex.IsMatch(f.Kind, @"\.(Button|SplitButton|Hyperlink|MenuItem|CheckBox)$");
            if (press && (enter || space)) { string w = Click(f.Name) ?? (IsVague(f.Name) || f.Name == "" ? Dialog(f.Name, r.TextNear(f.Box.IsEmpty ? new Point(0, 0) : f.Center)) : null); if (w != null) return w; if (!dialog) return null; }
            if (dialog && !(space && !press)) { var m = Grave.Match(Native.Title(h) + " " + r.ReadText(Native.Frame(h))); if (m.Success) return "「" + m.Value + "」に関する確認画面で " + k + " を押します"; }
            if (enter && f != null && f.Kind.EndsWith(".Edit") && !f.Box.IsEmpty && !Reader.UrlBar(f.El))
            {   // 入力欄の Enter は、近くの確定ボタンを押すのと同じことがある
                var near = r.Look(400, false).FirstOrDefault(i => i.Kind == "button" && !i.Off && Click(i.Name) != null && Math.Abs(i.Center.X - f.Center.X) < 700 && Math.Abs(i.Center.Y - f.Center.Y) < 260);
                if (near != null) return "Enter を押します(近くの「" + near.Name + "」が実行される場合があります)";
            }
            return null;
        }
        public static string Dialog(string button, string text) { var m = Grave.Match(text ?? ""); return m.Success ? "「" + m.Value + "」に関する画面で「" + button + "」を押します" : null; }
        public static string Click(string name) { return name != null && Risky.IsMatch(name) ? "「" + name + "」を押します" : null; }
        public static string Text(string s, bool commits)
        {
            return TextIn(Hand.External(), s, commits);
        }
        public static string TextIn(IntPtr h, string s, bool commits)
        {
            string p = Native.ProcName(h), t = Native.Title(h);
            if (Terminals.Contains(p) || t == "ファイル名を指定して実行" || t == "Run") return "コマンド画面に入力します: " + Short(s);
            if (commits && (Chats.Contains(p) || ChatTitle.IsMatch(t))) return "「" + Short(t) + "」で Enter を押します(送信される場合があります)";
            return null;
        }
        public static string Key(string k)
        {
            k = k.ToLowerInvariant().Replace(" ", "");
            if (k.Contains("shift") && k.Contains("del")) return "完全に削除します(Shift+Delete)";
            if (k == "delete" || k == "del") { if (Native.ProcName(Hand.External()) == "explorer") return "選択中のファイルを削除します"; return null; }
            return k.EndsWith("enter") || k.EndsWith("return") ? Text("Enter", true) : null;
        }
        // 取り消せない操作の種類。始めの合意と、実際に押そうとした物を、この種類で突き合わせる
        public const string KindList = "送信・公開・購入・削除・アカウント・同意・確定・コマンド", KindListEn = "Send, Publish, Buy, Delete, Account, Consent, Confirm, Command";
        static readonly string[][] KindMap = {
            new[] { "送信", @"发送|回复|보내기|전송|답장|送信|送る|返信|\b(send|reply|submit)\b" }, new[] { "公開", @"发布|发表|게시|공개|발행|올리기|投稿|公開|ツイート|ポストする|\b(post|publish|tweet)\b" },
            new[] { "購入", @"购买|下单|支付|付款|结算|转账|预订|구매|주문|결제|송금|이체|예약 확정|購入|注文|支払|決済|振込|送金|申し込|申込|予約を確定|\b(buy|purchase|order|pay|checkout|transfer)\b" }, new[] { "削除", @"删除|清空|卸载|格式化|覆盖|放弃更改|삭제|지우기|초기화|포맷|제거|덮어쓰기|비우기|削除|消去|ごみ箱|初期化|フォーマット|アンインストール|上書き(?!保存)|破棄|\b(delete|remove|erase|discard|format|uninstall|overwrite)\b" },
            new[] { "アカウント", @"账号|账户|登录|注销|退出登录|同步|取消订阅|계정|로그인|로그아웃|탈퇴|해지|동기화|アカウント|退会|解約|サインアウト|ログアウト|サインイン|ログイン|同期|\b(account|unsubscribe|sign out|log out|sign in|log in|sync)\b" }, new[] { "同意", @"接受|允许|授权|批准|条款|隐私|启用|开启|동의|승인|허용|허가|약관|개인정보|켜기|同意|承認|許可|規約|プライバシー|有効にする|オンにする|\b(agree|accept|allow|approve|consent|terms|privacy|permission|turn on|enable)\b" },
            new[] { "確定", @"确认|확정|(?<!予約を)確定|\bconfirm\b" } };
        public static List<string> Kinds(string why)
        {
            if (Regex.IsMatch(why, "^(コマンド|command|命令|명령)", RegexOptions.IgnoreCase)) return new List<string> { "コマンド" }; if (why.StartsWith("Windows 全体に効くキー")) return new List<string>(); if (why.Contains("で Enter を押します(送信")) return new List<string> { "送信" };
            return KindMap.Where(k => Regex.IsMatch(why, k[1], RegexOptions.IgnoreCase)).Select(k => k[0]).ToList();
        }
        static string Short(string s) { s = s.Replace("\n", "⏎"); return s.Length > 70 ? s.Substring(0, 70) + "…" : s; }

        public static Func<IntPtr, bool> Shown;    // null 以外なら、許可されたアプリだけを見せる
        public static readonly HashSet<string> Private = new HashSet<string>();
        public static List<Rectangle> HiddenRects()
        {
            if (Private.Count == 0 && Shown == null) return new List<Rectangle>(); var show = Shown; return Parts(h => Private.Contains(Native.ProcName(h)) || (show != null && !show(h)));
        }
        // 操作中のアプリと関係ない窓。そこで起きた変化は「操作の結果」に数えない。出たばかりの窓は通知かもしれないので数える
        static readonly Dictionary<IntPtr, double> born = new Dictionary<IntPtr, double>();
        public static List<Rectangle> Quiet()
        {
            var fg = Hand.External(); if (fg == IntPtr.Zero) return new List<Rectangle>(); uint pid = Native.Pid(fg); double now = Eye.Now; bool first = born.Count == 0;
            return Parts(h => { double t; if (!born.TryGetValue(h, out t)) born[h] = t = first ? -1e9 : now; return Native.Pid(h) != pid && now - t > 15000; });
        }
        // 窓の並びが最後に変わった時刻。見ていない間のことは分からないので、変わったものとみなす
        static string order = ""; static double orderAt, orderSeen = -1e9; static readonly object orderGate = new object();
        public static double Steady() { lock (orderGate) return Eye.Now - orderSeen > 200 ? 0 : Eye.Now - orderAt; }
        static List<Rectangle> Parts(Func<IntPtr, bool> pick)
        {
            var l = new List<Rectangle>(); int n = 0; var sig = new global::System.Text.StringBuilder();
            using (var hid = new Region(Rectangle.Empty)) using (var top = new Region(Rectangle.Empty))
            {   // 手前の窓から順に、見せない窓の「見えている部分」だけを集める
                foreach (var h in Reader.Shell().Concat(Reader.Wins()))
                {
                    if (Native.IsIconic(h) || Hand.IsOwn(h) || (Native.GetWindowLong(h, -20) & 0x20) != 0) continue; var f = Native.Frame(h); if (f.Width < 2 || f.Height < 2) continue; sig.Append(h.ToInt64()).Append(f);
                    bool bad = pick(h);
                    if (bad) { using (var r = new Region(f)) { r.Exclude(top); hid.Union(r); n++; } } else { f.Inflate(-2, -2); top.Union(f); }
                }
                if (n > 0) using (var m = new global::System.Drawing.Drawing2D.Matrix()) foreach (var q in hid.GetRegionScans(m)) l.Add(Rectangle.Ceiling(q));
            }
            lock (orderGate) { string s = sig.ToString(); double now = Eye.Now; if (s != order || now - orderSeen > 200) { order = s; orderAt = now; } orderSeen = now; } return l;
        }
        public static bool PrivateFront() { return Private.Count > 0 && Private.Contains(Native.ProcName(Hand.External())); }
    }
}
