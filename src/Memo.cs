using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Kestrel
{
    // Claude に見せた画面の控え。文字・部品・値・位置・見た目がすべて同じかを、手元で比べるために使う
    public class Sight
    {
        public string Parts; public int[] Ids; public Task<HashSet<string>> Lines; public Task<int[]> Look; public Rectangle Win, Focus, Under; public bool Moving;
        const int B = 8;
        // 小さな升ごとの平均色。輪郭のごくわずかな揺れは同じとみなし、文字や印の違いは見分ける
        public static int[] Tiles(byte[] px, int w, Rectangle r)
        {
            int nx = (r.Width + B - 1) / B, ny = (r.Height + B - 1) / B; var h = new int[nx * ny * 3]; var n = new int[nx * ny];
            for (int y = 0; y < r.Height; y++) { int p = ((r.Y + y) * w + r.X) * 4, row = y / B * nx; for (int x = 0; x < r.Width; x++, p += 4) { int k = row + x / B; n[k]++; k *= 3; h[k] += px[p]; h[k + 1] += px[p + 1]; h[k + 2] += px[p + 2]; } }
            for (int k = 0; k < h.Length; k++) h[k] = h[k] * 16 / n[k / 3]; return h;
        }
        // 違う所を返す。同じなら null
        public string Differs(Sight o)
        {
            if (Moving || o.Moving) return "動いている"; if (Win != o.Win) return "窓の位置"; if (Parts != o.Parts) { var pa = Parts.Split('\n'); var pb = o.Parts.Split('\n'); int j = 0; while (j < pa.Length && j < pb.Length && pa[j] == pb[j]) j++; return "部品 " + (j < pa.Length ? pa[j] : "-") + " → " + (j < pb.Length ? pb[j] : "-"); }
            if (!Lines.Wait(500) || !o.Lines.Wait(500) || !Lines.Result.SetEquals(o.Lines.Result)) return "文字";
            var a = Look.Result; var b = o.Look.Result; if (a.Length != b.Length) return "大きさ"; int nx = (Win.Width + B - 1) / B; var skip = new[] { Focus, Under, o.Under }.Where(r => !r.IsEmpty).Select(r => Rectangle.Inflate(r, 3, 3)).ToArray();
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 48) { var c = new Rectangle(Win.X + i / 3 % nx * B, Win.Y + i / 3 / nx * B, B, B); if (!skip.Any(r => r.IntersectsWith(c))) return "見た目 " + c.Location; }     // 点滅する縦棒のある入力欄と、載ると色が変わるマウスの下の部品だけは、見た目を比べない(文字と値は比べてある)
            return null;
        }
    }

    // うまくいった用件の答えを覚え、同じ用件で画面もまったく同じときだけ、Claude に聞かずに使う。ディスクには書かない
    public class Memo
    {
        public class Step { public Sight Seen; public List<object[]> Lines = new List<object[]>(); }
        class Entry { public List<Step> Steps; public DateTime Day; public double At; }
        readonly Dictionary<string, Entry> all = new Dictionary<string, Entry>();
        // 日時や会話の流れで意味が変わる用件は覚えない
        static readonly Regex Shifty = new Regex("今|昨日|明日|明後日|本日|来週|先週|来月|先月|現在|最新|次|前|さっき|先ほど|それ|これ|あれ|その|この|あの|同じ|もう一|もう1|また|続き|やり直|戻|元に|貼り付|コピー|クリップ|添付|ファイル|(?<![a-z])(now|today|yesterday|tomorrow|next|previous|last|latest|current|it|that|this|those|these|same|again|continue|undo|redo|back|paste|copy|clipboard|attach\\w*|files?|upload)(?![a-z])|今天|昨天|明天|现在|最新|下一|上一|刚才|这|那|它|同样|再|继续|撤销|粘贴|复制|附件|文件|오늘|어제|내일|지금|최신|다음|이전|아까|그|이것|저것|같은|다시|계속|취소|붙여|복사|첨부|파일", RegexOptions.IgnoreCase);
        // 番号で相手を指す引数の位置。ここに無い命令を使った回は覚えない
        static readonly Dictionary<string, int[]> Known = new Dictionary<string, int[]> { { "plan", new int[0] }, { "say", new int[0] }, { "look", new int[0] }, { "check", new int[0] }, { "done", new int[0] }, { "wait", new int[0] }, { "expect", new int[0] }, { "key", new int[0] }, { "type", new int[0] }, { "click", new[] { 1 } }, { "fill", new[] { 1 } }, { "scroll", new[] { 1 } }, { "drag", new[] { 1, 2 } } };

        static string Key(string goal, string model) { return model + "|" + L.Code + "|" + goal.Trim(); }
        public static bool Fit(string goal) { return !Shifty.IsMatch(goal); }
        public List<Step> Get(string goal, string model) { Entry e; if (!all.TryGetValue(Key(goal, model), out e)) return null; if (e.Day != DateTime.Today || Eye.Now - e.At > 3600000) { all.Remove(Key(goal, model)); return null; } return e.Steps; }
        public void Drop(string goal, string model) { all.Remove(Key(goal, model)); }
        public void Put(string goal, string model, List<Step> steps) { if (all.Count >= 40) all.Remove(all.OrderBy(x => x.Value.At).First().Key); all[Key(goal, model)] = new Entry { Steps = steps, Day = DateTime.Today, At = Eye.Now }; Log.W("記憶: " + steps.Count + "画面"); }
        // 番号は開き直すと変わるので、一覧の何番目かに直して覚える。覚えられない命令なら false
        public static bool Keep(Step s, object[] op)
        {
            int[] at; if (!Known.TryGetValue(Convert.ToString(op[0]), out at) || (string)op[0] == "key" && op.Length > 1 && Regex.IsMatch(Convert.ToString(op[1]), @"^(ctrl|shift)\+(v|insert)$", RegexOptions.IgnoreCase)) return false;
            var c = (object[])op.Clone(); foreach (int i in at) if (c.Length > i && Ops.Num(c[i])) { int k = Array.IndexOf(s.Seen.Ids, Ops.I(c[i])); if (k < 0) return false; c[i] = new Ref { At = k }; }
            s.Lines.Add(c); return true;
        }
        class Ref { public int At; }
        public static string[] Play(Step s, Sight now) { var js = new JavaScriptSerializer(); return s.Lines.Select(l => js.Serialize(l.Select(x => x is Ref ? now.Ids[((Ref)x).At] : x).ToArray())).ToArray(); }
    }
}
