using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Kestrel
{
    public class Item
    {
        public int Id; public string Kind, Name, Value; public string State = "", Key, Near; public Rectangle Box; public bool Secret, Focus, Off, Folded; public AutomationElement El;
        public Point Center { get { return new Point(Box.X + Box.Width / 2, Box.Y + Box.Height / 2); } }
    }

    // 部品の一覧(UI Automation)と文字(OCR)を読む
    public class Reader
    {
        readonly Eye eye; readonly int ownPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        public List<Item> Items = new List<Item>();
        public double ItemsMs, OcrMs;
        long itemsSeq = -1; IntPtr itemsWin; Task<List<Item>> running; readonly object gate = new object();
        static readonly Dictionary<ControlType, string> Kinds = new Dictionary<ControlType, string> {
            {ControlType.Button,"button"},{ControlType.Edit,"edit"},{ControlType.Document,"doc"},{ControlType.MenuItem,"menu"},{ControlType.Hyperlink,"link"},
            {ControlType.CheckBox,"check"},{ControlType.RadioButton,"radio"},{ControlType.ComboBox,"combo"},{ControlType.ListItem,"item"},{ControlType.TabItem,"tab"},
            {ControlType.TreeItem,"tree"},{ControlType.SplitButton,"button"},{ControlType.Slider,"slider"},{ControlType.DataItem,"cell"},{ControlType.Spinner,"spin"} };
        // 絵を描く面。押す部品ではないが、どこまでが絵かを目で測らずに済むように渡す
        static readonly Condition Sheet = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Group), new OrCondition(new[] { "image", "canvas", "Canvas" }.Select(x => (Condition)new PropertyCondition(AutomationElement.AutomationIdProperty, x)).ToArray()));
        static string KindOf(ControlType t) { string k; return Kinds.TryGetValue(t, out k) ? k : "canvas"; }
        static string Titled(string kind, string name) { return kind != "canvas" ? name : name.Contains("キャンバス") ? "キャンバス" : "canvas"; }      // 名前が「キャンバスでの ブラシ ツールの使用」のように道具で変わるので、短くそろえる
        static readonly Condition Want = new AndCondition(
            new OrCondition(Kinds.Keys.Select(k => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, k)).Concat(new[] { Sheet }).ToArray()),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));

        public Func<IntPtr, bool> Allowed;      // null なら全部読む
        public Reader(Eye e) { eye = e; }

        public static List<IntPtr> Wins()
        {
            var l = new List<IntPtr>();
            Native.EnumWindows((h, p) => { if (Native.IsWindowVisible(h) && !Native.Cloaked(h)) l.Add(h); return true; }, IntPtr.Zero);
            return l;
        }
        // 共有・アプリの選択・スタートなど、EnumWindows に出てこない手前の窓
        public static List<IntPtr> Shell()
        {
            var l = new List<IntPtr>(); var known = new HashSet<IntPtr>(); Native.EnumWindows((h, p) => { known.Add(h); return true; }, IntPtr.Zero);
            IntPtr w = IntPtr.Zero; int n = 0; while ((w = Native.FindWindowEx(IntPtr.Zero, w, null, null)) != IntPtr.Zero && n++ < 5000)
                if (!known.Contains(w) && Native.IsWindowVisible(w) && !Native.Cloaked(w) && Native.ProcName(w) != "textinputhost") l.Add(w);      // 文字入力の窓は透明で画面全体を覆うので除く
            return l;
        }
        // 探すために開いて、もう閉じた小窓。消えきるまで少しかかるので、その間は読まない
        static readonly Dictionary<IntPtr, double> shut = new Dictionary<IntPtr, double>();
        public static void Shut(IntPtr h) { lock (shut) { foreach (var k in shut.Where(x => Eye.Now - x.Value > 1500).Select(x => x.Key).ToList()) shut.Remove(k); shut[h] = Eye.Now; } }
        public static bool Gone(IntPtr h) { double t; lock (shut) return shut.TryGetValue(h, out t) && Eye.Now - t < 1500; }
        IEnumerable<IntPtr> Targets(IntPtr fg)
        {
            uint pid = Native.Pid(fg); if (Allowed == null || Allowed(fg)) yield return fg;
            foreach (var h in Wins())
            {
                if (h == fg || Native.Pid(h) == ownPid || Gone(h) || (Allowed != null && !Allowed(h))) continue;
                string c = Native.Class(h); RECT r; Native.GetWindowRect(h, out r);
                if (r.R - r.L < 8 || r.B - r.T < 8) continue;
                if (c == "#32768" || c == "Shell_TrayWnd" || (Native.Pid(h) == pid && (Native.GetWindowLong(h, -20) & 0x80) != 0) || c.Contains("Popup")) yield return h;
            }
        }

        double itemsAt; readonly HashSet<IntPtr> awake = new HashSet<IntPtr>();
        // Chromium 系は最初に読まれてから部品一覧を作り始めるので、初回だけ出そろうのを待つ
        List<Item> ScanReady(IntPtr fg)
        {
            var l = Scan(fg); if (!Native.Class(fg).StartsWith("Chrome_WidgetWin") || awake.Contains(fg)) return l;
            // 開いたばかりのブラウザは、窓の一覧を読まれただけでは中身を知らせてこない。入力中の部品と、窓の中央にある部品を尋ねると作り始める
            if (!l.Any(i => i.Kind == "doc")) { Focused(); var f = Native.Frame(fg); if (f.Width > 80) At(new Point(f.X + f.Width / 2, f.Y + f.Height / 2)); }
            int n0 = l.Count; for (int i = 0; i < 4 || i < 14 && !l.Any(x => x.Kind == "doc"); i++) { Thread.Sleep(80); l = Scan(fg); if (l.Count > n0 + 2) { Thread.Sleep(60); l = Scan(fg); break; } }
            lock (awake) awake.Add(fg); return l;
        }
        public List<Item> ScanWindow(IntPtr h) { return Scan(h, true); }
        static readonly Regex SysMenu = new Regex(@"^(元のサイズに戻す|移動|サイズ変更|最小化|最大化|閉じる|restore|move|size|minimize|maximize|close)\s*(\([a-z]\))?(\s*alt\+f4)?$", RegexOptions.IgnoreCase);
        // 小窓1つ分の名前と場所だけを手早く読む。番号は付けない
        public static List<Item> Peek(IntPtr h)
        {
            var l = new List<Item>(); var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty }) cr.Add(p);
            try { using (cr.Activate()) foreach (AutomationElement e in AutomationElement.FromHandle(h).FindAll(TreeScope.Subtree, Want)) { var c = e.Cached; var b = BoxOf(c.BoundingRectangle); if (b.Width > 2 && b.Height > 2 && c.Name != "") l.Add(new Item { Kind = KindOf(c.ControlType), Name = Clean(c.Name, 60), Box = b, Off = !c.IsEnabled, El = e }); } } catch (Exception) { }
            return l.All(i => SysMenu.IsMatch(i.Name)) ? new List<Item>() : l;       // 出たばかりの小窓は、中身ができる前に窓そのものの操作だけを返すことがある
        }
        readonly Dictionary<string, int> known = new Dictionary<string, int>(); int nextId = 1; IntPtr knownWin;
        List<Item> Scan(IntPtr fg, bool only = false)
        {
            double t = Eye.Now; var res = new List<Item>(); var screen = new Rectangle(0, 0, eye.W, eye.H);
            var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
            foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsPasswordProperty, AutomationElement.IsEnabledProperty, AutomationElement.HasKeyboardFocusProperty, AutomationElement.AutomationIdProperty, AutomationElement.RuntimeIdProperty, ValuePattern.ValueProperty, TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty, ExpandCollapsePattern.ExpandCollapseStateProperty }) cr.Add(p);
            foreach (var h in only ? new List<IntPtr> { fg } : Targets(fg).ToList())
            {
                try
                {
                    AutomationElementCollection all;
                    using (cr.Activate()) all = AutomationElement.FromHandle(h).FindAll(TreeScope.Subtree, Want);
                    foreach (AutomationElement e in all)
                    {
                        var c = e.Cached; var r = c.BoundingRectangle; if (r.IsEmpty || r.Width < 3 || r.Height < 3) continue;
                        var b = new Rectangle((int)r.X - Eye.Org.X, (int)r.Y - Eye.Org.Y, (int)r.Width, (int)r.Height); if (!only) b.Intersect(screen); if (b.Width < 3 || b.Height < 3) continue;
                        string name = Clean(c.Name, 60), val = null;
                        if (!c.IsPassword) { var v = e.GetCachedPropertyValue(ValuePattern.ValueProperty, true) as string; if (v != null) val = Clean(v, 60); }
                        if (name == "" && c.ControlType != ControlType.Edit && c.ControlType != ControlType.Document && c.ControlType != ControlType.ComboBox) { name = Clean(c.AutomationId, 30); if (name == "") continue; }
                        object ts = e.GetCachedPropertyValue(TogglePattern.ToggleStateProperty, true), ss = e.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true); string state = "";
                        if (ts is ToggleState) state = (ToggleState)ts == ToggleState.On ? "オン" : (ToggleState)ts == ToggleState.Off ? "オフ" : "一部"; else if (ss is bool && (bool)ss) state = "選択中";
                        var rid = e.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) as int[];
                        res.Add(new Item { State = state, Key = rid == null ? null : string.Join(".", rid), Kind = KindOf(c.ControlType), Name = Titled(KindOf(c.ControlType), name), Value = val, Box = b, Secret = c.IsPassword, Focus = c.HasKeyboardFocus, Off = !c.IsEnabled, El = e, Folded = ExpandCollapseState.Collapsed.Equals(e.GetCachedPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty, true)) });
                        if (res.Count >= 400) break;
                    }
                }
                catch (Exception) { }   // 走査中に消えた窓
            }
            // 値を持たない選択欄は、枠の中で選ばれている項目を値とみなす
            foreach (var c in res.Where(i => i.Kind == "combo" && string.IsNullOrEmpty(i.Value))) { var on = res.FirstOrDefault(i => i.Kind == "item" && i.State == "選択中" && c.Box.Contains(i.Center)); if (on != null) c.Value = on.Name; }
            // 一覧の1項目が、同じ名前のボタンを丸ごと包んでいるだけなら、押せる方だけを残す
            foreach (var i in res.Where(i => i.Kind == "item" && !i.Focus).ToList()) { var b = res.FirstOrDefault(j => j != i && (j.Kind == "button" || j.Kind == "check" || j.Kind == "radio" || j.Kind == "link") && j.Name == i.Name && Math.Abs(j.Center.X - i.Center.X) < 5 && Math.Abs(j.Center.Y - i.Center.Y) < 5); if (b == null) continue; if (b.State == "") b.State = i.State; res.Remove(i); }
            Label(res, fg);
            // 同じ部品には同じ番号を付け続ける(差分だけを送っても番号が通じるように)
            lock (known)
            {
                if (knownWin != fg || nextId > 1500) { known.Clear(); nextId = 1; knownWin = fg; }
                var used = new HashSet<int>(); foreach (var i in res) { int id; if (i.Key == null || !known.TryGetValue(i.Key, out id) || !used.Add(id)) { id = nextId++; used.Add(id); if (i.Key != null) known[i.Key] = id; } i.Id = id; }
            }
            ItemsMs = Eye.Now - t; return res;
        }
        static readonly HashSet<string> Press = new HashSet<string> { "button", "link", "check", "radio", "edit", "combo", "menu" };
        public static List<Item> Twins(IEnumerable<Item> l, Item m) { string n = Norm(m.Name); return l.Where(i => !i.Off && i.Kind == m.Kind && Norm(i.Name) == n && (i == m || !i.Box.IntersectsWith(m.Box))).ToList(); }
        // 同じ名前のボタンが並ぶときは、同じ行にある文字を添えて見分けられるようにする
        void Label(List<Item> res, IntPtr fg)
        {
            var dup = res.Where(i => Press.Contains(i.Kind) && i.Name != "").GroupBy(i => i.Kind + Norm(i.Name)).Where(g => g.Count() > 1).SelectMany(g => g).Take(150).ToList(); if (dup.Count == 0) return;
            var txt = new List<KeyValuePair<Rectangle, string>>(); var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; cr.Add(AutomationElement.NameProperty); cr.Add(AutomationElement.BoundingRectangleProperty);
            try { using (cr.Activate()) foreach (AutomationElement e in AutomationElement.FromHandle(fg).FindAll(TreeScope.Subtree, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), new PropertyCondition(AutomationElement.IsOffscreenProperty, false)))) { var r = e.Cached.BoundingRectangle; string n = Clean(e.Cached.Name, 24); if (!r.IsEmpty && n != "") txt.Add(new KeyValuePair<Rectangle, string>(new Rectangle((int)r.X - Eye.Org.X, (int)r.Y - Eye.Org.Y, (int)r.Width, (int)r.Height), n)); if (txt.Count > 600) break; } } catch (Exception e) { Log.W("  行の文字: " + e.Message); }
            foreach (var i in dup)
            {
                int y = i.Center.Y; var row = txt.Where(t => t.Key.Top <= y && t.Key.Bottom >= y && !i.Box.Contains(t.Key.X + t.Key.Width / 2, t.Key.Y + t.Key.Height / 2)).ToList(); var left = row.Where(t => t.Key.X < i.Box.X).OrderByDescending(t => t.Key.X).Take(3).Reverse().ToList();
                string s = string.Join(" ", (left.Count > 0 ? left : row.OrderBy(t => t.Key.X).Take(2)).Select(t => t.Value).Distinct()); if (s != "") i.Near = Clean(s, 40);
            }
            // 行の文字まで同じなら、上へたどって最初に食い違う短い文字(まとまりの見出し)で見分ける
            foreach (var g in dup.GroupBy(i => i.Kind + Norm(i.Name) + "\n" + i.Near).Where(g => g.Count() > 1))
            {
                var up = g.Select(i => txt.Where(t => t.Key.Bottom <= i.Box.Top + 4 && t.Key.X < i.Box.Right && !t.Value.EndsWith("…") && !t.Value.Contains("。")).OrderByDescending(t => t.Key.Y).Select(t => t.Value).Take(12).ToList()).ToList(); int k = 0, n = up.Min(l => l.Count);
                while (k < n && up.Select(l => l[k]).Distinct().Count() < up.Count) k++; if (k == n) continue; int m = 0; foreach (var i in g) { string h = up[m++][k]; i.Near = i.Near == null || Norm(i.Near) == Norm(i.Name) ? h : Clean(h + " " + i.Near, 40); }
            }
        }
        static string Clean(string s, int n) { s = Regex.Replace(s ?? "", @"[\s\u200b-\u200f\ue000-\uf8ff]+", " ").Trim(); return s.Length > n ? s.Substring(0, n) + "…" : s; }

        // 画面が変わっていなければ前回分を使い回す。budget を超えたら待たずに返す
        public List<Item> Look(int budget, bool renumber)
        {
            var fg = Hand.External(); long seq = eye.SeqAll; Task<List<Item>> t;
            lock (gate)
            {
                double age = Eye.Now - itemsAt; if (seq == itemsSeq && fg == itemsWin && running == null && (age < 40 || (age < 1500 && itemsAt - eye.LastChange > 120))) return Items;      // 画面の変化に部品の更新が遅れることがあるので、変化の直後に読んだ一覧は長く使わない
                if (running == null || running.IsCompleted) { itemsSeq = seq; itemsWin = fg; itemsAt = Eye.Now; running = Task.Run(() => ScanReady(fg)); }
                t = running;
            }
            if (!t.Wait(budget)) { Late = true; return renumber ? new List<Item>() : Items; } Late = false;
            lock (gate) { if (running == t) running = null; if (t.Result != null) Items = t.Result; }
            if (seq != itemsSeq || fg != itemsWin) lock (gate) itemsSeq = -1;
            return t.Result;
        }
        public bool Late;       // 直前の読み取りが間に合わず、前の一覧を返したか
        public void Drop() { lock (gate) itemsSeq = -1; }
        static readonly HashSet<string> Inputs = new HashSet<string> { "edit", "combo", "slider", "spin", "check", "radio" };
        // 欄の呼び名に余分な言葉が付いている場合(「水平方向」と「水平」)。欄が1つに決まるときだけ
        public static Item Field(List<Item> l, string want) { string n = Norm(want); return Lone(l.Where(i => !i.Off && Inputs.Contains(i.Kind) && Norm(i.Name).Length > 1 && n.StartsWith(Norm(i.Name))).ToList()); }
        // 1つに決まればそれ。同じ名前の数字の枠(spin)が並ぶときは、文字を入れる方
        static Item Lone(List<Item> m) { if (m.Count > 1 && m.All(i => Norm(i.Name) == Norm(m[0].Name)) && m.All(i => i.Kind == "edit" || i.Kind == "spin")) m = m.Where(i => i.Kind == "edit").ToList(); return m.Count == 1 ? m[0] : null; }
        // 見出しの文字のすぐ右、なければすぐ下にある欄
        public static Item Beside(List<Item> l, Rectangle t)
        {
            var f = l.Where(i => !i.Off && Inputs.Contains(i.Kind)).ToList(); return f.Where(i => i.Center.Y > t.Top - 6 && i.Center.Y < t.Bottom + 6 && i.Box.X >= t.Right - 8 && i.Box.X < t.Right + 400).OrderBy(i => i.Box.X).FirstOrDefault()
                ?? f.Where(i => i.Box.Top >= t.Bottom - 4 && i.Box.Top < t.Bottom + 50 && i.Box.X < t.Right && i.Box.Right > t.X).OrderBy(i => i.Box.Top).FirstOrDefault();
        }
        public string Describe(IEnumerable<Item> items, Func<Item, string> inner = null)
        {
            var sb = new StringBuilder(); double k = 1 / eye.Scale;
            foreach (var i in items.Take(140))
            {
                sb.Append('[').Append(i.Id).Append("] ").Append(i.Kind).Append(" \"").Append(i.Name).Append('"');
                if (!string.IsNullOrEmpty(i.Value) && i.Value != i.Name) sb.Append("=\"").Append(i.Value).Append('"');
                if (i.Near != null) sb.Append(" 〔").Append(i.Near).Append('〕');
                sb.Append(" @").Append((int)(i.Center.X * k)).Append(',').Append((int)(i.Center.Y * k));
                if (i.Kind == "canvas") sb.Append(" 範囲[").Append((int)(i.Box.X * k)).Append(',').Append((int)(i.Box.Y * k)).Append(',').Append((int)(i.Box.Width * k)).Append(',').Append((int)(i.Box.Height * k)).Append(']');
                if (i.State != "") sb.Append(' ').Append(i.State); if (i.Focus) sb.Append(" *"); if (i.Off) sb.Append(" 無効"); if (i.Secret) sb.Append(" 秘密"); string more = inner == null ? null : inner(i); if (more != null) sb.Append(" 開くと{").Append(more).Append('}'); sb.Append('\n');
            }
            return sb.ToString();
        }

        public static string Norm(string s) { return Regex.Replace((s ?? "").Normalize(NormalizationForm.FormKC), @"[\s,]+|…$", "").ToLowerInvariant(); }
        // 「登録ボタン」「氏名の欄」のような呼び方から、部品名だけを取り出す
        static string Bare(string s) { return Regex.Replace(s, @"(の)?(ボタン|入力欄|選択欄|検索欄|欄|リンク|タブ|メニュー|チェックボックス|アイコン)$", ""); }
        public static bool Alike(string name, string want) { return Same(name, want) || Core(want).Length > 2 && Core(name) == Core(want); }
        public static bool Same(string a, string b) { a = Norm(a); b = Norm(b); return b != "" && a.Contains(b); }
        public static Item Match(List<Item> l, string want) { var m = Match1(l, want); string b = Bare(want); return (m != null || b == want || b == "" ? m : Match1(l, b)) ?? Sign(l, want) ?? Row(l, want) ?? Word(l, want); }
        // 同じ物を指す別の呼び名。アプリの翻訳で揺れる物だけ。名前がぴったり一致する部品が1つに決まるときに限る
        static readonly string[] Words = { "長方形|四角形|矩形|四角|rectangle", "楕円|楕円形|円|丸|oval|ellipse", "直線|線|ライン|line", "元に戻す|取り消し|undo", "やり直し|やり直す|redo", "サイズ変更|リサイズ|サイズの変更|resize", "保存|保存する|上書き保存|save", "コピー|複写|copy", "貼り付け|ペースト|paste", "切り取り|カット|cut", "塗りつぶし|塗りつぶす|バケツ|fill",
            "消しゴム|eraser", "鉛筆|ペン|pencil", "設定|オプション|環境設定|preferences|settings|options", "拡大|ズームイン|zoomin", "縮小|ズームアウト|zoomout", "左右反転|水平方向に反転|水平反転|fliphorizontal|fliphorizontally", "上下反転|垂直方向に反転|垂直反転|flipvertical|flipvertically", "新規|新規作成|新しい|new", "開く|open", "印刷|プリント|print", "検索|探す|search|find",
            "幅|横幅|横|水平|水平方向|width|horizontal", "高さ|縦幅|縦|垂直|垂直方向|height|vertical", "≡|☰|ハンバーガー|ハンバーガーメニュー|ナビゲーション|ナビゲーションメニュー|ナビゲーションを開く|hamburger|hamburgermenu|navigation|opennavigation", "16進数|hex|hexadecimal", "10進数|dec|decimal", "8進数|oct|octal", "2進数|bin|binary" };
        static Item Word(List<Item> l, string want) { string n = Norm(want); var g = Words.Select(x => x.Split('|')).FirstOrDefault(x => x.Contains(n)); if (g == null) return null; var r = Lone(l.Where(i => !i.Off && i.Kind != "doc" && i.Kind != "canvas" && g.Any(x => { string y = Norm(i.Name); return y == x || x.EndsWith("進数") && y.StartsWith(x) && Regex.IsMatch(y.Substring(x.Length), "^[0-9a-f]+$"); })).ToList()); if (r != null) Log.W("  別の呼び名: " + want + " → " + r.Name); return r; }       // 「10進数 48,879」のように、名前に今の値が続く物もある
        // 開閉ボタンの名前がどれも「その他の設定を表示する」のとき、行の見出しで指せるようにする。押しても開くだけの物に限る
        static Item Row(List<Item> l, string want) { string n = Norm(want); if (n.Length < 3) return null; var m = l.Where(i => !i.Off && i.Folded && i.Near != null && (Norm(i.Near).Contains(n) || i.Near.EndsWith("…") && n.StartsWith(Norm(i.Near)))).ToList(); return m.Count == 1 ? m[0] : null; }
        // 画面には記号で出ているのに、部品の名前は読み上げ用の言葉になっている物
        static readonly string[] Signs = { "×|*|✕|乗算|掛ける|multiplyby|multiply", "÷|/|除算|割る|divideby|divide", "+|加算|足す|plus|add", "-|−|減算|引く|minus|subtract", "=|等号|イコール|equals", "%|パーセント|percent", "√|平方根|squareroot", ".|小数点|decimalseparator", "c|ac|クリア|clear", "ce|入力のクリア|クリアエントリ|clearentry", "⌫|バックスペース|backspace" };
        static Item Sign(List<Item> l, string want) { string n = Norm(want); var g = Signs.Select(x => x.Split('|')).FirstOrDefault(x => x.Contains(n)); return g == null ? null : l.FirstOrDefault(i => !i.Off && i.Kind == "button" && g.Contains(Norm(i.Name))); }
        // 「左右に反転」と「左右反転」のように、助詞だけが違う物。ちょうど1つに決まるときだけ
        static string Core(string s) { return Regex.Replace(Norm(s), "[にをのでとへはが・、]", ""); }
        public static Item Loose(List<Item> l, string want) { string n = Core(want); if (n.Length < 3) return null; var m = l.Where(i => !i.Off && Core(i.Name) == n).ToList(); if (m.Count == 0 && n.Length > 3) m = l.Where(i => !i.Off && Core(i.Name).StartsWith(n)).ToList(); if (m.Count > 1 && m.All(i => i.Name == m[0].Name && i.Box.IntersectsWith(m[0].Box))) return m.OrderBy(i => (long)i.Box.Width * i.Box.Height).First(); return m.Count == 1 ? m[0] : null; }
        static Item Match1(List<Item> l, string want)
        {
            string n = Norm(want); if (n == "") return null;
            var on = l.Where(i => !i.Off).ToList();
            // 「切手の補充」のような、行の文字と名前を組み合わせた呼び方
            var by = on.Where(i => i.Near != null && Norm(i.Name) != "" && n != Norm(i.Name) && n.Contains(Norm(i.Name))).Where(i => { string rest = n.Replace(Norm(i.Name), ""); return i.Near.Split(' ').Any(w => { string q = Norm(w); return q.Length > 0 && (rest.Contains(q) && q.Length > 1 || Regex.Replace(rest, "[の〔〕\"]", "") == q); }); }).ToList(); if (by.Count == 1) return by[0];
            return on.FirstOrDefault(i => Norm(i.Name) == n)
                ?? on.Where(i => Norm(i.Name).StartsWith(n)).OrderBy(i => i.Name.Length).FirstOrDefault()
                ?? on.Where(i => n.Length >= 2 && Norm(i.Name).Contains(n)).OrderBy(i => i.Name.Length).FirstOrDefault();
        }

        // 押した選択ボタンやチェック欄が、本当に切り替わったかを見る。状態を持たない部品は null
        public static object Picked(AutomationElement e)
        {
            object p; try { var c = e.Current.ControlType; if (c == ControlType.RadioButton && e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) return ((SelectionItemPattern)p).Current.IsSelected; if (c == ControlType.CheckBox && e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) return ((TogglePattern)p).Current.ToggleState; } catch { } return null;
        }
        // 入り切りのある部品が、いま入っているか。状態を持たない部品は null
        public static bool? Lit(AutomationElement e)
        {
            object p; try { if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) return ((TogglePattern)p).Current.ToggleState == ToggleState.On; if (e.Current.ControlType == ControlType.RadioButton && e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) return ((SelectionItemPattern)p).Current.IsSelected; } catch { } return null;
        }
        // つまみは引っ張らずに値を直接入れる
        public static bool Slide(AutomationElement e, string want)
        {
            object p; double v; if (e.Current.ControlType != ControlType.Slider && e.Current.ControlType != ControlType.Spinner) return false; if (!double.TryParse(want.Trim().TrimEnd('%'), out v) || !e.TryGetCurrentPattern(RangeValuePattern.Pattern, out p)) return false;
            var r = (RangeValuePattern)p; if (r.Current.IsReadOnly || v < r.Current.Minimum || v > r.Current.Maximum) return false; try { r.SetValue(v); } catch { return false; } double t = Eye.Now; while (Eye.Now - t < 250) { if (Math.Abs(r.Current.Value - v) < 0.51) return true; Thread.Sleep(8); } return false;
        }
        // 選択欄は開かずに項目を選ぶ。選択欄でなければ false
        public static bool Choose(AutomationElement e, string want)
        {
            object p, v;
            if (e.Current.ControlType != ControlType.ComboBox) return false;
            if (e.TryGetCurrentPattern(ValuePattern.Pattern, out v) && !((ValuePattern)v).Current.IsReadOnly && e.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)) != null) return false;
            var ec = e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p) ? (ExpandCollapsePattern)p : null; if (ec != null) try { ec.Expand(); } catch { }
            string n = Norm(want); AutomationElement hit = null;
            for (int i = 0; i < 25 && hit == null; i++)
            {
                var all = e.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)).Cast<AutomationElement>().ToList();
                hit = all.FirstOrDefault(x => Norm(x.Current.Name) == n) ?? all.FirstOrDefault(x => Norm(x.Current.Name).Contains(n)); if (hit == null) { if (all.Count > 0) break; Thread.Sleep(20); }
            }
            if (hit != null) ((SelectionItemPattern)hit.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            if (ec != null) try { ec.Collapse(); } catch { }
            if (hit == null) throw new OpError("選択欄に項目がない: " + want); return true;
        }
        public static string ValueOf(AutomationElement e) { object v; try { return e != null && e.TryGetCurrentPattern(ValuePattern.Pattern, out v) ? ((ValuePattern)v).Current.Value ?? "" : null; } catch { return null; } }
        // 送った文字が欄に届くまで待つ。値を読めない欄は null、届けば ""、届かなければ今の値を返す
        // 長い文の欄は、見えている行の値しか返さないことがある。was(入れる前の値)と違い、入れた文の一部になっていれば届いたとみなす
        public static bool Part(string v, string want) { v = Norm(v); want = Norm(want); return v.Length >= 100 && v.Length < want.Length && want.Contains(v); }
        // ブラウザのアドレス欄は、ページの移動で勝手に変わる
        public static bool UrlBar(AutomationElement e) { try { return e != null && (e.Current.ClassName == "OmniboxViewViews" || e.Current.AutomationId == "urlbar-input"); } catch { return false; } }
        public static string Arrived(AutomationElement e, string s, bool whole, double ms, string was = null)
        {
            double t = Eye.Now; string want = Norm(s), v; if (want == "") return null;
            while (true) { v = ValueOf(e); if (v == null) return null; string n = Norm(v); if (whole ? n == want || was != null && n != Norm(was) && Part(v, s) : n.Contains(want)) return ""; if (Eye.Now - t > ms) return v == "" ? "(空)" : v; Thread.Sleep(8); }
        }
        public static bool HasFocus(AutomationElement e, int ms)
        {
            double t = Eye.Now; do { try { if (e.Current.HasKeyboardFocus) return true; } catch { return false; } Thread.Sleep(8); } while (Eye.Now - t < ms); return false;
        }

        OcrEngine ocr;
        public Rectangle? FindText(string want, byte[] px) { return FindText(want, px, new Rectangle(0, 0, eye.W, eye.H)); }
        public Rectangle? FindText(string want, byte[] px, Rectangle area)
        {
            area.Intersect(new Rectangle(0, 0, eye.W, eye.H)); if (area.Width < 40 || area.Height < 20) return null;
            if (area.Width != eye.W || area.Height != eye.H)
            {
                var c = new byte[area.Width * area.Height * 4]; for (int y = 0; y < area.Height; y++) Buffer.BlockCopy(px, ((area.Y + y) * eye.W + area.X) * 4, c, y * area.Width * 4, area.Width * 4); px = c;
            }
            string n = Norm(want).Replace('×', 'x'); if (n == "") return null; double t = Eye.Now;      // 絵の「×」は x と読まれる
            try
            {
                if (ocr == null) ocr = OcrEngine.TryCreateFromUserProfileLanguages(); if (ocr == null) return null;
                OcrResult r;
                var dw = new global::Windows.Storage.Streams.DataWriter(); dw.WriteBytes(px);
                using (var sb = SoftwareBitmap.CreateCopyFromBuffer(dw.DetachBuffer(), BitmapPixelFormat.Bgra8, area.Width, area.Height, BitmapAlphaMode.Ignore))
                {
                    var op = ocr.RecognizeAsync(sb);
                    while (op.Status == global::Windows.Foundation.AsyncStatus.Started) Thread.Sleep(2);
                    r = op.GetResults();
                }
                OcrMs = Eye.Now - t;
                lastText = string.Join("", r.Lines.Select(l => Regex.Replace(l.Text, @"\s+", "")));
                Rectangle? best = null; int bl = int.MaxValue;
                foreach (var line in r.Lines)
                {
                    var text = new StringBuilder(); var own = new List<OcrWord>();
                    foreach (var w in line.Words) foreach (char c in Norm(w.Text).Replace('×', 'x')) { text.Append(c); own.Add(w); }
                    int at = text.ToString().IndexOf(n, StringComparison.Ordinal); if (at < 0 || text.Length >= bl) continue;
                    var box = own.Skip(at).Take(n.Length).Select(w => new Rectangle(area.X + (int)w.BoundingRect.X, area.Y + (int)w.BoundingRect.Y, (int)w.BoundingRect.Width + 1, (int)w.BoundingRect.Height + 1)).Aggregate(Rectangle.Union);
                    best = box; bl = text.Length;
                }
                return best;
            }
            catch (Exception e) { Log.W("OCR: " + e.Message); return null; }
        }
        // ボタンの周りに書いてある文章
        public string TextNear(Point p)
        {
            var a = Rectangle.Intersect(new Rectangle(p.X - 420, p.Y - 420, 840, 500), new Rectangle(0, 0, eye.W, eye.H)); lastText = ""; FindText("\u25a0\u25a0", eye.Snapshot(), a); return lastText;
        }
        string lastText = "";
        // 範囲に重なる文字部品をそのまま読む(文字認識の読み違いがない)
        // その向きにまだ回せる、いちばん広い欄
        public Rectangle? Pane(IntPtr win, string dir)
        {
            bool side = dir == "left" || dir == "right", back = dir == "up" || dir == "left"; Rectangle? best = null;
            var t = Task.Run(() =>
            {
                try
                {
                    foreach (AutomationElement e in AutomationElement.FromHandle(win).FindAll(TreeScope.Subtree, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true)))
                    {
                        object p; if (!e.TryGetCurrentPattern(ScrollPattern.Pattern, out p)) continue; var c = ((ScrollPattern)p).Current; double at = side ? c.HorizontalScrollPercent : c.VerticalScrollPercent; if (!(side ? c.HorizontallyScrollable : c.VerticallyScrollable) || (back ? at <= 0.5 : at >= 99.5)) continue;
                        var r = e.Current.BoundingRectangle; if (r.IsEmpty) continue; var b = Rectangle.Intersect(BoxOf(r), new Rectangle(0, 0, eye.W, eye.H)); if (b.Width < 40 || b.Height < 40) continue; if (best == null || b.Width * b.Height > best.Value.Width * best.Value.Height) best = b;
                    }
                }
                catch (Exception e) { Log.W("  回せる欄: " + e.Message); }
            });
            return t.Wait(800) ? best : null;
        }
        // 画面の外にあるが、送れば見える物。名前がぴったり同じ物だけを返す
        public List<Item> Far(IntPtr fg, string want, int ms)
        {
            string n = Norm(want); if (n.Length < 2 || Allowed != null && !Allowed(fg)) return new List<Item>(); double t0 = Eye.Now;
            var t = Task.Run(() =>
            {
                var l = new List<Item>(); var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; foreach (var p in new[] { AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty, AutomationElement.IsEnabledProperty, AutomationElement.IsPasswordProperty, AutomationElement.RuntimeIdProperty }) cr.Add(p);
                // 大きなページでは部品が何千もある。名前で絞ってから受け取る。一覧で「…」と省いた長い名前だけは、全部を見る
                var which = want.EndsWith("…") ? Hidden : new AndCondition(new PropertyCondition(AutomationElement.NameProperty, want.Trim(), PropertyConditionFlags.IgnoreCase), Hidden);
                try
                {
                    using (cr.Activate()) foreach (AutomationElement e in AutomationElement.FromHandle(fg).FindAll(TreeScope.Subtree, which))
                    {
                        var c = e.Cached; var b = BoxOf(c.BoundingRectangle); if (!c.IsEnabled || c.IsPassword || b.Width < 3 || b.Height < 3 || Norm(c.Name) != n && Norm(Clean(c.Name, 60)) != n) continue;
                        var id = e.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) as int[]; l.Add(new Item { Kind = c.ControlType == ControlType.Text ? "text" : KindOf(c.ControlType), Name = Clean(c.Name, 60), Box = b, El = e, Key = id == null ? null : string.Join(".", id) });
                    }
                }
                catch (Exception e) { Log.W("  画面の外: " + e.Message); }
                return l;
            });
            var res = t.Wait(ms) ? t.Result : new List<Item>(); if (res.Count > 0 || Eye.Now - t0 > 150) Log.W(string.Format("  画面の外を探す {0:0}ms {1}個", Eye.Now - t0, res.Count)); return res;
        }
        static readonly Condition Hidden = new AndCondition(new PropertyCondition(AutomationElement.IsOffscreenProperty, true), new OrCondition(Kinds.Keys.Concat(new[] { ControlType.Text }).Select(k => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, k)).ToArray()));
        // 範囲の中の文章と、その場所
        public List<KeyValuePair<string, Rectangle>> Lines(IntPtr fg, Rectangle a)
        {
            var t = Task.Run(() =>
            {
                var l = new List<KeyValuePair<string, Rectangle>>(); var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; cr.Add(AutomationElement.NameProperty); cr.Add(AutomationElement.BoundingRectangleProperty);
                try { using (cr.Activate()) foreach (AutomationElement e in AutomationElement.FromHandle(fg).FindAll(TreeScope.Subtree, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))))
                { var r = e.Cached.BoundingRectangle; if (r.IsEmpty) continue; var b = new Rectangle((int)r.X - Eye.Org.X, (int)r.Y - Eye.Org.Y, (int)r.Width, (int)r.Height); if (a.IntersectsWith(b)) l.Add(new KeyValuePair<string, Rectangle>(e.Cached.Name, b)); if (l.Count > 400) break; } } catch (Exception e) { Log.W("  部品の文字: " + e.Message); }
                return l;
            });
            return t.Wait(600) ? t.Result : new List<KeyValuePair<string, Rectangle>>();
        }
        public string Texts(IntPtr fg, Rectangle a)
        {
            try
            {
                var t = Task.Run(() =>
                {
                    var sb = new StringBuilder(); var cr = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full }; cr.Add(AutomationElement.NameProperty); cr.Add(AutomationElement.BoundingRectangleProperty);
                    using (cr.Activate()) foreach (AutomationElement e in AutomationElement.FromHandle(fg).FindAll(TreeScope.Subtree, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text), new PropertyCondition(AutomationElement.IsOffscreenProperty, false))))
                    { var r = e.Cached.BoundingRectangle; if (r.IsEmpty) continue; if (a.IntersectsWith(new Rectangle((int)r.X - Eye.Org.X, (int)r.Y - Eye.Org.Y, (int)r.Width, (int)r.Height))) sb.Append(e.Cached.Name).Append(' '); if (sb.Length > 3000) break; }
                    return sb.ToString();
                });
                if (t.Wait(300)) return t.Result; Log.W("  部品の文字: 時間切れ"); return "";
            }
            catch (Exception e) { Log.W("  部品の文字: " + (e.InnerException ?? e).Message); return ""; }
        }
        public string ReadText(Rectangle a) { lastText = ""; FindText("\u25a0\u25a0", eye.Snapshot(), a); return lastText; }
        // 押そうとする場所に、手前の別の物が重なっていないか。重なっていればその名前を返す
        public string Covered(AutomationElement want, Point p)
        {
            try
            {
                var t = Task.Run(() =>
                {
                    var hit = AutomationElement.FromPoint(new System.Windows.Point(p.X + Eye.Org.X, p.Y + Eye.Org.Y)); var e = hit;
                    for (int i = 0; i < 7 && e != null; i++) { if (Automation.Compare(e, want)) return null; e = TreeWalker.RawViewWalker.GetParent(e); }
                    // 大まかな入れ物が当たることがある。それが相手を含む入れ物なら、重なってはいない
                    if (hit.Current.ControlType == ControlType.Group || hit.Current.ControlType == ControlType.Pane) { e = want; for (int i = 0; i < 40 && e != null; i++) { e = TreeWalker.RawViewWalker.GetParent(e); if (e != null && Automation.Compare(e, hit)) return null; } }
                    Log.W("  重なり: 当たり=" + hit.Current.ControlType.ProgrammaticName + " 「" + Clean(hit.Current.Name, 30) + "」 " + hit.Current.BoundingRectangle); var c = hit.Current; string n = Clean(c.Name, 40); return n == "" || c.ControlType == ControlType.Document ? "手前の画面" : n;
                });
                return t.Wait(200) ? t.Result : null;
            }
            catch { return null; }
        }
        // 枠からはみ出す長い欄は、真ん中が枠の外になる。見えていて押せる所を探す
        public Point Reach(AutomationElement e, Rectangle b, Point p)
        {
            var f = Native.Frame(Hand.External()); if (b.Height < 200 || f.IsEmpty) return p; b.Intersect(f); if (b.IsEmpty) return p;
            foreach (var y in new[] { p.Y, b.Y + b.Height / 4, b.Y + b.Height / 8, b.Y + 16, b.Bottom - b.Height / 4, b.Bottom - 16 }) { var q = new Point(p.X, y); if (b.Contains(q) && Covered(e, q) == null) return q; } return p;
        }
        public Item At(Point p)
        {
            try
            {
                var t = Task.Run(() => {
                    var e = AutomationElement.FromPoint(new System.Windows.Point(p.X + Eye.Org.X, p.Y + Eye.Org.Y)); var c = e.Current;
                    return new Item { Name = Clean(c.Name, 80), Kind = c.ControlType.ProgrammaticName, Secret = c.IsPassword, El = e }; });
                return t.Wait(250) ? t.Result : null;
            }
            catch { return null; }
        }
        public static Rectangle BoxOf(System.Windows.Rect r) { return r.IsEmpty || double.IsInfinity(r.X) ? Rectangle.Empty : new Rectangle((int)r.X - Eye.Org.X, (int)r.Y - Eye.Org.Y, (int)r.Width, (int)r.Height); }
        // いま入力を受け取る物に、文字を入れられるか。見出しやボタン、書き換えられないページそのものなら false
        public bool Writable()
        {
            var f = Focused(); if (f == null || f.El == null) return true; string k = f.Kind.Substring(f.Kind.LastIndexOf('.') + 1); if (k == "Edit" || k == "ComboBox" || k == "Spinner") return true; if (k == "Button" || k == "Hyperlink" || k == "Text" || k == "Image" || k == "TabItem") return false; if (k != "Document") return true;
            try { var t = Task.Run(() => { object p; return !f.El.TryGetCurrentPattern(ValuePattern.Pattern, out p) || !((ValuePattern)p).Current.IsReadOnly; }); return !t.Wait(250) || t.Result; } catch { return true; }
        }
        public Item Focused()
        {
            try
            {
                var t = Task.Run(() => { var e = AutomationElement.FocusedElement; var c = e.Current; return new Item { Name = Clean(c.Name, 80), Kind = c.ControlType.ProgrammaticName, Secret = c.IsPassword, El = e, Box = BoxOf(c.BoundingRectangle) }; });
                return t.Wait(250) ? t.Result : null;
            }
            catch { return null; }
        }
    }
}
