using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;

namespace Kestrel
{
    // 動いている物を1つずつ切り出し、色・位置・速さを出す。Claude にコマ割りから速さを推測させないため
    public class Mover { public int Id; public Color C; public Rectangle Box; public double Vx, Vy; public Point Mid { get { return new Point(Box.X + Box.Width / 2, Box.Y + Box.Height / 2); } } public double Speed { get { return Math.Sqrt(Vx * Vx + Vy * Vy); } } }
    public class Movers
    {
        const int G = 3; readonly Eye eye; public List<Mover> Last = new List<Mover>(); public Movers(Eye e) { eye = e; }

        // 変化した画素から同じ色を塗り広げる。広がりすぎるものは背景なので捨てる
        List<Mover> Blobs(byte[] now, byte[] was, Rectangle a)
        {
            int W = eye.W, gw = a.Width / G, gh = a.Height / G; var seen = new bool[gw * gh]; var l = new List<Mover>(); int cap = Math.Max(400, gw * gh / 12); var q = new Queue<int>();
            for (int s = 0; s < seen.Length; s++)
            {
                if (seen[s]) continue; int sx = a.X + s % gw * G, sy = a.Y + s / gw * G, si = (sy * W + sx) * 4;
                if (Math.Abs(now[si] - was[si]) + Math.Abs(now[si + 1] - was[si + 1]) + Math.Abs(now[si + 2] - was[si + 2]) < 60) continue;
                byte b = now[si], g = now[si + 1], r = now[si + 2]; int n = 0, x0 = gw, y0 = gh, x1 = 0, y1 = 0; q.Clear(); q.Enqueue(s); seen[s] = true;
                while (q.Count > 0)
                {
                    int c = q.Dequeue(), x = c % gw, y = c / gw; n++; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
                    for (int d = 0; d < 4; d++)
                    {
                        int u = x + (d == 0 ? 1 : d == 1 ? -1 : 0), v = y + (d == 2 ? 1 : d == 3 ? -1 : 0); if (u < 0 || v < 0 || u >= gw || v >= gh) continue; int k = v * gw + u; if (seen[k]) continue;
                        int i = ((a.Y + v * G) * W + a.X + u * G) * 4; if (Math.Abs(now[i] - b) > 26 || Math.Abs(now[i + 1] - g) > 26 || Math.Abs(now[i + 2] - r) > 26) continue; seen[k] = true; q.Enqueue(k);
                    }
                }
                if (n < 12 || n > cap || x1 - x0 < 3 || y1 - y0 < 3 || n < (x1 - x0 + 1) * (y1 - y0 + 1) * 0.35) continue;
                l.Add(new Mover { C = Color.FromArgb(r, g, b), Box = new Rectangle(a.X + x0 * G, a.Y + y0 * G, (x1 - x0 + 1) * G, (y1 - y0 + 1) * G) });
            }
            return l;
        }
        static int Diff(Color a, Color b) { return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B); }

        // 見つけた物を1つずつ追い続ける。同じ色と大きさの物が重なって離れても、進み方から元の番号に戻す
        struct Dot { public double T, X, Y; public bool Hid; }
        class Track { public int Id, No; public Color C; public int W, H; public double X, Y, Vx, Vy, T, Seen; public bool Hid, Mixed; public int N; public readonly List<Dot> Way = new List<Dot>(); }
        readonly List<Track> tracks = new List<Track>(); readonly object gate = new object(); Thread worker; double wanted, began; Rectangle zone; int top, said;
        public void Follow(Rectangle area)
        {
            area.Intersect(new Rectangle(0, 0, eye.W, eye.H)); if (area.Width < 30 || area.Height < 30) return;
            lock (gate)
            {
                wanted = Eye.Now; if (area != zone) { zone = area; tracks.Clear(); top = said = 0; began = Eye.Now; } if (worker != null) return; tracks.Clear(); top = said = 0; began = Eye.Now;
                worker = new Thread(Work) { IsBackground = true, Name = "movers" }; worker.Start();
            }
        }
        void Work()
        {
            eye.Hold(true);
            try
            {
                byte[] was = null; Rectangle z0 = Rectangle.Empty; double t0 = 0;
                while (true)
                {
                    Rectangle z; lock (gate) { if (Eye.Now - wanted > 20000) { worker = null; return; } z = zone; }
                    long f = eye.Frames; double s = Eye.Now; while (eye.Frames == f && Eye.Now - s < 60) Thread.Sleep(1);
                    var now = eye.Snapshot(); double t = Eye.Now; if (was != null && was.Length == now.Length && z == z0 && !ReferenceEquals(was, now)) { var l = Blobs(now, was, z); lock (gate) if (z == zone) Step(l, t); } else if (z != z0) t0 = t;
                    was = now; z0 = z; double rest = 30 - (Eye.Now - s); if (rest > 0) Thread.Sleep((int)rest);
                }
            }
            catch (Exception e) { Log.W("動く物: " + e.Message); lock (gate) worker = null; }
            finally { eye.Hold(false); }
        }
        static double Far(Track k, Mover m, double t) { double dt = (t - k.T) / 1000, x = k.X + k.Vx * dt - m.Mid.X, y = k.Y + k.Vy * dt - m.Mid.Y; return Math.Sqrt(x * x + y * y); }
        static bool Like(Track k, Mover m) { return Diff(k.C, m.C) < 60 && m.Box.Width < k.W * 1.25 + 6 && m.Box.Height < k.H * 1.25 + 6 && m.Box.Width > k.W * 0.6 && m.Box.Height > k.H * 0.6; }
        void Step(List<Mover> l, double t)
        {
            tracks.RemoveAll(k => t - k.Seen > (k.N < 6 ? 200 : 4000)); var free = new List<Mover>(l); var left = new List<Track>(tracks); var pairs = new List<KeyValuePair<double, KeyValuePair<Track, Mover>>>();
            foreach (var k in tracks) foreach (var m in l) if (Like(k, m)) { double d = Far(k, m, t), v = Math.Sqrt(k.Vx * k.Vx + k.Vy * k.Vy); if (d < 24 + v * Math.Min(0.15, (t - k.T) / 1000) * 2.2) pairs.Add(new KeyValuePair<double, KeyValuePair<Track, Mover>>(d, new KeyValuePair<Track, Mover>(k, m))); }
            var got = new List<KeyValuePair<Track, Mover>>();
            foreach (var p in pairs.OrderBy(p => p.Key)) { var k = p.Value.Key; var m = p.Value.Value; if (!left.Contains(k) || !free.Contains(m)) continue; left.Remove(k); free.Remove(m); got.Add(p.Value); }
            // 重なりから出てきた2つは、入れ替えても同じくらい合うなら区別が付かない
            foreach (var a in got) foreach (var b in got) if (a.Key.Id < b.Key.Id && (a.Key.Hid || b.Key.Hid) && Like(a.Key, b.Value) && Like(b.Key, a.Value)) { double ok = Far(a.Key, a.Value, t) + Far(b.Key, b.Value, t), no = Far(a.Key, b.Value, t) + Far(b.Key, a.Value, t); if (no - ok < 14) a.Key.Mixed = b.Key.Mixed = true; }
            foreach (var p in got) Put(p.Key, p.Value, t);
            foreach (var k in left)
            {
                double dt = (t - k.T) / 1000; int x = (int)(k.X + k.Vx * dt), y = (int)(k.Y + k.Vy * dt);
                // ほかの物と重なって1つに見えている間は、それまでの進み方で位置を進める
                if (t - k.Seen < 4000 && (l.Any(m => Diff(k.C, m.C) < 60 && Rectangle.Inflate(m.Box, 8, 8).Contains(x, y)) || tracks.Any(o => o != k && Math.Abs(o.X - x) < (o.W + k.W) / 2 && Math.Abs(o.Y - y) < (o.H + k.H) / 2))) { k.X += k.Vx * dt; k.Y += k.Vy * dt; k.T = t; k.Hid = true; k.Way.Add(new Dot { T = t, X = k.X, Y = k.Y, Hid = true }); }
            }
            foreach (var m in free)
            {
                // 端から端へ飛んだ物は、見失った中で色と大きさが合う物が1つだけなら、その続きとみなす
                var lost = left.Where(k => !k.Hid && k.N >= 6 && t - k.Seen > 60 && Diff(k.C, m.C) < 60 && Math.Abs(k.W - m.Box.Width) < k.W * 0.4 && Math.Abs(k.H - m.Box.Height) < k.H * 0.4).ToList();
                if (lost.Count == 1) { var k = lost[0]; left.Remove(k); k.Way.Add(new Dot { T = t, Hid = true }); k.X = m.Mid.X; k.Y = m.Mid.Y; k.T = k.Seen = t; k.Way.Add(new Dot { T = t, X = k.X, Y = k.Y }); continue; }
                if (tracks.Count < 12 && !tracks.Any(k => Diff(k.C, m.C) < 60 && Math.Abs(k.X - m.Mid.X) < k.W && Math.Abs(k.Y - m.Mid.Y) < k.H)) { var k = new Track { Id = ++top, C = m.C, W = m.Box.Width, H = m.Box.Height, X = m.Mid.X, Y = m.Mid.Y, T = t, Seen = t, N = 1 }; k.Way.Add(new Dot { T = t, X = k.X, Y = k.Y }); tracks.Add(k); }
            }
        }
        void Put(Track k, Mover m, double t)
        {
            k.X = m.Mid.X; k.Y = m.Mid.Y; k.T = k.Seen = t; k.Hid = false; k.N++; if (k.N < 5) { k.W = Math.Max(k.W, m.Box.Width); k.H = Math.Max(k.H, m.Box.Height); } k.Way.Add(new Dot { T = t, X = k.X, Y = k.Y }); if (k.Way.Count > 700) k.Way.RemoveRange(0, 100);
            k.Vx = Pace(k.Way, k.Vx, w => w.X); k.Vy = Pace(k.Way, k.Vy, w => w.Y);
        }
        // 直近130msの速さ。途中で折り返していたら、折り返した後だけで測る(またいで平均すると、跳ね返った直後に大きく外す)
        static double Pace(List<Dot> w, double old, Func<Dot, double> at)
        {
            int n = w.Count - 1, i = n, d = 0; bool back = false;
            while (i > 0 && !w[i - 1].Hid && w[i - 1].T > w[n].T - 130) { double g = at(w[i]) - at(w[i - 1]); int s = Math.Abs(g) < 4 ? 0 : Math.Sign(g); if (d == 0) d = s; else if (s == -d) { back = true; i++; break; } i--; }
            double dt = w[n].T - w[i].T; return dt >= 25 ? (at(w[n]) - at(w[i])) / dt * 1000 : back ? Math.Abs(old) * d : old;
        }
        // 速さや向きがはっきり変わった所で区切り、「260右へ → 208左へ(1.2秒前から)」のように並べる
        class Leg { public double From, Vx, Vy; public int N; public double Speed { get { return Math.Sqrt(Vx * Vx + Vy * Vy); } } }
        static List<Leg> Legs(Track k)
        {
            var l = new List<Leg>(); int i = 0; var w = k.Way;
            while (i < w.Count)
            {
                if (w[i].Hid) { i++; continue; } int j = i; while (j + 1 < w.Count && !w[j + 1].Hid && w[j].T - w[i].T < 170) j++; double dt = w[j].T - w[i].T; if (dt < 100) { i = j + 1; continue; }
                double vx = (w[j].X - w[i].X) / dt * 1000, vy = (w[j].Y - w[i].Y) / dt * 1000, sp = Math.Sqrt(vx * vx + vy * vy); var c = l.LastOrDefault();
                if (c != null && Math.Sqrt((c.Vx - vx) * (c.Vx - vx) + (c.Vy - vy) * (c.Vy - vy)) < Math.Max(14, Math.Max(c.Speed, sp) * 0.13)) { c.Vx = (c.Vx * c.N + vx) / (c.N + 1); c.Vy = (c.Vy * c.N + vy) / (c.N + 1); c.N++; } else l.Add(new Leg { From = w[i].T, Vx = vx, Vy = vy, N = 1 });
                i = j;
            }
            // 向きを変えた瞬間をまたいだ1区間は、本当の速さではないので捨てる
            for (int n = l.Count - 2; n > 0; n--) if (l[n].N == 1) { l[n + 1].From = l[n].From; l.RemoveAt(n); }
            return l;
        }
        public string Report(Rectangle area)
        {
            Follow(area); while (Eye.Now - began < 260) Thread.Sleep(5);
            lock (gate)
            {
                var seen = tracks.Where(k => k.N >= 4 && Eye.Now - k.Seen < 1500 && k.Vx * k.Vx + k.Vy * k.Vy > 144).OrderByDescending(k => k.Vx * k.Vx + k.Vy * k.Vy).Take(8).ToList();
                foreach (var k in seen) if (k.No == 0) k.No = ++said;      // 初めて伝えるときに速い順で番号を付け、あとは変えない
                Last = seen.Select(k => new Mover { Id = k.No, C = k.C, Vx = k.Vx, Vy = k.Vy, Box = new Rectangle((int)k.X - k.W / 2, (int)k.Y - k.H / 2, k.W, k.H) }).ToList(); if (Last.Count == 0) return ""; double z = 1 / eye.Scale, now = Eye.Now;
                var sb = new System.Text.StringBuilder("\n動く物(\"動く物1\" と指せば、押す瞬間の位置を狙う。番号は同じ物を指し続け、速さが変わっても付け替わらない):");
                foreach (var m in Last)
                {
                    var k = tracks.First(x => x.No == m.Id); sb.AppendFormat("\n動く物{0} {1} 中心{2},{3} 大きさ{4}x{5} 速さ{6}/秒 {7}", m.Id, Name(m.C), (int)(m.Mid.X * z), (int)(m.Mid.Y * z), (int)(m.Box.Width * z), (int)(m.Box.Height * z), (int)(m.Speed * z), Way(m)); if (m == Last[0] && Last.Count > 1) sb.Append(" [今いちばん速い]");
                    if (k.Mixed) sb.Append(" (途中で同じ見た目の物と重なり、それより前の動きは不明)"); 
                    else { var l = Legs(k); if (l.Count > 1) sb.Append(" 速さの移り変わり: " + string.Join(" → ", l.Skip(Math.Max(0, l.Count - 5)).Select(g => (int)(g.Speed * z) + Way(new Mover { Vx = g.Vx, Vy = g.Vy }) + "(" + ((now - g.From) / 1000).ToString("0.0") + "秒前から)"))); }
                }
                foreach (var k in tracks) if (k.Mixed) { k.Mixed = false; k.Way.Clear(); }
                return sb.ToString();
            }
        }
        // 番号の物の、少し先の位置を返す。ほかの物と区別が付かなくなっていれば twin
        public Point? Aim(int id, Rectangle area, out bool twin)
        {
            twin = false; Follow(area); double t0 = Eye.Now;
            while (Eye.Now - t0 < 3500)
            {
                lock (gate)
                {
                    var k = tracks.FirstOrDefault(x => x.No == id); if (k == null) return null; if (k.Mixed) { twin = true; return null; } double now = Eye.Now;
                    if (!k.Hid && now - k.Seen < 90) { double lead = Math.Min(140, now - k.Seen + 40) / 1000; var p = new Point((int)Turn(k, k.X, k.Vx, lead, w => w.X), (int)Turn(k, k.Y, k.Vy, lead, w => w.Y)); if (!tracks.Any(o => o != k && now - o.T < 400 && Math.Abs(o.X - p.X) < o.W / 2 + 8 && Math.Abs(o.Y - p.Y) < o.H / 2 + 8)) return p; }
                }
                Thread.Sleep(4);
            }
            return null;
        }
        // lead 秒後の位置。画面に出るまでの遅れ(実測で約40ms)も先読みに含める。前に折り返した所(壁)を越えるなら、跳ね返った先を返す
        static double Turn(Track k, double x, double v, double lead, Func<Dot, double> at)
        {
            double to = x + v * lead; if (Math.Abs(v) < 20) return to; int d = v > 0 ? 1 : -1, i = -1; double far = 0; var w = k.Way;
            for (int j = 0; j < w.Count && w[j].T < k.Seen - 250; j++) if (!w[j].Hid && (i < 0 || at(w[j]) * d > far)) { i = j; far = at(w[j]) * d; }
            for (int j = i + 1; i >= 0 && j < w.Count && j < i + 12 && !w[j].Hid; j++) if (at(w[j]) * d < far - 12) { far = Math.Max(far, x * d); return to * d > far ? (2 * far - to * d) * d : to; }
            return to;
        }
        static string Way(Mover m) { string h = Math.Abs(m.Vx) > m.Speed * 0.38 ? (m.Vx > 0 ? "右" : "左") : "", v = Math.Abs(m.Vy) > m.Speed * 0.38 ? (m.Vy > 0 ? "下" : "上") : ""; return h + v + "へ"; }
        static string Name(Color c)
        {
            float h = c.GetHue(), s = c.GetSaturation(), l = c.GetBrightness(); string n = l < 0.12 ? "黒" : l > 0.93 ? "白" : s < 0.15 ? "灰" : h < 15 || h >= 345 ? "赤" : h < 45 ? "橙" : h < 70 ? "黄" : h < 170 ? "緑" : h < 200 ? "水色" : h < 255 ? "青" : h < 290 ? "紫" : "桃"; return n + string.Format("(#{0:x2}{1:x2}{2:x2})", c.R, c.G, c.B);
        }
    }
}
