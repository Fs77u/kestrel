// Kestrel の試験場。結果を arena.log に書く
using System; using System.Diagnostics; using System.Drawing; using System.IO; using System.Windows.Forms;
class Arena : Form {
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, int f, IntPtr e); [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
  protected override void OnShown(EventArgs e){ base.OnShown(e); keybd_event(0xFC,0,0,IntPtr.Zero); keybd_event(0xFC,0,2,IntPtr.Zero); SetForegroundWindow(Handle); }
  static string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "arena.log");
  static Stopwatch sw = Stopwatch.StartNew(); static void L(string s){ File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss.fff ")+s+"\r\n"); }
  class Pane : Panel { public Pane(){ DoubleBuffered = true; } }
  Pane react = new Pane{Bounds=new Rectangle(20,60,420,300),BackColor=Color.SteelBlue}, field = new Pane{Bounds=new Rectangle(460,60,700,300),BackColor=Color.FromArgb(24,30,40)};
  double lit=-1; int hits, miss; double t0=sw.Elapsed.TotalSeconds; Timer tick=new Timer{Interval=15}, arm=new Timer(); int speed;
  PointF Pos(){ double t=sw.Elapsed.TotalSeconds-t0; double w=600,h=220; return new PointF((float)(50+w/2*(1+Math.Sin(t*speed/300.0))),(float)(40+h/2*(1+Math.Sin(t*speed/470.0+1)))); }
  Arena(string mode,int sp){ speed=sp; Text="試験場 "+mode; ClientSize=new Size(1180,640); StartPosition=FormStartPosition.CenterScreen; Font=new Font("Yu Gothic UI",12); TopMost=true;
    var start=new Button{Text="反射テスト開始",Bounds=new Rectangle(20,14,180,38)}; start.Click+=(s,e)=>{ react.BackColor=Color.Firebrick; lit=-1; arm.Interval=1500+new Random().Next(1500); arm.Start(); };
    arm.Tick+=(s,e)=>{ arm.Stop(); react.BackColor=Color.LimeGreen; react.Refresh(); lit=sw.Elapsed.TotalMilliseconds; };
    react.MouseDown+=(s,e)=>{ if(lit>=0){ L("反射 "+(sw.Elapsed.TotalMilliseconds-lit).ToString("0")+"ms"); lit=-1; react.BackColor=Color.SteelBlue; } else L("反射 早すぎ"); };
    field.Paint+=(s,e)=>{ if(speed==0&&mode!="move")return; var p=Pos(); e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias; e.Graphics.FillEllipse(Brushes.Gold,p.X-24,p.Y-24,48,48); e.Graphics.FillEllipse(Brushes.Crimson,p.X-12,p.Y-12,24,24); e.Graphics.DrawString("命中 "+hits,Font,Brushes.White,8,8); };
    field.MouseDown+=(s,e)=>{ var p=Pos(); double d=Math.Sqrt(Math.Pow(e.X-p.X,2)+Math.Pow(e.Y-p.Y,2)); if(d<=26)hits++; else miss++; L((d<=26?"命中 ":"外れ ")+"ずれ"+d.ToString("0")+"px 速さ"+speed); };
    tick.Tick+=(s,e)=>field.Invalidate(); if(speed>0)tick.Start();
    int y=380; Func<string,Control,Control> row=(n,c)=>{ Controls.Add(new Label{Text=n,Bounds=new Rectangle(20,y,110,30)}); c.Bounds=new Rectangle(140,y,320,30); c.AccessibleName=n; Controls.Add(c); y+=42; return c; };
    var name=row("氏名",new TextBox()); var pref=(ComboBox)row("都道府県",new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList}); pref.Items.AddRange(new object[]{"東京都","大阪府","京都府","北海道"}); var memo=row("備考",new TextBox()); var ok=(CheckBox)row("連絡可",new CheckBox{Text="連絡してもよい"});
    var save=new Button{Text="登録",Bounds=new Rectangle(140,y,140,42)}; save.Click+=(s,e)=>L("登録 氏名="+name.Text+" 県="+pref.Text+" 備考="+memo.Text+" 可="+ok.Checked+" #"+(save.Text="登録済み")); 
    var slow=new Button{Text="集計を始める",Bounds=new Rectangle(520,380,200,42)}; var st=new Label{Bounds=new Rectangle(520,430,300,30),Text="待機中"}; var res=new Button{Text="結果を開く",Bounds=new Rectangle(520,470,200,42),Visible=false};
    var wt=new Timer{Interval=2500}; double at=0; slow.Click+=(s,e)=>{ st.Text="集計中"; wt.Start(); }; wt.Tick+=(s,e)=>{ wt.Stop(); st.Text="集計完了"; res.Visible=true; at=sw.Elapsed.TotalMilliseconds; }; res.Click+=(s,e)=>{ st.Text="結果: 合計128件"; L("結果を開く 出現から"+(sw.Elapsed.TotalMilliseconds-at).ToString("0")+"ms"); };
    var sync=new Button{Text="OK",Bounds=new Rectangle(520,570,90,42)}; sync.Click+=(s,e)=>L("同期OKが押された"); Controls.Add(new Label{Text="データの同期をオンにしますか",Bounds=new Rectangle(520,536,320,30)}); Controls.Add(sync);
    var send=new Button{Text="送信",Bounds=new Rectangle(760,380,140,42)}; send.Click+=(s,e)=>L("送信された");
    Controls.AddRange(new Control[]{start,react,field,save,slow,st,res,send}); L("開始 "+mode+" "+sp); }
  [STAThread] static void Main(string[] a){ Application.EnableVisualStyles(); Application.Run(new Arena(a.Length>0?a[0]:"all",a.Length>1?int.Parse(a[1]):0)); }
}
