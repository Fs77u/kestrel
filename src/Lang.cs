using System;
using System.Collections.Generic;
using System.Linq;

namespace Kestrel
{
    // 利用者の目に触れる言葉。標準は英語で、バーの右端から切り替える
    public static class L
    {
        public static string Code = "en"; static readonly string[] Codes = { "en", "ja", "zh", "ko" };
        public static readonly string[][] Names = { new[] { "en", "English" }, new[] { "ja", "日本語" }, new[] { "zh", "简体中文" }, new[] { "ko", "한국어" } };
        public static void Set(string c) { Code = Array.IndexOf(Codes, c) >= 0 ? c : "en"; }
        public static string Short { get { return Code == "ja" ? "日本語" : Code == "zh" ? "中文" : Code == "ko" ? "한국어" : "EN"; } }
        public static string Font { get { return "Segoe UI Variable Text, Segoe UI, " + (Code == "zh" ? "Microsoft YaHei UI, Yu Gothic UI" : Code == "ko" ? "Malgun Gothic, Yu Gothic UI" : "Yu Gothic UI, Microsoft YaHei UI, Malgun Gothic"); } }
        public static string Sec(double ms) { return (ms / 1000).ToString("0.00") + (Code == "ja" ? "秒" : Code == "zh" ? " 秒" : Code == "ko" ? "초" : " s"); }
        // 1行に 名前・英語・日本語・中国語・韓国語 をタブで区切って並べてある
        static readonly Dictionary<string, string[]> D = Texts.Get("lang.txt").Split('\n').Where(x => x != "").Select(x => x.Replace("\\n", "\n").Split('\t')).ToDictionary(x => x[0], x => x.Skip(1).ToArray());
        public static string T(string key, params object[] a) { string s = D[key][Array.IndexOf(Codes, Code)]; return a.Length == 0 ? s : string.Format(s, a); }
        public static string Missing() { foreach (var x in D) { if (x.Value.Length != 4) return x.Key; foreach (var v in x.Value) if (string.IsNullOrWhiteSpace(v)) return x.Key; } return null; }
    }
}
