using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Kestrel
{
    public static class Log
    {
        static readonly System.Text.RegularExpressions.Regex Typed = new System.Text.RegularExpressions.Regex(@"(\[\s*""(?:type|clip)""\s*,\s*|\[\s*""fill""\s*,\s*(?:""(?:[^""\\]|\\.)*""|[\d.]+|\[[^\]]*\])\s*,\s*)""((?:[^""\\]|\\.)*)(?:""|$)");
        static readonly object gate = new object(); public static bool Echo; static string file;
        public static void Init(string dir) { Directory.CreateDirectory(dir); file = Path.Combine(dir, "kestrel.log"); try { if (File.Exists(file) && new FileInfo(file).Length > 2000000) File.Delete(file); } catch { } }
        public static void W(string s)
        {
            if (Ops.Only == null) s = Typed.Replace(s, m => m.Groups[1].Value + "\"…" + m.Groups[2].Length + "字\"");   // 打った文字は記録に残さない
            s = (Eye.Now / 1000).ToString("0.000") + " " + s;
            lock (gate) { try { if (file != null) File.AppendAllText(file, s + "\r\n"); } catch { } if (Echo) { Console.WriteLine(s); Console.Out.Flush(); } }
        }
    }

    // ログイン済みの Claude Code を常駐させ、指示を1行ずつ受け取る
    public class Brain : IDisposable
    {
        Process p; readonly object gate = new object();
        public Action<string> Line; public Action<string> End;   // End: null=正常, それ以外=エラー文
        public double SentAt, FirstMs, TotalMs; public int Turns; bool first; public bool Busy; public string Model, Usage;
        StringBuilder buf = new StringBuilder();
        static JavaScriptSerializer J() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

        public Brain(string model, string effort, string prompt, string dir)
        {
            Model = model; Directory.CreateDirectory(dir); string pf = Path.Combine(dir, "prompt.txt"); File.WriteAllText(pf, prompt, new UTF8Encoding(false));
            var si = new ProcessStartInfo("claude.exe", "-p --input-format stream-json --output-format stream-json --include-partial-messages --verbose --tools \"\" --strict-mcp-config --setting-sources \"\" --disable-slash-commands --no-session-persistence --model " + model + " --effort " + effort + " --system-prompt-file \"" + pf + "\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = dir };
            foreach (var k in new List<string>(System.Linq.Enumerable.Cast<string>(si.EnvironmentVariables.Keys))) if (k.StartsWith("claude", StringComparison.OrdinalIgnoreCase) && !k.Equals("claude_config_dir", StringComparison.OrdinalIgnoreCase)) si.EnvironmentVariables.Remove(k);
            if (model == "haiku") si.EnvironmentVariables["MAX_THINKING_TOKENS"] = Environment.GetEnvironmentVariable("HITOFUDE_THINK") ?? "0";   // 最速モードは考え込ませない
            p = Process.Start(si);
            new Thread(Read) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
            new Thread(() => { try { string s; while ((s = p.StandardError.ReadLine()) != null) Log.W("claude: " + s); } catch { } }) { IsBackground = true }.Start();
        }
        public bool Alive { get { try { return !p.HasExited; } catch { return false; } } }

        void Write(string json) { var b = Encoding.UTF8.GetBytes(json + "\n"); lock (gate) { p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.BaseStream.Flush(); } }
        public void Send(string text, params byte[][] images)
        {
            var sb = new StringBuilder("{\"type\":\"user\",\"message\":{\"role\":\"user\",\"content\":[");
            foreach (var i in images) if (i != null) sb.Append("{\"type\":\"image\",\"source\":{\"type\":\"base64\",\"media_type\":\"image/jpeg\",\"data\":\"").Append(Convert.ToBase64String(i)).Append("\"}},");
            sb.Append("{\"type\":\"text\",\"text\":").Append(J().Serialize(text)).Append("}]}}");
            buf.Clear(); first = true; Busy = true; Turns++; SentAt = Eye.Now; Write(sb.ToString());
        }
        public void Interrupt() { if (Busy) try { Write("{\"type\":\"control_request\",\"request_id\":\"i" + Turns + "\",\"request\":{\"subtype\":\"interrupt\"}}"); } catch { } }

        void Read()
        {
            try
            {
                string s; var js = J();
                while ((s = p.StandardOutput.ReadLine()) != null)
                {
                    if (s.Length == 0 || s[0] != '{') continue;
                    if (s.IndexOf("\"text_delta\"", StringComparison.Ordinal) < 0 && s.IndexOf("\"type\":\"result\"", StringComparison.Ordinal) < 0) continue;
                    var m = js.Deserialize<Dictionary<string, object>>(s); string type = m["type"] as string;
                    if (type == "stream_event")
                    {
                        var ev = m["event"] as Dictionary<string, object>; object d; if (ev == null || !ev.TryGetValue("delta", out d)) continue;
                        object t; if (!((Dictionary<string, object>)d).TryGetValue("text", out t)) continue;
                        if (first) { first = false; FirstMs = Eye.Now - SentAt; }
                        foreach (char c in (string)t) if (c == '\n') Flush(); else buf.Append(c);
                    }
                    else if (type == "result")
                    {
                        object us; if (m.TryGetValue("usage", out us)) { var u = (Dictionary<string, object>)us; object dt; int th = u.TryGetValue("output_tokens_details", out dt) && dt is Dictionary<string, object> ? Convert.ToInt32(((Dictionary<string, object>)dt)["thinking_tokens"]) : -1; Usage = "出力" + u["output_tokens"] + " 思考" + th + " 新規" + u["cache_creation_input_tokens"] + " 再利用" + u["cache_read_input_tokens"]; }
                        Flush(); TotalMs = Eye.Now - SentAt; Busy = false; object er, res, sub; string err = null;
                        m.TryGetValue("subtype", out sub);
                        if (m.TryGetValue("is_error", out er) && er is bool && (bool)er) { m.TryGetValue("result", out res); err = (res as string) ?? (sub as string) ?? "エラー"; }
                        if (End != null) End(err);
                    }
                }
            }
            catch (Exception e) { Log.W("brain: " + e.Message); }
            if (Busy) { Busy = false; if (End != null) End(L.T("gone")); }
        }
        void Flush() { string l = buf.ToString().Trim(); buf.Clear(); if (l.Length > 0 && Line != null) Line(l); }
        public void Dispose() { try { p.StandardInput.Close(); if (!p.WaitForExit(300)) p.Kill(); } catch { } }
    }
}
