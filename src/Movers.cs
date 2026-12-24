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
        byte[] Next(int ms, long after) { double t = Eye.Now; Thread.Sleep(ms); while (eye.Frames == after && Eye.Now - t < ms + 40) Thread.Sleep(1); return eye.Snapshot(); }

        public List<Mover> Find(Rectangle area, int gap)
        {
            area.Intersect(new Rectangle(0, 0, eye.W, eye.H)); if (area.Width < 30 || area.Height < 30) return new List<Mover>();
            var p0 = eye.Snapshot(); double t0 = Eye.Now; var p1 = Next(gap, eye.Frames); double t1 = Eye.Now; var a = Blobs(p0, p1, area); var b = Blobs(p1, p0, area); var l = new List<Mover>();
            foreach (var m in b.OrderByDescending(x => x.Box.Width * x.Box.Height))
            {
                var from = a.Where(x => Diff(x.C, m.C) < 60 && x.Box.Width < m.Box.Width * 2 && m.Box.Width < x.Box.Width * 2).OrderBy(x => Math.Abs(x.Mid.X - m.Mid.X) + Math.Abs(x.Mid.Y - m.Mid.Y)).FirstOrDefault(); if (from == null) continue; a.Remove(from);
                m.Vx = (m.Mid.X - from.Mid.X) / (t1 - t0) * 1000; m.Vy = (m.Mid.Y - from.Mid.Y) / (t1 - t0) * 1000; if (m.Speed < 12) continue; l.Add(m); if (l.Count >= 8) break;
            }
            return l;
        }
        public string Report(Rectangle area)
        {
            Last = Find(area, 130).OrderByDescending(m => m.Speed).ToList(); if (Last.Count == 0) return ""; double k = 1 / eye.Scale; for (int i = 0; i < Last.Count; i++) Last[i].Id = i + 1;
            return "\n動く物(速い順。\"動く物1\" と指せば、押す瞬間の位置を狙う):" + string.Join("", Last.Select(m => string.Format("\n動く物{0} {1} 中心{2},{3} 大きさ{4}x{5} 速さ{6}/秒 {7}", m.Id, Name(m.C), (int)(m.Mid.X * k), (int)(m.Mid.Y * k), (int)(m.Box.Width * k), (int)(m.Box.Height * k), (int)(m.Speed * k), Way(m))));
        }
        // 覚えた物を今の画面から探し直し、少し先の位置を返す
        public Point? Aim(int id, Rectangle area, out bool twin)
        {
            twin = false; int doubt = 0;
            var w = Last.FirstOrDefault(m => m.Id == id); if (w == null) return null; double t0 = Eye.Now;
            while (Eye.Now - t0 < 1200)
            {
                double s = Eye.Now; var all = Find(area, 34).Where(m => Diff(m.C, w.C) < 70 && m.Box.Width < w.Box.Width * 1.8 && m.Box.Width > w.Box.Width * 0.5).OrderBy(m => Math.Abs(m.Speed - w.Speed)).ToList(); var hit = all.FirstOrDefault();
                // 見分けの付かない相手がほかにもいるときは、速さがはっきり合う物が1つだけのときに限って狙う
                if (hit != null && Last.Count(m => Diff(m.C, w.C) < 70 && m.Box.Width < w.Box.Width * 1.8 && m.Box.Width > w.Box.Width * 0.5) > 1 && (all.Count < 2 || Math.Abs(hit.Speed - w.Speed) > w.Speed * 0.25 || Math.Abs(all[1].Speed - w.Speed) < w.Speed * 0.25)) { if (++doubt > 5) { twin = true; return null; } continue; }
                if (hit != null) { double lead = Math.Min(60, Eye.Now - s - 34 + 14) / 1000; return new Point((int)(hit.Mid.X + hit.Vx * lead), (int)(hit.Mid.Y + hit.Vy * lead)); }
            }
            return null;
        }
        static string Way(Mover m) { string h = Math.Abs(m.Vx) > m.Speed * 0.38 ? (m.Vx > 0 ? "右" : "左") : "", v = Math.Abs(m.Vy) > m.Speed * 0.38 ? (m.Vy > 0 ? "下" : "上") : ""; return h + v + "へ"; }
        static string Name(Color c)
        {
            float h = c.GetHue(), s = c.GetSaturation(), l = c.GetBrightness(); string n = l < 0.12 ? "黒" : l > 0.93 ? "白" : s < 0.15 ? "灰" : h < 15 || h >= 345 ? "赤" : h < 45 ? "橙" : h < 70 ? "黄" : h < 170 ? "緑" : h < 200 ? "水色" : h < 255 ? "青" : h < 290 ? "紫" : "桃"; return n + string.Format("(#{0:x2}{1:x2}{2:x2})", c.R, c.G, c.B);
        }
    }
}
