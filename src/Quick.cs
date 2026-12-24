using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Kestrel
{
    // 迷いようのない短い用件は、Claude を待たずに手元で済ませる。少しでも余分な言葉があれば何もせず Claude に任せる
    public static class Quick
    {
        const RegexOptions I = RegexOptions.IgnoreCase; const string End = "(して|する|してください|お願い|しといて)?[。!！]?$";
        static readonly string[][] Keys = {
            new[] { "^(元に戻(して|す)|取り消して|undo)$", "ctrl+z" }, new[] { "^(やり直して|やり直す|redo)$", "ctrl+y" }, new[] { "^(コピー|copy)" + End, "ctrl+c" }, new[] { "^(貼り付け(て)?|ペースト|paste)" + End, "ctrl+v" }, new[] { "^(全部選択|全選択|すべて選択|select all)" + End, "ctrl+a" },
            new[] { "^(新しいタブ|new tab)(を?(開いて|開く))?$", "ctrl+t" }, new[] { "^(次のタブ|next tab)(へ|に)?$", "ctrl+tab" }, new[] { "^(前のタブ|previous tab)(へ|に)?$", "ctrl+shift+tab" }, new[] { "^(ページを)?(再読み込み|更新|reload|refresh)" + End, "f5" },
            new[] { "^(一番下|最後|ページの下)(まで|へ|に)(スクロール|移動|行って)?" + End, "ctrl+end" }, new[] { "^(一番上|先頭|ページの上)(まで|へ|に)(戻って|スクロール|移動|行って)?" + End, "ctrl+home" }, new[] { "^(前のページ(へ|に)(戻って|戻る)|ブラウザで戻って|go back)$", "alt+left" } };

        public static List<object[]> Plan(string text, Ops o)
        {
            string s = text.Trim(); Match m; if (s.Length > 60) return null;
            foreach (var k in Keys) if (Regex.IsMatch(s, k[0], I)) return One("key", k[1]);
            m = Regex.Match(s, "^(もう少し|少し|もっと)?(上|下|左|右)(に|へ)?スクロール" + End); if (m.Success) return Scroll(m.Groups[2].Value == "上" ? "up" : m.Groups[2].Value == "下" ? "down" : m.Groups[2].Value == "左" ? "left" : "right", m.Groups[1].Value.EndsWith("少し") ? 2 : 6, o);
            m = Regex.Match(s, "^scroll (up|down|left|right)$", I); if (m.Success) return Scroll(m.Groups[1].Value.ToLowerInvariant(), 6, o);
            m = Regex.Match(s, "^(?:(.+?)を?(?:開いて|起動して|立ち上げて)|(?:open|launch) (.+))$", I);
            if (m.Success)
            {   // 名前がそのままアプリ名のときだけ。画面上のファイルやリンクのことかもしれないものは任せる
                string w = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim(), key, name; if (!Regex.IsMatch(w, "[、。,]|て$") && Hand.Resolve(w, out key, out name) && Reader.Norm(name) == Reader.Norm(Hand.Real(w))) return One("open", w); return null;
            }
            m = Regex.Match(s, "^(?:「(.+?)」|(.+?))(?:ボタン|リンク|タブ)?を(?:押して|クリックして|選んで)$"); if (!m.Success) m = Regex.Match(s, "^(?:click|press) (?:the )?(?:\"(.+?)\"|(.+?))(?: button| link)?$", I);
            if (m.Success)
            {
                string w = Reader.Norm(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value); if (w == "") return null; var hit = o.Reader.Look(500, false).Where(i => !i.Off && !i.Secret && Reader.Norm(i.Name) == w && !i.Kind.EndsWith("text")).ToList();
                if (hit.Count == 1) return new List<object[]> { new object[] { "click", hit[0].Name } };      // 同じ名前が2つあれば選ばない
            }
            return null;
        }
        static List<object[]> One(string op, string a) { return new List<object[]> { new object[] { op, a } }; }
        static List<object[]> Scroll(string d, int n, Ops o) { var f = o.Front(); return new List<object[]> { new object[] { "scroll", new object[] { (f.X + f.Width / 2) / o.Eye.Scale, (f.Y + f.Height / 2) / o.Eye.Scale }, d, n } }; }
    }
}
