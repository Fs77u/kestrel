using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DRect = System.Drawing.Rectangle;
using DPoint = System.Drawing.Point;

namespace Kestrel
{
    public class Ui : IFace
    {
        static readonly Brush Ao = Frozen(0x00, 0x90, 0xFF), Ai = Frozen(0x70, 0xB8, 0xFF), Sumi = Frozen(0x18, 0x19, 0x1B), Kami = Frozen(0xED, 0xEE, 0xF0);
        static Brush Frozen(byte r, byte g, byte b) { var x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }
        // 形と余白は cmdk の Raycast テーマ(MIT)、色は Radix Colors の slateDark / blueDark(MIT)、アイコンは Lucide(ISC)を手本にした
        static readonly string BarXaml = Texts.Get("bar.xaml");
        static readonly string MenuXaml = Texts.Get("menu.xaml");
        const double Rim = 18;   // 影のための余白

        public Window Bar, Over; Canvas ink; Border slip; TextBlock slipText; Polyline trail; readonly List<UIElement> marks = new List<UIElement>();
        Grid root; TextBox box; TextBlock hint, stat, askText, modeText, haltText, langText; ContextMenu langs; string state = "idle"; Border ask; Button lang, mode, halt, yes, no; Path dot; IntPtr barH, overH; double k = 1;
        DRect barRect; volatile bool composing; readonly List<KeyValuePair<double, Point>> pts = new List<KeyValuePair<double, Point>>(); DispatcherTimer fade, slipT, hideT;
        public Action<string> Submit; public Action<string> LangPick; public Action Halted, Typing, ModeClick; public bool Capturable; public Pilot P;
        public bool Composing { get { return composing; } }
        readonly Dispatcher D = Dispatcher.CurrentDispatcher;
        void Post(Action a) { D.BeginInvoke(a); }

        public Ui(bool capturable)
        {
            Capturable = capturable;
            Over = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = null, Topmost = true, ShowInTaskbar = false, ShowActivated = false, Focusable = false, IsHitTestVisible = false, Left = 0, Top = 0, Width = SystemParameters.PrimaryScreenWidth, Height = SystemParameters.PrimaryScreenHeight, Title = "Kestrel 描画" };
            ink = new Canvas(); Over.Content = ink;
            trail = new Polyline { Stroke = Ao, StrokeThickness = 5, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Opacity = 0.75 }; ink.Children.Add(trail);
            slipText = new TextBlock { Foreground = Sumi, FontFamily = new FontFamily("Yu Gothic UI"), FontSize = 16, TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
            slip = new Border { Background = Kami, CornerRadius = new CornerRadius(4), Padding = new Thickness(16, 10, 16, 10), MaxWidth = 640, Child = slipText, Visibility = Visibility.Collapsed }; ink.Children.Add(slip);

            root = (Grid)XamlReader.Parse(BarXaml); Func<string, object> f = n => root.FindName(n);
            box = (TextBox)f("Box"); hint = (TextBlock)f("Hint"); stat = (TextBlock)f("Stat"); ask = (Border)f("Ask"); modeText = (TextBlock)f("ModeText"); askText = (TextBlock)f("AskText"); mode = (Button)f("Mode"); halt = (Button)f("Halt"); yes = (Button)f("Yes"); no = (Button)f("No"); dot = (Path)f("Dot"); haltText = (TextBlock)f("HaltText"); langText = (TextBlock)f("LangText"); lang = (Button)f("Lang");
            langs = (ContextMenu)XamlReader.Parse(MenuXaml); foreach (var n in L.Names) { var c = n[0]; var i = new MenuItem { Header = n[1], Tag = c, FontFamily = new FontFamily("Segoe UI, Yu Gothic UI, Microsoft YaHei UI, Malgun Gothic") }; i.Click += (s, e) => { if (LangPick != null) LangPick(c); }; langs.Items.Add(i); }
            langs.PlacementTarget = lang; langs.Placement = System.Windows.Controls.Primitives.PlacementMode.Top; langs.VerticalOffset = -6; lang.Click += (s, e) => { foreach (MenuItem i in langs.Items) i.IsChecked = (string)i.Tag == L.Code; langs.IsOpen = true; }; Relabel();
            foreach (var b in new[] { lang, mode, halt, yes, no }) Press(b);
            Bar = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Width = 640 + Rim * 2, SizeToContent = SizeToContent.Height, Content = root, Title = "Kestrel" };
            Bar.SizeChanged += (s, e) => Place(); Bar.LocationChanged += (s, e) => Track();
            root.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource is Border || e.OriginalSource is Path) { try { placed = true; Bar.DragMove(); } catch { } } };
            box.TextChanged += (s, e) => { hint.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Hidden; composing = box.Text != "" && box.IsKeyboardFocused; if (Typing != null) Typing(); };
            box.GotKeyboardFocus += (s, e) => composing = box.Text != ""; box.LostKeyboardFocus += (s, e) => composing = false;
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && box.Text.Trim() != "") { var t = box.Text.Trim(); box.Clear(); composing = false; e.Handled = true; if (asking) { Fix = t; answer = 3; } else if (Submit != null) Submit(t); }
                else if (e.Key == Key.Escape && asking) { answer = 2; e.Handled = true; }
                else if (e.Key == Key.Escape && !P.Running) { Toggle(); e.Handled = true; }
            };
            halt.Click += (s, e) => Halted(); mode.Click += (s, e) => { if (ModeClick != null) ModeClick(); };
            yes.Click += (s, e) => { if (Eye.Now - askedAt > 400) answer = 1; }; no.Click += (s, e) => { answer = 2; };
            fade = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) }; fade.Tick += (s, e) => Trail();
            slipT = new DispatcherTimer(); slipT.Tick += (s, e) => { slip.Visibility = Visibility.Collapsed; slipT.Stop(); };
            Hand.Moved = p => { lock (pts) pts.Add(new KeyValuePair<double, Point>(Eye.Now, new Point(p.X / k, p.Y / k))); if (!fade.IsEnabled) Post(() => fade.Start()); };
            Hand.PassThrough = (p, on) => { if (barH == IntPtr.Zero || (on && !barRect.Contains(p))) return; int x = Native.GetWindowLong(barH, -20); Native.SetWindowLong(barH, -20, on ? x | 0x20 : x & ~0x20); };
        }
        bool placed;
        string Hint() { return L.T(asking ? "fix" : state == "yield" ? "yield" : state != "idle" ? "busy" : "idle"); }
        public void Relabel()
        {
            System.Windows.Documents.TextElement.SetFontFamily(root, new FontFamily(L.Font)); slipText.FontFamily = new FontFamily(L.Font); yes.Content = L.T("go"); no.Content = L.T("cancel"); haltText.Text = L.T("stop"); halt.ToolTip = L.T("stopTip"); mode.ToolTip = L.T("modeTip"); stat.ToolTip = L.T("statTip"); lang.ToolTip = L.T("langTip"); langText.Text = L.Short; hint.Text = Hint();
            System.Windows.Automation.AutomationProperties.SetName(box, L.T("box")); System.Windows.Automation.AutomationProperties.SetName(lang, L.T("langTip"));
        }
        // 押すと0.96倍に縮む。Windows で動きを減らす設定なら、縮めずに明るさだけ変わる
        static void Press(Button b)
        {
            var z = new ScaleTransform(1, 1); b.RenderTransform = z; b.RenderTransformOrigin = new Point(0.5, 0.5);
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, typeof(Button)).AddValueChanged(b, (o, e) =>
            {
                if (!SystemParameters.ClientAreaAnimation) return; var m = new DoubleAnimation(b.IsPressed ? 0.96 : 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                z.BeginAnimation(ScaleTransform.ScaleXProperty, m); z.BeginAnimation(ScaleTransform.ScaleYProperty, m);
            });
        }
        void Place() { if (!placed) { var w = SystemParameters.WorkArea; Bar.Left = w.Left + (w.Width - Bar.ActualWidth) / 2; Bar.Top = w.Bottom - Bar.ActualHeight - 18 + Rim; } Track(); }
        void Track() { barRect = new DRect((int)((Bar.Left + Rim) * k), (int)((Bar.Top + Rim) * k), (int)(Math.Max(0, Bar.ActualWidth - Rim * 2) * k), (int)(Math.Max(0, Bar.ActualHeight - Rim * 2) * k)); }

        bool ghost;   // 外から呼ばれて動く間だけ、バーを前面を奪わずに出す
        public void Show(bool quiet)
        {
            if (quiet) Bar.ShowActivated = false; Over.Show(); Bar.Show();
            overH = new WindowInteropHelper(Over).Handle; barH = new WindowInteropHelper(Bar).Handle;
            k = PresentationSource.FromVisual(Bar).CompositionTarget.TransformToDevice.M11;
            Native.SetWindowLong(overH, -20, Native.GetWindowLong(overH, -20) | 0x20 | 0x80 | 0x08000000);
            Native.SetWindowLong(barH, -20, Native.GetWindowLong(barH, -20) | 0x80);
            if (!Capturable) foreach (var h in new[] { overH, barH }) if (!Native.SetWindowDisplayAffinity(h, 0x11)) Log.W("自分の窓を画面取得から外せません");
            Place(); if (quiet) Bar.Hide(); else box.Focus(); Bar.ShowActivated = false;
        }
        public IntPtr BarHandle { get { return barH; } }
        public void Toggle()
        {
            ghost = false; if (Bar.IsVisible && Bar.IsActive) { var e = Hand.External(); Bar.Hide(); if (!Hand.IsOwn(e)) Hand.Activate(e); }
            else { Hand.External(); Bar.Show(); Hand.Activate(barH); Bar.Activate(); box.Focus(); if (Typing != null) Typing(); }
        }
        public void SetMode(string s) { Post(() => modeText.Text = s); }

        // ---- IFace ----
        public void State(string s)
        {
            Post(() =>
            {
// 合意してから用件が終わるまでは、操作の合間(between)も同じ姿で出したままにする。出たり消えたりさせない
                state = s; bool run = s != "idle"; if (hideT == null) { hideT = new DispatcherTimer(); hideT.Tick += (x, y) => { hideT.Stop(); if (state == "between") State("idle"); else if (state == "idle" && ghost && !Bar.IsActive && box.Text == "") { ghost = false; Bar.Hide(); } }; }
                hideT.Stop(); if (run && !Bar.IsVisible) { ghost = true; Bar.Show(); } if (s == "between" || (!run && ghost)) { hideT.Interval = TimeSpan.FromSeconds(run ? 300 : 2.5); hideT.Start(); } halt.Visibility = run ? Visibility.Visible : Visibility.Collapsed; mode.Visibility = run ? Visibility.Collapsed : Visibility.Visible;
                dot.Fill = run ? Ai : Brushes.Transparent; dot.Stroke = run ? Ai : Frozen(0x77, 0x7B, 0x84); dot.Opacity = s == "yield" ? 0.4 : 1;
                hint.Text = Hint();
            });
        }
        // 見た目の確認用。画面は写さず、バーだけを画像にする
        public void Draw(string dir)
        {
            Action<string> save = n => { root.UpdateLayout(); Bar.UpdateLayout(); var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth * 2, (int)root.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32); var v = new DrawingVisual(); using (var c = v.RenderOpen()) { c.DrawRectangle(Frozen(0xD5, 0xDA, 0xE0), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); c.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); } b.Render(v); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using (var o = System.IO.File.Create(System.IO.Path.Combine(dir, n + ".png"))) e.Save(o); };
foreach (var n in L.Names)
            {
                L.Set(n[0]); Relabel(); modeText.Text = L.T("fast"); state = "idle"; hint.Text = Hint(); dot.Fill = Brushes.Transparent; dot.Stroke = Frozen(0x77, 0x7B, 0x84); ask.Visibility = halt.Visibility = Visibility.Collapsed; mode.Visibility = Visibility.Visible; stat.Text = ""; save("bar-idle-" + n[0]);
                dot.Fill = dot.Stroke = Ai; halt.Visibility = Visibility.Visible; mode.Visibility = Visibility.Collapsed; state = "act"; hint.Text = Hint(); stat.Text = L.Sec(620); save("bar-run-" + n[0]);
                hint.Text = L.T("fix"); askText.Text = L.T("plan") + L.T("demo") + "\n" + L.T("firm") + L.T("demoFirm"); ask.Visibility = Visibility.Visible; save("bar-ask-" + n[0]);
            }
        }
        public void Stat(string s) { Post(() => stat.Text = s); }
        public void Say(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            Post(() =>
            {
                slipText.Text = s; slip.Visibility = Visibility.Visible; slip.Measure(new Size(640, 900));
                double x = Bar.Left + Rim, y = Bar.Top + Rim - slip.DesiredSize.Height - 10; if (y < 10) y = Bar.Top + Bar.ActualHeight - Rim + 10;
                Canvas.SetLeft(slip, x); Canvas.SetTop(slip, y); Panel.SetZIndex(slip, 9);
                slipT.Stop(); slipT.Interval = TimeSpan.FromSeconds(Math.Min(30, 5 + s.Length * 0.12)); slipT.Start();
            });
        }
        volatile int answer; volatile bool asking; double askedAt; public string Fix { get; private set; }
        // light は、利用者が自分のバーから頼み、取り消せない操作も無いとき。Enter だけで進められる
        public bool Confirm(string what, Func<bool> stop, bool light)
        {
            answer = 0; Fix = null; asking = true;
            Post(() => { askText.Text = what; ask.Visibility = Visibility.Visible; hint.Text = L.T("fix"); askedAt = Eye.Now; Bar.Show(); Hand.Activate(barH); Bar.Activate(); (light ? yes : no).Focus(); });
            while (answer == 0 && !stop()) Thread.Sleep(15);
            asking = false; bool ok = answer == 1; var done = new ManualResetEventSlim();
            Post(() => { ask.Visibility = Visibility.Collapsed; done.Set(); }); done.Wait(500); Hand.LeaveOwn(); return ok;
        }
        public void ClearMarks() { Post(() => { foreach (var m in marks) ink.Children.Remove(m); marks.Clear(); }); }

        // 朱の書き込み。筆のように線の太さを変えた輪郭で描く
        public void Mark(string kind, DRect a, DPoint b, string label)
        {
            Post(() =>
            {
                var c = new List<Point>(); double lx, ly;
                if (kind == "circle")
                {
                    double cx = (a.X + a.Width / 2.0) / k, cy = (a.Y + a.Height / 2.0) / k, rx = Math.Max(26, a.Width / 2.0 / k + 14), ry = Math.Max(22, a.Height / 2.0 / k + 11);
                    for (int i = 0; i <= 64; i++) { double t = -2.2 + i / 64.0 * 6.75, g = 1 + 0.05 * Math.Sin(t * 1.7) + i * 0.0007; c.Add(new Point(cx + Math.Cos(t) * rx * g, cy + Math.Sin(t) * ry * g)); }
                    lx = cx + rx + 12; ly = cy - 16;
                }
                else
                {
                    var p = new Point(a.X / k, a.Y / k); var q = new Point(b.X / k, b.Y / k); var v = q - p; var nrm = new Vector(-v.Y, v.X) * 0.08;
                    for (int i = 0; i <= 30; i++) { double t = i / 30.0; c.Add(p + v * t + nrm * Math.Sin(t * Math.PI)); }
                    if (v.Length > 1) { v.Normalize(); var s1 = new List<Point> { q - v * 22 + new Vector(-v.Y, v.X) * 13, q, q - v * 22 - new Vector(-v.Y, v.X) * 13 }; Add(Brushed(s1, 6)); }
                    lx = p.X + 12; ly = p.Y + 8;
                }
                Add(Brushed(c, 7));
                if (!string.IsNullOrEmpty(label))
                {
                    var t = new Border { Background = Ao, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 5, 10, 6), MaxWidth = 320, Child = new TextBlock { Text = label, Foreground = Brushes.White, FontFamily = new FontFamily(L.Font), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap } };
                    t.Measure(new Size(320, 400)); if (lx + t.DesiredSize.Width > Over.Width - 8) lx = Math.Max(8, (kind == "circle" ? 2 * (a.X + a.Width / 2.0) / k - lx : lx) - t.DesiredSize.Width);
                    Canvas.SetLeft(t, lx); Canvas.SetTop(t, Math.Max(8, Math.Min(Over.Height - t.DesiredSize.Height - 8, ly))); Add(t);
                }
            });
        }
        void Add(UIElement e) { e.Opacity = 0; ink.Children.Add(e); marks.Add(e); e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140))); }
        static Path Brushed(List<Point> c, double w)
        {
            var l = new List<Point>(); var r = new List<Point>();
            for (int i = 0; i < c.Count; i++)
            {
                var d = c[Math.Min(c.Count - 1, i + 1)] - c[Math.Max(0, i - 1)]; if (d.Length < 0.01) continue; d.Normalize(); double t = (double)i / (c.Count - 1);
                double s = w / 2 * (0.45 + 0.75 * Math.Pow(Math.Sin(Math.PI * Math.Min(1, 0.18 + t * 0.8)), 0.8)); var n = new Vector(-d.Y, d.X) * s; l.Add(c[i] + n); r.Insert(0, c[i] - n);
            }
            l.AddRange(r); var g = new StreamGeometry { FillRule = FillRule.Nonzero }; using (var x = g.Open()) { x.BeginFigure(l[0], true, true); x.PolyLineTo(l.GetRange(1, l.Count - 1), true, true); } g.Freeze();
            return new Path { Data = g, Fill = Ao };
        }
        void Trail()
        {
            lock (pts) { double n = Eye.Now; pts.RemoveAll(p => n - p.Key > 260); var c = new PointCollection(); foreach (var p in pts) c.Add(p.Value); trail.Points = c; if (pts.Count == 0) fade.Stop(); }
        }
    }
}
