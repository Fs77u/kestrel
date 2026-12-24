using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Automation;

namespace Kestrel
{
    // 前に出さずに窓を見て操作する。利用者は別の作業を続けられる
    public class Back
    {
        readonly Ops o; public Back(Ops x) { o = x; } IntPtr win; List<Item> items = new List<Item>(); double k = 1;
        public static string List(Ops o)
        {
            var sb = new StringBuilder(); foreach (var h in Reader.Wins()) if (!Hand.IsOwn(h) && Native.Title(h) != "" && Native.Title(h) != "Program Manager") { var f = Native.Frame(h); sb.Append(h.ToInt64()).Append(' ').Append(Ops.AppName(h)); if (o.Shown(h)) sb.Append(" 「").Append(Native.Title(h)).Append("」 ").Append(f.Width).Append('x').Append(f.Height).Append(Native.IsIconic(h) ? " 最小化" : ""); else sb.Append(" (まだ使っていない)"); sb.Append('\n'); } return sb.ToString();
        }
        public IntPtr Pick(string w)
        {
            long id; IntPtr h = IntPtr.Zero; if (long.TryParse(w, out id) && Native.IsWindow((IntPtr)id)) h = (IntPtr)id;
            else { string n = w.ToLowerInvariant(); h = Reader.Wins().FirstOrDefault(x => !Hand.IsOwn(x) && Native.Title(x) != "" && (Native.Title(x).ToLowerInvariant().Contains(n) || Ops.AppName(x).ToLowerInvariant().Contains(n))); }
            if (h == IntPtr.Zero) throw new OpError("窓がない: " + w); o.Gate(h); if (h != win) { win = h; items.Clear(); } return h;
        }
        public View Look(IntPtr h)
        {
            var v = new View(); if (Native.IsIconic(h)) throw new OpError("最小化中は見えない。focus で前に出す"); RECT r; Native.GetWindowRect(h, out r); int W = r.R - r.L, H = r.B - r.T; k = Math.Max(1, W / 1280.0);
            using (var b = new Bitmap(W, H, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(b)) { var dc = g.GetHdc(); bool ok; try { ok = Native.PrintWindow(h, dc, 2); } finally { g.ReleaseHdc(dc); } if (!ok) throw new OpError("この窓は背面では写せない"); }
                using (var s = new Bitmap(b, (int)(W / k), (int)(H / k))) using (var ms = new MemoryStream()) { var en = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg"); var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 80L); s.Save(ms, en, ep); v.Images.Add(new Shot { Label = "窓", Jpg = ms.ToArray() }); }
            }
            items = o.Reader.ScanWindow(h); var sb = new StringBuilder("背面の窓: " + Native.Title(h) + "\n部品([番号] 種類 \"名前\"=\"値\" @窓の中のx,y):\n");
            foreach (var i in items.Take(140)) { sb.Append(i.Id).Append(' ').Append(i.Kind).Append(" \"").Append(i.Name).Append('"'); if (!string.IsNullOrEmpty(i.Value) && i.Value != i.Name) sb.Append("=\"").Append(i.Value).Append('"'); sb.Append(' ').Append((int)((i.Center.X + Eye.Org.X - r.L) / k)).Append(',').Append((int)((i.Center.Y + Eye.Org.Y - r.T) / k)); if (i.State != "") sb.Append(' ').Append(i.State); if (i.Off) sb.Append(" 無効"); if (i.Secret) sb.Append(" 秘密"); sb.Append('\n'); }
            v.Text = sb.ToString(); return v;
        }
        Item Find(object t)
        {
            if (items.Count == 0) items = o.Reader.ScanWindow(win); if (Ops.Num(t)) { var i = items.FirstOrDefault(x => x.Id == Ops.I(t)); if (i == null) throw new OpError("その番号の部品はない"); return i; }
            var a = Ops.Arr(t); if (a != null && a.Length >= 2) { RECT r; Native.GetWindowRect(win, out r); var p = new Point((int)(Convert.ToDouble(a[0]) * k) + r.L - Eye.Org.X, (int)(Convert.ToDouble(a[1]) * k) + r.T - Eye.Org.Y); var i = items.Where(x => x.Box.Contains(p)).OrderBy(x => x.Box.Width * x.Box.Height).FirstOrDefault(); if (i == null) throw new OpError("その位置に部品がない。背面では部品だけ押せる"); return i; }
            string s = t as string; for (int n = 0; n < 8; n++) { var m = Reader.Match(items, s ?? ""); if (m != null) return m; Thread.Sleep(120); items = o.Reader.ScanWindow(win); } throw new OpError("見つからない: " + s);
        }
        static T Pat<T>(AutomationElement e, AutomationPattern p) where T : BasePattern { object v; return e.TryGetCurrentPattern(p, out v) ? v as T : null; }
        void Safe(Item i) { string why = Guard.Click(i.Name); if (why == null && Guard.IsVague(i.Name)) why = Guard.Dialog(i.Name, Native.Title(win) + " " + Texts()); if (why != null) o.Check(why); }
        string Texts() { try { return string.Join(" ", AutomationElement.FromHandle(win).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)).Cast<AutomationElement>().Take(60).Select(e => e.Current.Name)); } catch { return ""; } }

        public string Do(string n, object[] a)
        {
            Func<int, object> A = i => a.Length > i ? a[i] : null; Func<int, string> S = i => A(i) == null ? "" : Convert.ToString(A(i)); const string Need = "。この操作は背面ではできない。window を付けずに前面で行う"; o.Gate(win);
            switch (n)
            {
                case "click":
                    {
                        if (S(2) != "" && S(2) != "left") throw new OpError("左クリックだけ" + Need); var i = Find(A(1)); if (i.Off) throw new OpError("無効な部品: " + i.Name); Safe(i); var e = i.El;
                        var tg = Pat<TogglePattern>(e, TogglePattern.Pattern); if (tg != null) { tg.Toggle(); return "切り替えた: " + i.Name; } var iv = Pat<InvokePattern>(e, InvokePattern.Pattern); if (iv != null) { var ac = System.Threading.Tasks.Task.Run(() => { try { iv.Invoke(); } catch { } }); ac.Wait(1500); return "押した: " + i.Name; }
                        var se = Pat<SelectionItemPattern>(e, SelectionItemPattern.Pattern); if (se != null) { se.Select(); return "選んだ: " + i.Name; } var ex = Pat<ExpandCollapsePattern>(e, ExpandCollapsePattern.Pattern); if (ex != null) { if (ex.Current.ExpandCollapseState == ExpandCollapseState.Collapsed) ex.Expand(); else ex.Collapse(); return "開閉した: " + i.Name; } throw new OpError("押し方がない: " + i.Name + Need);
                    }
                case "fill":
                case "type":
                    {
                        Item i = n == "fill" ? Find(A(1)) : items.FirstOrDefault(x => x.Focus); string s = n == "fill" ? S(2) : S(1); if (i == null) throw new OpError("入力先が分からない。fill を使う"); if (i.Secret) throw new OpError("秘密の欄には入力しない"); string why = Guard.TextIn(win, s, false); if (why != null) o.Check(why);
                        if (n == "fill" && Reader.Choose(i.El, s)) return null; var vp = Pat<ValuePattern>(i.El, ValuePattern.Pattern); if (vp == null || vp.Current.IsReadOnly) throw new OpError("直接入力できない欄" + Need); vp.SetValue(n == "type" ? vp.Current.Value + s : s); Thread.Sleep(20); if (Reader.Norm(vp.Current.Value) != Reader.Norm(n == "type" ? vp.Current.Value : s)) throw new OpError("入力が反映されない" + Need); return null;
                    }
                case "scroll":
                    {
string d = S(2) == "" ? "down" : S(2); bool side = d == "left" || d == "right"; Func<ScrollPattern, bool> can = q => q != null && (side ? q.Current.HorizontallyScrollable : q.Current.VerticallyScrollable);
                        AutomationElement e = A(1) == null ? AutomationElement.FromHandle(win) : Find(A(1)).El; ScrollPattern sp = null; while (e != null && !can(sp = Pat<ScrollPattern>(e, ScrollPattern.Pattern))) e = TreeWalker.ControlViewWalker.GetParent(e);
                        if (!can(sp))
                        {   // その方向へ動かせる物のうち、いちばん広い所
                            sp = null; double big = 0; foreach (AutomationElement c in AutomationElement.FromHandle(win).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsScrollPatternAvailableProperty, true))) { var q = Pat<ScrollPattern>(c, ScrollPattern.Pattern); var b = c.Current.BoundingRectangle; if (can(q) && !b.IsEmpty && b.Width * b.Height > big) { big = b.Width * b.Height; sp = q; } }
                        }
                        if (sp == null) throw new OpError("スクロールできない" + Need);
                        Func<double> at = () => side ? sp.Current.HorizontalScrollPercent : sp.Current.VerticalScrollPercent; double was = at(); bool back = d == "up" || d == "left";
                        if (S(3) == "end") sp.SetScrollPercent(side ? (back ? 0 : 100) : ScrollPattern.NoScroll, side ? ScrollPattern.NoScroll : (back ? 0 : 100));
                        else { var am = back ? ScrollAmount.SmallDecrement : ScrollAmount.SmallIncrement; int c2 = Ops.Num(A(3)) ? Math.Min(60, Ops.I(A(3))) : 5; for (int j = 0; j < c2; j++) sp.Scroll(side ? am : ScrollAmount.NoAmount, side ? ScrollAmount.NoAmount : am); }
                        System.Threading.Thread.Sleep(150); if (Math.Abs(at() - was) < 0.01) return "動かなかった(もう端にいるか、背面では動かせない)"; return null;
                    }
                case "menu": return Menu(Ops.Arr(A(1)) ?? (A(1) == null ? new object[0] : new[] { A(1) }));
                case "key":
                    {
                        var ks = Hand.Keys(S(1)); if (ks.Count != 1) throw new OpError("組み合わせキー" + Need); if (Native.Class(win).StartsWith("Chrome_") || Native.ProcName(win) == "applicationframehost") throw new OpError("このアプリはキー" + Need); string why = Guard.TextIn(win, S(1), S(1).ToLowerInvariant().EndsWith("enter")); if (why == null) { var m = Regex.IsMatch(S(1).ToLowerInvariant(), "^(enter|return|space|delete|del|[a-z])$") ? Guard.Dialog(S(1), Native.Title(win) + " " + Texts()) : null; why = m; }
                        if (why != null) o.Check(why); var t = win; var fe = items.FirstOrDefault(x => x.Focus); if (fe != null) try { int nh = fe.El.Current.NativeWindowHandle; if (nh != 0) t = (IntPtr)nh; } catch { } Native.PostMessage(t, 0x100, (IntPtr)ks[0], (IntPtr)1); Native.PostMessage(t, 0x101, (IntPtr)ks[0], unchecked((IntPtr)(int)0xC0000001)); return null;
                    }
                case "wait": Thread.Sleep((int)(Math.Min(100, Convert.ToDouble(A(1) ?? 1)) * 1000)); return null;
                default: throw new OpError(n + Need);
            }
        }
        // 昔ながらのメニューバーを、開かずに読む・選ぶ
        string Menu(object[] path)
        {
            var m = Native.GetMenu(win); if (m == IntPtr.Zero) throw new OpError("メニューバーがない。ボタンを click で押す"); IntPtr r; string trail = "";
            for (int d = 0; ; d++)
            {
                var l = new List<string>(); int c = Native.GetMenuItemCount(m), hit = -1; string want = d < path.Length ? Clean(Convert.ToString(path[d])) : null;
                for (int i = 0; i < c; i++) { var s = new StringBuilder(200); Native.GetMenuString(m, (uint)i, s, 200, 0x400); string raw = s.ToString(); if (raw == "") continue; l.Add(raw.Replace("&", "").Replace("\t", " ")); if (want != null && hit < 0 && Clean(raw).StartsWith(want)) hit = i; }
                if (want == null) return "メニュー " + trail + ": " + string.Join(" / ", l); if (hit < 0) throw new OpError("メニューにない: " + path[d] + "。あるのは: " + string.Join(" / ", l)); trail += "/" + path[d]; var sub = Native.GetSubMenu(m, hit);
                if (sub != IntPtr.Zero) { Native.SendMessageTimeout(win, 0x117, sub, (IntPtr)hit, 2, 500, out r); m = sub; continue; }
                if ((Native.GetMenuState(m, (uint)hit, 0x400) & 3) != 0) throw new OpError("今は選べない: " + path[d]); string why = Guard.Click(Convert.ToString(path[d])); if (why != null) o.Check(why); Native.PostMessage(win, 0x111, (IntPtr)Native.GetMenuItemID(m, hit), IntPtr.Zero); return "選んだ: " + trail;
            }
        }
        static string Clean(string s) { return Regex.Replace(Regex.Replace(s.Split('\t')[0], @"\(&?\w\)|&|[\.…\s]+", ""), "", "").ToLowerInvariant(); }
    }
}
