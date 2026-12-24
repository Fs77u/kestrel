using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Interop;

namespace Kestrel
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (!Dpi()) Native.SetProcessDPIAware(); Native.timeBeginPeriod(1); ThreadPool.SetMinThreads(32, 32);      // 部品の読み取りは待ちの多い小仕事の集まり。糸が足りないと、増えるまで0.5秒ずつ待たされる
            string dir = AppDomain.CurrentDomain.BaseDirectory; Func<string, string> opt = n => { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; };
            if (Console.IsOutputRedirected) Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            if (opt("--pipe") != null) Mcp.PipeName = opt("--pipe");
            if (args.Contains("--answer")) return Mcp.Answer();
            if (args.Contains("--mcp")) return Mcp.Relay(System.Reflection.Assembly.GetExecutingAssembly().Location, (opt("--pipe") != null ? "--pipe " + opt("--pipe") + " " : "") + (opt("--lang") != null ? "--lang " + opt("--lang") + " " : "") + (args.Contains("--test") ? "--test" + (opt("--only") != null ? " --only \"" + opt("--only") + "\"" : "") : ""));
            bool tray0 = args.Contains("--tray"), test = args.Contains("--test"); string run = opt("--run"); bool bench = args.Contains("--bench"); Log.Echo = run != null || bench || args.Contains("--movers"); if (test || (run != null && !args.Contains("--ask"))) Ops.Only = opt("--only") ?? "試験場";
            bool mine; var one = new Mutex(true, "Kestrel.single" + opt("--pipe"), out mine); if (!mine && run == null && !bench) return 0;
            Log.Init(Path.Combine(dir, "logs"));

            Recipes.Init(Path.Combine(dir, "recipes.json"));
            // 設定
            string sf = Path.Combine(dir, "settings.json"); var set = new Dictionary<string, object> { { "model", "haiku" }, { "language", "en" }, { "glideMs", 60 }, { "privateApps", new[] { "1password", "bitwarden", "keepass", "keepassxc", "lastpass", "dashlane" } } };
            var js = new JavaScriptSerializer();
            try { if (File.Exists(sf)) foreach (var x in js.Deserialize<Dictionary<string, object>>(File.ReadAllText(sf))) set[x.Key] = x.Value; else File.WriteAllText(sf, js.Serialize(set)); } catch (Exception e) { Log.W("設定: " + e.Message); }
            L.Set(opt("--lang") ?? Convert.ToString(set["language"])); Hand.GlideMs = Convert.ToInt32(set["glideMs"]); foreach (var a in (System.Collections.IEnumerable)set["privateApps"]) Guard.Private.Add(Convert.ToString(a).ToLowerInvariant());

            var eye = new Eye { Hidden = Guard.HiddenRects, Quiet = Guard.Quiet, Steady = Guard.Steady }; var reader = new Reader(eye);
            if (args.Contains("--movers")) { Ops.Only = "試験場"; Ops.ToTest(); var mv = new Movers(eye); var hw = Hand.External(); var ar = Native.Frame(hw); Thread.Sleep(500); bool tw; for (int i = 0; i < 10; i++) { Log.W("前面 " + Native.Title(hw) + " 動作中=" + eye.Flowing() + " 最後の変化" + (int)(Eye.Now - eye.LastChange) + "ms コマ" + eye.Frames); double q = Eye.Now; Log.W(mv.Report(ar) + " " + (int)(Eye.Now - q) + "ms"); if (mv.Last.Count > 0) { q = Eye.Now; var pt = mv.Aim(1, ar, out tw); Log.W("狙い " + pt + " " + (int)(Eye.Now - q) + "ms"); } Thread.Sleep(150); } return 0; }
            if (bench) return Bench(eye, reader);
            eye.Rest = run == null; var watch = new Watcher(); watch.Start(); var la = new Thread(Hand.LoadApps) { IsBackground = true }; la.SetApartmentState(ApartmentState.STA); la.Start();
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var ui = new Ui(args.Contains("--capturable")); var pilot = new Pilot(eye, reader, watch, ui, dir) { Model = opt("--model") ?? Convert.ToString(set["model"]) }; ui.P = pilot;
            Func<string> label = () => pilot.Model == "haiku" ? L.T("fast") : pilot.Model == "sonnet" ? L.T("exact") : pilot.Model;
            ui.Submit = s => { if (!pilot.Running && Mcp.Tell(s)) return; ui.Bar.Dispatcher.BeginInvoke(new Action(() => { var e = Hand.External(); if (!Hand.IsOwn(e)) Hand.Activate(e); })); if (!pilot.Running) pilot.O.Grants = null; pilot.Tell(s); };
            ui.Halted = () => { pilot.Stop(); Mcp.StopAll(); }; ui.Typing = pilot.Prefetch;
            ui.ModeClick = () => { pilot.Model = pilot.Model == "haiku" ? "sonnet" : "haiku"; ui.SetMode(label()); set["model"] = pilot.Model; try { File.WriteAllText(sf, js.Serialize(set)); } catch { } Task.Run((Action)pilot.Warm); };
            ui.Show(tray0); ui.SetMode(label());

            var tray = new System.Windows.Forms.NotifyIcon { Icon = Drop(), Text = "Kestrel (Ctrl+Alt+Space)", Visible = run == null };
            var menu = new System.Windows.Forms.ContextMenuStrip(); menu.Items.Add(L.T("show"), null, (s, e) => ui.Toggle()); menu.Items.Add(L.T("settings"), null, (s, e) => System.Diagnostics.Process.Start("notepad.exe", "\"" + sf + "\"")); menu.Items.Add(L.T("quit"), null, (s, e) => app.Shutdown());
            ui.LangPick = c => { L.Set(c); ui.Relabel(); ui.SetMode(label()); menu.Items[0].Text = L.T("show"); menu.Items[1].Text = L.T("settings"); menu.Items[2].Text = L.T("quit"); set["language"] = L.Code; try { File.WriteAllText(sf, js.Serialize(set)); } catch { } if (!pilot.Running) Task.Run(() => { try { pilot.Warm(); } catch (Exception e) { Log.W("準備: " + e.Message); } }); };
            tray.ContextMenuStrip = menu; tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) ui.Toggle(); };
            if (opt("--draw") != null) { ui.Draw(opt("--draw")); tray.Visible = false; pilot.Quit(); return 0; }
            if (run == null)
            {
                if (!Native.RegisterHotKey(ui.BarHandle, 1, 0x4003, 0x20)) ui.Say(L.T("hotkey"));
                HwndSource.FromHwnd(ui.BarHandle).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool done) => { if (m == 0x312) { ui.Toggle(); done = true; } return IntPtr.Zero; });
                pilot.Unattended = test; Mcp.Serve(pilot, ui, dir, test);
                if (!tray0) Task.Run(() => { try { pilot.Warm(); } catch (Exception e) { Log.W("準備: " + e.Message); ui.Say(L.T("nologin")); } });
            }
            else
            {
                pilot.Unattended = !args.Contains("--ask");
                new Thread(() => { try { Thread.Sleep(400); pilot.Warm(); string at = opt("--at"); foreach (var g in run.Split('|')) { pilot.Tell(g);
                    if (at != null) { var x = at.Split(':'); Thread.Sleep(int.Parse(x[0])); if (x[1] == "stop") pilot.Stop(); else if (x[1] == "touch") watch.LastUser = Eye.Now; else pilot.Tell(x[1]); at = null; } pilot.Join(); Thread.Sleep(300); } if (args.Contains("--hold")) Thread.Sleep(9000); } catch (Exception e) { Log.W("失敗: " + e); } app.Dispatcher.BeginInvoke(new Action(app.Shutdown)); }) { IsBackground = true }.Start();
            }
            app.DispatcherUnhandledException += (s, e) => { Log.W("画面: " + e.Exception); e.Handled = true; };
            app.Exit += (s, e) => { tray.Visible = false; pilot.Stop(); pilot.Quit(); };
            app.Run(); GC.KeepAlive(one); return 0;
        }
        static bool Dpi() { try { return Native.SetProcessDpiAwarenessContext((IntPtr)(-3)); } catch { return false; } }
        static System.Drawing.Icon Drop()
        {
            using (var b = new System.Drawing.Bitmap(32, 32)) using (var g = System.Drawing.Graphics.FromImage(b)) using (var br = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(112, 184, 255))) using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            { g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; p.AddPolygon(new[] { new System.Drawing.PointF(3, 3), new System.Drawing.PointF(29, 13), new System.Drawing.PointF(18, 18), new System.Drawing.PointF(13, 29) }); g.FillPath(br, p); return System.Drawing.Icon.FromHandle(b.GetHicon()); }
        }
        static void Stat(string name, int n, Action f)
        {
            f(); var l = new List<double>(); for (int i = 0; i < n; i++) { double t = Eye.Now; f(); l.Add(Eye.Now - t); } l.Sort();
            Log.W(string.Format("{0}: 中央値 {1:0.0}ms 95% {2:0.0}ms 最大 {3:0.0}ms ({4}回)", name, l[n / 2], l[Math.Min(n - 1, (int)Math.Ceiling(n * 0.95) - 1)], l[n - 1], n));
        }
        static int Bench(Eye eye, Reader r)
        {
            Thread.Sleep(600); long f0 = eye.Frames; var cpu = System.Diagnostics.Process.GetCurrentProcess(); var c0 = cpu.TotalProcessorTime; double t = Eye.Now; Thread.Sleep(3000); cpu.Refresh();
            Log.W(string.Format("目 {0} {1:0.0}コマ/秒 CPU {2:0.0}%(1コア比)", eye.Mode, (eye.Frames - f0) / 3.0, (cpu.TotalProcessorTime - c0).TotalMilliseconds / 30));
            Stat("画面の写し取り", 60, () => eye.Snapshot());
            var px = eye.Snapshot(); Stat("縮小と圧縮(" + Eye.OutW + "x" + eye.OutH + ")", 30, () => eye.Jpeg(px, new System.Drawing.Rectangle(0, 0, eye.W, eye.H), Eye.OutW, eye.OutH));
            int n = 0; Stat("前面の窓の部品一覧", 20, () => { r.Drop(); n = r.Look(5000, true).Count; }); Log.W("  部品 " + n + "個");
            Stat("画面全体の文字認識", 8, () => r.FindText("zzzz", eye.Snapshot()));
            return 0;
        }
    }
}
