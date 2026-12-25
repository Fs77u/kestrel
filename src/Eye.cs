using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;

namespace Kestrel
{
    // 画面を見続ける目。変化した瞬間だけコマが届き、動きの履歴を手元に残す。
    public unsafe class Eye
    {
        public const int Tile = 40;
        public int W, H, GW, GH; public static Point Org; Rectangle? next; readonly ManualResetEventSlim switched = new ManualResetEventSlim();
        public const int OutW = 1280;
        public int OutH;
        public double Scale { get { return (double)W / OutW; } }
        public string Mode = "";
        public long Frames;
        byte[] cur, back;
        readonly object gate = new object();
        public static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static double Now { get { return Clock.Elapsed.TotalMilliseconds; } }

        public class Change { public double T; public Rectangle Box; public int Tiles; }
        class Mini { public double T; public byte[] Px; public List<Rectangle> Hide; }
        readonly List<Change> changes = new List<Change>();
        readonly List<Mini> minis = new List<Mini>();
        public long Seq;               // 意味のある変化の通し番号
        public long SeqAll;            // 1マスだけの小さな変化も含む通し番号
        public double LastChange;      // 最後に意味のある変化があった時刻
        int MW, MH;
        public Func<List<Rectangle>> Hidden;   // 黒塗りする範囲
        public Func<double> Steady;            // 窓の並びが変わらずに過ぎた時間
        bool Sure { get { return Steady != null && Steady() > Lag; } }      // 並びがずっと同じなら、映像にも今の並びしか写っていない

        public Eye()
        {
            Size(new Rectangle(0, 0, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1)));
            var t = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "eye" };
            t.Start();
        }
        // 誰も使っていない間は画面を見るのをやめ、履歴のメモリも返す。使う側は Hold(true) から Hold(false) までの間、起きていることを当てにできる
        public bool Rest; int holds; double usedAt; volatile bool asleep; readonly object nap = new object(); readonly AutoResetEvent call = new AutoResetEvent(false); readonly ManualResetEventSlim awake = new ManualResetEventSlim(true);
        public void Hold(bool on)
        {
            lock (nap) { holds += on ? 1 : -1; usedAt = Now; if (!on || !asleep) return; }
            call.Set(); awake.Wait(2000);
        }
        // 見る画面を切り替える。範囲は仮想画面の座標
        public void Switch(Rectangle r) { Hold(true); try { Turn(r); } finally { Hold(false); } }
        void Turn(Rectangle r) { switched.Reset(); lock (gate) next = r; if (!switched.Wait(4000)) throw new OpError("画面を切り替えられない"); }
        void Size(Rectangle r)
        {
            Org = r.Location; W = r.Width; H = r.Height; changes.Clear(); minis.Clear();
            GW = (W + Tile - 1) / Tile; GH = (H + Tile - 1) / Tile; OutH = (int)Math.Round(H / Scale);
            MW = W / 2; MH = H / 2;
            cur = new byte[W * H * 4]; back = new byte[W * H * 4];
            snap = null; Gdi(cur); Seq++; SeqAll++;
        }

        void Gdi(byte[] into)
        {
            using (var b = new Bitmap(W, H, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(b)) g.CopyFromScreen(Org.X, Org.Y, 0, 0, b.Size);
                var d = b.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                System.Runtime.InteropServices.Marshal.Copy(d.Scan0, into, 0, into.Length);
                b.UnlockBits(d);
            }
        }

        void Loop()
        {
            Duplicator dup = null; double retry = 0; usedAt = Now;
            while (true)
            {
                try
                {
                    if (holds == 0 && next == null && Now - usedAt > 15000 && Rest)
                    {
                        lock (nap) { if (holds != 0) continue; asleep = true; awake.Reset(); }
                        if (dup != null) { dup.Dispose(); dup = null; } lock (gate) { minis.Clear(); snap = null; back = null; }
                        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; GC.Collect();
                        call.WaitOne(); usedAt = Now; retry = 0; back = new byte[W * H * 4];
                        // 眠る前の画面と比べるので、眠っている間の変化も1回の変化として残る
                        try { Gdi(back); Frames++; Compare(); } finally { asleep = false; awake.Set(); }
                    }
                    if (next != null) { if (dup != null) { dup.Dispose(); dup = null; } retry = 0; lock (gate) { Size(next.Value); next = null; } switched.Set(); }
                    if (dup == null && Now >= retry)
                    {
                        try { dup = new Duplicator(W, H); Mode = "GPU"; }
                        catch (Exception e) { Mode = "GDI"; retry = Now + 3000; Log.W("目: " + e.Message); }
                    }
                    if (dup != null)
                    {
                        int r = dup.Next(back, 250);
                        if (r < 0) { dup.Dispose(); dup = null; retry = Now + 200; continue; }
                        if (r == 0) continue;
                    }
                    else { Thread.Sleep(40); Gdi(back); }
                    Frames++;
                    Compare();
                }
                catch (Exception e) { Log.W("目: " + e.Message); Thread.Sleep(200); }
            }
        }

        public Func<List<Rectangle>> Quiet; bool[] mute; double muteAt = -1e9;
        void Mute(double t)
        {
            if (Quiet == null || t - muteAt < 120) return; muteAt = t; var m = new bool[GW * GH];
            try { foreach (var r in Quiet()) for (int y = Math.Max(0, (r.Y + Tile - 1) / Tile); y < Math.Min(GH, r.Bottom / Tile); y++) for (int x = Math.Max(0, (r.X + Tile - 1) / Tile); x < Math.Min(GW, r.Right / Tile); x++) m[y * GW + x] = true; } catch (Exception e) { Log.W("目: " + e.Message); } mute = m;
        }
        void Compare()
        {
            double t = Now; Mute(t); var mt = mute; if (mt != null && mt.Length != GW * GH) mt = null; int n = 0, x0 = GW, y0 = GH, x1 = -1, y1 = -1;
            fixed (byte* a = cur, b = back)
                for (int gy = 0; gy < GH; gy++)
                    for (int gx = 0; gx < GW; gx++)
                    {
                        if (mt != null && mt[gy * GW + gx]) continue; int diff = 0, ye = Math.Min(H, (gy + 1) * Tile), xe = Math.Min(W, (gx + 1) * Tile);
                        for (int y = gy * Tile + 1; y < ye && diff < 3; y += 3)
                        {
                            byte* pa = a + ((long)y * W + gx * Tile) * 4, pb = b + ((long)y * W + gx * Tile) * 4;
                            for (int x = gx * Tile; x < xe; x += 3, pa += 12, pb += 12)
                                if (Math.Abs(pa[1] - pb[1]) + Math.Abs(pa[2] - pb[2]) > 24) { diff++; if (diff >= 3) break; }
                        }
                        if (diff >= 3) { n++; if (gx < x0) x0 = gx; if (gy < y0) y0 = gy; if (gx > x1) x1 = gx; if (gy > y1) y1 = gy; }
                    }
            lock (gate)
            {
                var s = cur; cur = back; back = s; snap = null;
                if (n == 0) return;
                SeqAll++; changes.Add(new Change { T = t, Tiles = n, Box = new Rectangle(x0 * Tile, y0 * Tile, (x1 - x0 + 1) * Tile, (y1 - y0 + 1) * Tile) });
                if (changes.Count > 2000) changes.RemoveRange(0, 500);
                if (n >= 2) { Seq++; LastChange = t; }   // 1マスだけの変化(カーソル点滅など)は無視
                if (n >= 2 && (minis.Count == 0 || t - minis[minis.Count - 1].T >= 90))
                {
                    var m = minis.Count >= 48 ? minis[0] : new Mini { Px = new byte[MW * MH * 3] };
                    if (minis.Count >= 48) minis.RemoveAt(0);
                    m.T = t; m.Hide = Hidden == null ? null : Veil();
                    fixed (byte* c = cur, q = m.Px)
                    {
                        byte* o = q;
                        for (int y = 0; y < MH; y++) { byte* p = c + (long)(y * 2) * W * 4; for (int x = 0; x < MW; x++, p += 8) { *o++ = p[0]; *o++ = p[1]; *o++ = p[2]; } }
                    }
                    minis.Add(m);
                }
            }
        }

        // 画面が変わるまでは同じ写しを渡す。受け取った側は書き換えないこと
        byte[] snap; public byte[] Snapshot() { lock (gate) { return snap ?? (snap = (byte[])cur.Clone()); } }

        // 窓の並びは映像より先に変わる。並びが変わった直後は前の並びの分も隠し、古い映像に写った別の窓を漏らさない
        class Cover { public double T; public string Sig; public List<Rectangle> R; }
        readonly List<Cover> covers = new List<Cover>(); Thread guard; const int Lag = 400;
        Cover Sample()
        {
            var r = Hidden(); string sig = string.Join(";", r.Select(x => x.X + "," + x.Y + "," + x.Width + "," + x.Height)); double t = Now;
            lock (covers) { var last = covers.Count > 0 ? covers[covers.Count - 1] : null; if (last != null && last.Sig == sig) return last; var c = new Cover { T = t, Sig = sig, R = r }; covers.Add(c); if (covers.Count > 60) covers.RemoveRange(0, 30); return c; }
        }
        List<Rectangle> Veil()
        {
            if (guard == null) lock (covers) if (guard == null) { guard = new Thread(() => { while (true) { if (asleep) awake.Wait(); try { Sample(); } catch { } Thread.Sleep(30); } }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }; guard.Start(); }
            Sample(); var l = new List<Rectangle>(); double from = Sure ? Now : Now - Lag;
            lock (covers) for (int i = covers.Count - 1; i >= 0; i--) { l.AddRange(covers[i].R); if (covers[i].T < from) break; }   // from の時点で有効だった並びまで
            return l;
        }
        // r が、by の四角をぜんぶ合わせた範囲に収まっているか
        public static bool Inside(Rectangle r, List<Rectangle> by, int from = 0)
        {
            if (r.Width <= 0 || r.Height <= 0) return true;
            for (int i = from; i < by.Count; i++)
            {
                var c = Rectangle.Intersect(r, by[i]); if (c.Width <= 0 || c.Height <= 0) continue;
                return Inside(new Rectangle(r.X, r.Y, r.Width, c.Y - r.Y), by, i + 1) && Inside(new Rectangle(r.X, c.Bottom, r.Width, r.Bottom - c.Bottom), by, i + 1) && Inside(new Rectangle(r.X, c.Y, c.X - r.X, c.Height), by, i + 1) && Inside(new Rectangle(c.Right, c.Y, r.Right - c.Right, c.Height), by, i + 1);
            }
            return false;
        }
        // 少し前まで隠していた所が、今は隠れていないか。隠す所が増えただけなら、待っても見える物は変わらない
        bool Uncovered()
        {
            if (Sure) return false;
            lock (covers) { if (covers.Count == 0) return false; var now = covers[covers.Count - 1].R; double from = Now - Lag - 20; for (int i = covers.Count - 1; i >= 0; i--) { if (covers[i].R.Any(r => !Inside(r, now))) return true; if (covers[i].T < from) break; } return false; }
        }
        // 窓の並びが落ち着くまで待つ
        public void Calm(int max) { if (Hidden == null) return; double t0 = Now; Veil(); while (Now - t0 < max && Uncovered()) Thread.Sleep(10); }
        void Mask(Graphics g, double k)
        {
            if (Hidden == null) return;
            foreach (var r in Veil()) g.FillRectangle(Brushes.Black, (float)(r.X * k), (float)(r.Y * k), (float)(r.Width * k), (float)(r.Height * k));
        }
        static byte[] Encode(Bitmap b, long q)
        {
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var src = System.Windows.Media.Imaging.BitmapSource.Create(b.Width, b.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr24, null, d.Scan0, d.Stride * b.Height, d.Stride);
                var en = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = (int)q }; en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(src));
                using (var ms = new MemoryStream()) { en.Save(ms); return ms.ToArray(); }
            }
            finally { b.UnlockBits(d); }
        }
        public Color At(Point p)
        {   // 周囲5x5の平均色
            int r = 0, g = 0, b = 0, n = 0;
            lock (gate) for (int y = Math.Max(0, p.Y - 2); y <= Math.Min(H - 1, p.Y + 2); y++) for (int x = Math.Max(0, p.X - 2); x <= Math.Min(W - 1, p.X + 2); x++) { int i = (y * W + x) * 4; b += cur[i]; g += cur[i + 1]; r += cur[i + 2]; n++; }
            return Color.FromArgb(r / n, g / n, b / n);
        }
        public static bool Alike(Color a, Color want)
        {
            if (want.GetSaturation() < 0.2 || want.GetBrightness() < 0.08 || want.GetBrightness() > 0.95) return a.GetSaturation() < 0.35 && Math.Abs(a.GetBrightness() - want.GetBrightness()) < 0.22 || Math.Abs(a.R - want.R) + Math.Abs(a.G - want.G) + Math.Abs(a.B - want.B) < 60;
            float d = Math.Abs(a.GetHue() - want.GetHue()); if (d > 180) d = 360 - d; return d < 28 && a.GetSaturation() > 0.25 && a.GetBrightness() > 0.12 && a.GetBrightness() < 0.92;
        }
        public byte[] Jpeg(byte[] px, Rectangle src, int ow, int oh)
        {
            using (var o = new Bitmap(ow, oh, PixelFormat.Format24bppRgb))
            {
                var d = o.LockBits(new Rectangle(0, 0, ow, oh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                double kx = (double)src.Width / ow, ky = (double)src.Height / oh; long sc = d.Scan0.ToInt64(); int st = d.Stride;
                System.Threading.Tasks.Parallel.For(0, oh, y =>
                {
                    double fy = Math.Max(0, (y + 0.5) * ky - 0.5) + src.Y; int y0 = Math.Min(H - 1, (int)fy), y1 = Math.Min(H - 1, y0 + 1), wy = (int)((fy - y0) * 256);
                    fixed (byte* p = px)
                    {
                        byte* r0 = p + (long)y0 * W * 4, r1 = p + (long)y1 * W * 4, q = (byte*)sc + (long)y * st;
                        for (int x = 0; x < ow; x++, q += 3)
                        {
                            double fx = Math.Max(0, (x + 0.5) * kx - 0.5) + src.X; int x0 = Math.Min(W - 1, (int)fx), x1 = Math.Min(W - 1, x0 + 1), wx = (int)((fx - x0) * 256);
                            int a = (256 - wx) * (256 - wy), b = wx * (256 - wy), c = (256 - wx) * wy, e = wx * wy; x0 *= 4; x1 *= 4;
                            q[0] = (byte)((r0[x0] * a + r0[x1] * b + r1[x0] * c + r1[x1] * e) >> 16);
                            q[1] = (byte)((r0[x0 + 1] * a + r0[x1 + 1] * b + r1[x0 + 1] * c + r1[x1 + 1] * e) >> 16);
                            q[2] = (byte)((r0[x0 + 2] * a + r0[x1 + 2] * b + r1[x0 + 2] * c + r1[x1 + 2] * e) >> 16);
                        }
                    }
                });
                o.UnlockBits(d);
                using (var g = Graphics.FromImage(o)) { g.ScaleTransform((float)(1 / kx), (float)(1 / ky)); g.TranslateTransform(-src.X, -src.Y); Mask(g, 1); }
                return Encode(o, 78);
            }
        }

        // since 以降の動きを、時刻つきのコマ割り1枚にまとめる。動いた範囲が狭ければそこだけ拡大する
        public byte[] Filmstrip(double since, int max, out int count, out Rectangle view)
        {
            List<Mini> pick; view = Rectangle.Empty;
            lock (gate)
            {
                var all = minis.Where(m => m.T >= since).ToList(); count = 0;
                if (all.Count < 3) return null;
                foreach (var c in changes) if (c.T >= since && c.Tiles >= 2) view = view.IsEmpty ? c.Box : Rectangle.Union(view, c.Box);
                int n = Math.Min(max, all.Count); pick = new List<Mini>();
                for (int i = 0; i < n; i++) { var m = all[(int)Math.Round(i * (all.Count - 1.0) / (n - 1))]; pick.Add(new Mini { T = m.T, Px = (byte[])m.Px.Clone(), Hide = m.Hide }); }
            }
            view.Inflate(40, 40); view.Intersect(new Rectangle(0, 0, W, H));
            if (view.Width > W * 0.75 && view.Height > H * 0.75) view = new Rectangle(0, 0, W, H);
            count = pick.Count; double now = Now; int cw = 426, ch = Math.Max(120, Math.Min(340, cw * view.Height / view.Width)), rows = (count + 2) / 3;
            using (var o = new Bitmap(cw * 3, ch * rows, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(o)) using (var f = new Font("Consolas", 13, FontStyle.Bold))
                {
                    double z = Math.Min((cw - 2.0) / view.Width, (ch - 2.0) / view.Height);
                    for (int i = 0; i < count; i++)
                        fixed (byte* p = pick[i].Px)
                            using (var b = new Bitmap(MW, MH, MW * 3, PixelFormat.Format24bppRgb, (IntPtr)p))
                            {
                                using (var bg = Graphics.FromImage(b)) { Mask(bg, 0.5); if (pick[i].Hide != null) foreach (var q in pick[i].Hide) bg.FillRectangle(Brushes.Black, q.X / 2f, q.Y / 2f, q.Width / 2f + 1, q.Height / 2f + 1); }
                                int x = i % 3 * cw, y = i / 3 * ch;
                                g.DrawImage(b, new Rectangle(x + 1, y + 1, (int)(view.Width * z), (int)(view.Height * z)), new Rectangle(view.X / 2, view.Y / 2, view.Width / 2, view.Height / 2), GraphicsUnit.Pixel);
                                string s = (i + 1) + ": -" + ((now - pick[i].T) / 1000).ToString("0.0") + "s";
                                g.FillRectangle(Brushes.Black, x + 2, y + 2, 112, 21); g.DrawString(s, f, Brushes.Yellow, x + 3, y + 2);
                            }
                }
                return Encode(o, 72);
            }
        }

        // 操作の反応ではなく、動画のように動き続けているか
        public bool Moving(double since)
        {
            lock (gate) { double n = Now, t = n; int c = 0; for (int i = changes.Count - 1; i >= 0 && changes[i].T >= since; i--) { if (changes[i].Tiles < 2) continue; if (t - changes[i].T > 200) break; t = changes[i].T; c++; } return n - t > 900 && c >= 9; }
        }
        // 動き続けている範囲が広いか。1か所で小さく点滅しているだけの画面で、動く物を探して待たないため
        public bool Roaming() { if (!Flowing()) return false; lock (gate) { double n = Now; int x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0; foreach (var c in changes.Where(c => n - c.T < 350)) { x0 = Math.Min(x0, c.Box.X); y0 = Math.Min(y0, c.Box.Y); x1 = Math.Max(x1, c.Box.Right); y1 = Math.Max(y1, c.Box.Bottom); } return (long)(x1 - x0) * (y1 - y0) > 4L * Tile * Tile; } }
        // 選択した範囲の点線のように、同じ所だけが小さく動き続けている。待っても静まらないので、静かな画面と同じに扱う
        public bool Ticking(double since)
        {
            lock (gate)
            {
                double n = Now, from = Math.Max(since, n - 700); var c = changes.Where(x => x.T >= from).ToList(); if (c.Count < 8 || n - c[0].T < 550 || c.Any(x => x.Tiles > 12)) return false;
                Rectangle a = c[0].Box, b = c[c.Count - 1].Box; for (int i = 0; i < c.Count; i++) if (i < c.Count / 2) a = Rectangle.Union(a, c[i].Box); else b = Rectangle.Union(b, c[i].Box); a.Inflate(Tile, Tile); return a.Contains(b);
            }
        }
        public bool Flowing() { lock (gate) { double n = Now; return changes.Count(x => n - x.T < 350) >= 6 && n - LastChange < 110; } }
        // path: 動いた道筋も添える。操作して静まった画面では、小窓が開いた跡などが並ぶだけなので付けない
        public string MotionText(double since, bool path = true)
        {
            List<Change> c; lock (gate) c = changes.Where(x => x.T >= since && x.Tiles >= 2).ToList();
            if (c.Count == 0) return "画面の変化なし";
            double now = Now, k = 1 / Scale;
            var u = c[0].Box; foreach (var x in c) u = Rectangle.Union(u, x.Box);
            string s = string.Format("{0}コマ変化 範囲[{1},{2},{3},{4}] 最後の変化{5:0.0}秒前", c.Count, (int)(u.X * k), (int)(u.Y * k), (int)(u.Width * k), (int)(u.Height * k), (now - c[c.Count - 1].T) / 1000);
            if (path && c.Count >= 6 && c.Average(x => x.Tiles) < GW * GH * 0.06)
            {
                var p = new List<string>(); int n = Math.Min(12, c.Count);
                for (int i = 0; i < n; i++) { var x = c[i * (c.Count - 1) / (n - 1)]; p.Add(string.Format("{0:0.0}s:{1},{2}", (now - x.T) / 1000, (int)((x.Box.X + x.Box.Width / 2) * k), (int)((x.Box.Y + x.Box.Height / 2) * k))); }
                s += "\n動いた物の軌跡(何秒前:x,y。右が+x、下が+y) " + string.Join(" → ", p);
            }
            return s;
        }

        // quiet ミリ秒だけ静まるか、max ミリ秒たつまで待つ
        public void Settle(int quiet, int max, Func<bool> stop)
        {
            double t0 = Now;
            while (Now - t0 < max && !stop()) { if (Now - Math.Max(LastChange, t0 - quiet * 0.5) >= quiet || (Now - t0 > 450 && Flowing())) return; Thread.Sleep(4); }
        }

        // 中身のない平らなマスの割合。切り替わったばかりで、まだ空のページを見分けるため
        public double Flat(Rectangle a)
        {
            a.Intersect(new Rectangle(0, 0, W, H)); int n = 0, f = 0;
            lock (gate) fixed (byte* p = cur)
                for (int y = a.Y; y + Tile <= a.Bottom; y += Tile)
                    for (int x = a.X; x + Tile <= a.Right; x += Tile)
                    {
                        int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0;
                        for (int j = 2; j < Tile; j += 5) { byte* q = p + ((long)(y + j) * W + x + 2) * 4; for (int i = 2; i < Tile; i += 5, q += 20) { if (q[0] < b0) b0 = q[0]; if (q[0] > b1) b1 = q[0]; if (q[1] < g0) g0 = q[1]; if (q[1] > g1) g1 = q[1]; if (q[2] < r0) r0 = q[2]; if (q[2] > r1) r1 = q[2]; } }
                        n++; if (r1 - r0 < 13 && g1 - g0 < 13 && b1 - b0 < 13) f++;
                    }
            return n == 0 ? 0 : (double)f / n;
        }
        // 部品の場所に、まだ何も描かれていないか。周りまで同じ色のときだけ「無い」とみなす(色見本のような一色の部品は、縁で見分けられる)
        public bool Blank(byte[] px, Rectangle r)
        {
            r.Inflate(3, 3); r.Intersect(new Rectangle(0, 0, W, H)); if (r.Width < 8 || r.Height < 8) return false; int r0 = 255, g0 = 255, b0 = 255, r1 = 0, g1 = 0, b1 = 0;
            lock (gate) fixed (byte* p = px ?? cur)
                for (int y = r.Y; y < r.Bottom; y++)
                {
                    byte* q = p + ((long)y * W + r.X) * 4; for (int x = r.X; x < r.Right; x++, q += 4) { if (q[0] < b0) b0 = q[0]; if (q[0] > b1) b1 = q[0]; if (q[1] < g0) g0 = q[1]; if (q[1] > g1) g1 = q[1]; if (q[2] < r0) r0 = q[2]; if (q[2] > r1) r1 = q[2]; }
                    if (r1 - r0 > 24 || g1 - g0 > 24 || b1 - b0 > 24) return false;
                }
            return true;
        }
        // 空に近い画面で、小さな印だけが動き続けている(読み込み中の輪など)。文字の印の点滅は0.5秒に1回なので当たらない
        public bool Spinning(Rectangle a) { int n; lock (gate) { double t = Now - 450; n = changes.Count(c => c.T > t && c.Tiles <= 3 && a.IntersectsWith(c.Box)); } return n >= 2 && Flat(a) > 0.8; }
        public bool Beyond(double since, Rectangle r) { lock (gate) for (int i = changes.Count - 1; i >= 0 && changes[i].T >= since; i--) if (!r.Contains(changes[i].Box)) return true; return false; }
        public string Recent(double since) { lock (gate) return string.Join(" ", changes.Where(c => c.T >= since).Select(c => (int)(c.T - since) + ":" + c.Tiles + "[" + c.Box.X + "," + c.Box.Y + "," + c.Box.Width + "," + c.Box.Height + "]").Take(40)); }
        // その部品のまわりごと変わった最後の時刻。部品だけの色の変化は数えない。なければ 0
        public double Around(double since, Rectangle r) { var near = r; near.Inflate(4, 4); var wide = r; wide.Inflate(48, 48); lock (gate) for (int i = changes.Count - 1; i >= 0 && changes[i].T > since; i--) if (changes[i].Box.IntersectsWith(near) && !wide.Contains(changes[i].Box)) return changes[i].T; return 0; }
        public Change ChangedSince(double since, Rectangle area)
        {
            lock (gate)
                for (int i = changes.Count - 1; i >= 0 && changes[i].T > since; i--) if (changes[i].Box.IntersectsWith(area)) return changes[i];
            return null;
        }

        // since 以降に変わった範囲(文字を読むため余白つき)
        public Rectangle Area(double since)
        {
            Rectangle u = Rectangle.Empty; lock (gate) for (int i = changes.Count - 1; i >= 0 && changes[i].T >= since; i--) u = u.IsEmpty ? changes[i].Box : Rectangle.Union(u, changes[i].Box);
            if (!u.IsEmpty) u.Inflate(60, 30); return u;
        }

        // since 以降に変わった割合の目安と、変わったかどうか(小さな変化も数える)
        public bool AnyChange(double since) { lock (gate) return changes.Count > 0 && changes[changes.Count - 1].T >= since; }
        // 指定範囲の画素が実際に変わったか(マス目より細かく見る)
        public bool PixelsChanged(byte[] before, Rectangle r)
        {
            r.Intersect(new Rectangle(0, 0, W, H)); int n = 0, all = 0;
            lock (gate) fixed (byte* a = before, b = cur)
                for (int y = r.Top; y < r.Bottom; y += 2) for (int x = r.Left; x < r.Right; x += 2)
                    { long i = ((long)y * W + x) * 4; all++; if (Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]) > 45) n++; }
            return n > Math.Max(4, all / 50);
        }

        // 範囲の中から、指定色のかたまりを大きい順に探す
        public List<Rectangle> Blobs(Color want, Rectangle r, int min)
        {
            r.Intersect(new Rectangle(0, 0, W, H)); const int S = 4; int cw = r.Width / S, ch = r.Height / S; var res = new List<Rectangle>(); if (cw < 1 || ch < 1) return res;
            var on = new bool[cw * ch];
            lock (gate) for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) { long i = ((long)(r.Y + y * S + 1) * W + r.X + x * S + 1) * 4; on[y * cw + x] = Alike(Color.FromArgb(cur[i + 2], cur[i + 1], cur[i]), want); }
            var st = new Stack<int>(); var ar = new List<int>();
            for (int s = 0; s < on.Length; s++)
            {
                if (!on[s]) continue; on[s] = false; st.Push(s); int n = 0, x0 = cw, y0 = ch, x1 = 0, y1 = 0;
                while (st.Count > 0)
                {
                    int c = st.Pop(), x = c % cw, y = c / cw; n++; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                    if (x > 0 && on[c - 1]) { on[c - 1] = false; st.Push(c - 1); } if (x < cw - 1 && on[c + 1]) { on[c + 1] = false; st.Push(c + 1); }
                    if (y > 0 && on[c - cw]) { on[c - cw] = false; st.Push(c - cw); } if (y < ch - 1 && on[c + cw]) { on[c + cw] = false; st.Push(c + cw); }
                }
                if (n * S * S < min) continue; int k = 0; while (k < ar.Count && ar[k] >= n) k++; ar.Insert(k, n); res.Insert(k, new Rectangle(r.X + x0 * S, r.Y + y0 * S, (x1 - x0 + 1) * S, (y1 - y0 + 1) * S));
            }
            return res;
        }

        public enum Found { Same, Moved, Lost }
        const int P = 20;   // 目印の半径
        static int Sad(byte* a, byte* b, int w, int ax, int ay, int bx, int by, int step, int cut)
        {
            int s = 0;
            for (int y = -P; y < P; y += step)
            {
                byte* pa = a + ((long)(ay + y) * w + ax - P) * 4, pb = b + ((long)(by + y) * w + bx - P) * 4;
                for (int x = 0; x < 2 * P; x += step) { s += Math.Abs(pa[x * 4 + 1] - pb[x * 4 + 1]) + Math.Abs(pa[x * 4 + 2] - pb[x * 4 + 2]); }
                if (s > cut) return s;
            }
            return s;
        }
        // Claude が見たコマの目印を、いまの画面から探す
        public Found Track(byte[] seen, Point at, Point hint, int radius, out Point now)
        {
            now = at;
            if (at.X < P || at.Y < P || at.X >= W - P || at.Y >= H - P) return Found.Same;
            lock (gate) fixed (byte* a = seen, b = cur)
            {
                int cnt = (2 * P / 2) * (2 * P / 2) * 2;
                int same = Sad(a, b, W, at.X, at.Y, at.X, at.Y, 2, int.MaxValue);
                if (same / cnt < 14) return Found.Same;
                long mean = 0, dev = 0; int n = 0;
                for (int y = -P; y < P; y += 4) for (int x = -P; x < P; x += 4) { mean += a[((long)(at.Y + y) * W + at.X + x) * 4 + 1]; n++; }
                mean /= n;
                for (int y = -P; y < P; y += 4) for (int x = -P; x < P; x += 4) dev += Math.Abs(a[((long)(at.Y + y) * W + at.X + x) * 4 + 1] - mean);
                if (dev / n < 4) return Found.Lost;       // 無地は見分けられない
                int best = int.MaxValue, bx = 0, by = 0;
                int xa = Math.Max(P, hint.X - radius), xb = Math.Min(W - P - 1, hint.X + radius), ya = Math.Max(P, hint.Y - radius), yb = Math.Min(H - P - 1, hint.Y + radius);
                for (int y = ya; y <= yb; y += 3) for (int x = xa; x <= xb; x += 3)
                    { int s = Sad(a, b, W, at.X, at.Y, x, y, 5, best); if (s < best) { best = s; bx = x; by = y; } }
                int cx = bx, cy = by; best = int.MaxValue;
                for (int y = Math.Max(P, cy - 3); y <= Math.Min(H - P - 1, cy + 3); y++) for (int x = Math.Max(P, cx - 3); x <= Math.Min(W - P - 1, cx + 3); x++)
                    { int s = Sad(a, b, W, at.X, at.Y, x, y, 2, best); if (s < best) { best = s; bx = x; by = y; } }
                if (best / cnt > 16) return Found.Lost;
                now = new Point(bx, by); return Found.Moved;
            }
        }
    }
}
