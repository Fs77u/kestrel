using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Kestrel
{
    // 長い文章(src/text)は、圧縮してexeに埋め込んである。形式は「名前 0 本文 0」の繰り返し
    static class Texts
    {
        static readonly Dictionary<string, string> all = Load();
        static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>();
            using (var r = new StreamReader(new DeflateStream(typeof(Texts).Assembly.GetManifestResourceStream("t"), CompressionMode.Decompress), Encoding.UTF8))
            { var p = r.ReadToEnd().Split('\0'); for (int i = 0; i + 1 < p.Length; i += 2) d[p[i]] = p[i + 1]; }
            return d;
        }
        public static string Get(string name) { return all[name]; }
    }
}
