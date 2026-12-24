using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Kestrel
{
    // Claude のチャットや Claude Code から呼ばれる入口。
    // 呼ばれるたびに起動する --mcp は中継だけを行い、目・手・確認画面は常駐している1つの本体を共有する
    public static class Mcp
    {
        public static string PipeName = "kestrel." + WindowsIdentity.GetCurrent().User.Value;
        static readonly UTF8Encoding U8 = new UTF8Encoding(false);

        public static int Relay(string exe, string extra)
        {
            NamedPipeClientStream p = null;
            for (int i = 0; i < 60; i++)
            {
                p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous); try { p.Connect(i == 0 ? 200 : 400); break; } catch { p.Dispose(); p = null; }
                if (i == 0) Process.Start(new ProcessStartInfo(exe, "--tray " + extra) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); else Thread.Sleep(100);
            }
            if (p == null) return 1; var over = new ManualResetEventSlim();
            Action<Stream, Stream> pump = (a, b) => { var t = new Thread(() => { var buf = new byte[65536]; try { int n; while ((n = a.Read(buf, 0, buf.Length)) > 0) { b.Write(buf, 0, n); b.Flush(); } } catch { } over.Set(); }) { IsBackground = true }; t.Start(); };
            pump(Console.OpenStandardInput(), p); pump(p, Console.OpenStandardOutput()); over.Wait(); Thread.Sleep(50); return 0;
        }

        // Claude Code の PostToolUse フックから呼ばれる。利用者がチャットの質問で選んだ返事のうち、Kestrel の質問への物だけを本体へ渡す
        public static int Answer()
        {
            try
            {
                string s = new StreamReader(Console.OpenStandardInput(), U8).ReadToEnd(); if (!Directory.GetFiles(@"\\.\pipe\").Any(x => x.EndsWith("\\" + PipeName))) return 0;      // 動いていなければ何もしない。照合は本体が行い、合わない物は捨てる
                using (var p = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut)) { p.Connect(500); var j = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; var b = U8.GetBytes(j.Serialize(O("jsonrpc", "2.0", "id", 1, "method", "kestrel/answer", "params", j.DeserializeObject(s))) + "\n"); p.Write(b, 0, b.Length); p.Flush(); new StreamReader(p, U8).ReadLine(); }
            }
            catch { }
            return 0;
        }
        // フックが設定に入っているときだけ、チャットの質問を使う
        static bool Hooked()
        {
            try { string d = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR"); if (string.IsNullOrEmpty(d)) d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude"); string t = File.ReadAllText(Path.Combine(d, "settings.json")); return t.Contains("AskUserQuestion") && t.Contains("--answer") && t.IndexOf("kestrel", StringComparison.OrdinalIgnoreCase) >= 0; } catch { return false; }
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int c, IntPtr[] info, int size, out int len);
        // 返事を運べるのは、Claude Code が直接起動した自分自身だけ。シェルから呼んだ物は使わない
        static bool FromClaude(Stream io)
        {
            try
            {
                uint pid; int n; if (!GetNamedPipeClientProcessId(((NamedPipeServerStream)io).SafePipeHandle.DangerousGetHandle(), out pid)) return false; var c = Process.GetProcessById((int)pid); if (!string.Equals(c.MainModule.FileName, Process.GetCurrentProcess().MainModule.FileName, StringComparison.OrdinalIgnoreCase)) return false;
                var i = new IntPtr[6]; if (NtQueryInformationProcess(c.Handle, 0, i, IntPtr.Size * 6, out n) != 0) return false; var up = Process.GetProcessById(i[5].ToInt32()); Log.W("返事の運び手: " + up.ProcessName); return up.StartTime <= c.StartTime && up.ProcessName.Equals("claude", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) { Log.W("返事の運び手が分からない: " + e.Message); return false; }
        }
        static bool Heard(Dictionary<string, object> ps)
        {
            Func<object, string, object> g = (x, k) => { var d = x as Dictionary<string, object>; object r; return d != null && d.TryGetValue(k, out r) ? r : null; };
            if (Convert.ToString(g(ps, "hook_event_name")) != "PostToolUse" || Convert.ToString(g(ps, "tool_name")) != "AskUserQuestion") return false; object inp = g(ps, "tool_input"), res = g(ps, "tool_response"); bool any = false;
            foreach (var q in Ops.Arr(g(inp, "questions")) ?? new object[0])
            {
                string t = Convert.ToString(g(q, "question")); var a = g(g(res, "answers"), t) ?? g(g(inp, "answers"), t); var note = g(g(g(res, "annotations"), t), "notes"); var ls = (Ops.Arr(g(q, "options")) ?? new object[0]).Select(x => Convert.ToString(g(x, "label"))).ToArray();
                bool hit = false; List<Session> all; lock (live) all = live.ToList(); foreach (var s in all) if (s.Heard(t, ls, Convert.ToString(a), Convert.ToString(note))) hit = true;
                if (hit) any = true; else Ops.Stray(t, ls, Convert.ToString(a), Convert.ToString(note));
            }
            return any;
        }

        static readonly List<Session> live = new List<Session>();
        public static void StopAll() { lock (live) foreach (var s in live) s.Stop(); }
        // 外から頼まれた用件の途中でバーに書かれた文は、その用件への追加指示として渡す
        public static bool Tell(string t) { lock (live) foreach (var s in live) if (s.Take(t)) return true; return false; }
        public static void Serve(Pilot pilot, IFace face, string dir, bool unattended)
        {
            pilot.Watch.Esc += StopAll;
            new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        var sec = new PipeSecurity(); sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));   // 本人だけ
                        var p = new NamedPipeServerStream(PipeName, PipeDirection.InOut, 16, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, sec); p.WaitForConnection();
                        var s = new Session(p, pilot, face, dir, unattended); lock (live) live.Add(s); new Thread(() => { s.Loop(); lock (live) live.Remove(s); }) { IsBackground = true }.Start();
                    }
                    catch (Exception e) { Log.W("接続口: " + e.Message); Thread.Sleep(1000); }
                }
            }) { IsBackground = true, Name = "mcp" }.Start();
        }

        static readonly string Steps = Texts.Get("steps.txt");
        static readonly string Intro = Texts.Get("intro.txt");
        const string Fin = "これで用件が全部済む見込みの操作に付ける、結果の一言。画面の値を読んで答えるだけの用件なら「表示を読んで答えます」のように書く。うまくいけば合意も終わり、終わりを知らせる呼び出しが要らない。続きが要ると分かったら、そのまま act を続けてよい";

        static Dictionary<string, object> O(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
        static Dictionary<string, object> P(string type, string desc) { return O("type", type, "description", desc); }
        static object Arrays(string desc) { return O("type", "array", "description", desc, "items", O("type", "array", "items", O())); }
        static object Tool(string name, string title, string desc, bool ro, string[] req, params object[] props) { return O("name", name, "title", title, "description", desc, "inputSchema", O("type", "object", "properties", O(props), "required", req), "annotations", O("title", title, "readOnlyHint", ro, "destructiveHint", !ro, "openWorldHint", !ro)); }
        static readonly object[] Tools = {
            Tool("look", "画面を見る", "今の画面の画像・部品一覧(番号つき)・直前からの動きを返す。2回目以降は変化した所だけを原寸で返す。window を付けると、隠れている窓も前に出さずに写す。", true, new string[0],
                "full", P("boolean", "true なら変化だけでなく全体を返す"), "watch", P("number", "この秒数だけ見続け、動きをコマ割りで返す(動画・アニメ用)"), "zoom", O("type", "array", "items", O("type", "number"), "description", "[x,y,幅,高さ] を拡大した画像も返す"), "window", P("string", "背面で見る窓の番号か題名の一部。\"list\" で窓の一覧"), "find", P("string", "部品名にこの文字を含む物だけを一覧にする"), "display", P("string", "見る画面。DISPLAY2 など。auto で主画面"), "save", P("boolean", "画像をファイルにも保存して場所を返す")),
            Tool("act", "操作する", Steps, false, new[] { "steps" }, "steps", Arrays("操作の並び。例 [[\"open\",\"メモ帳\"],[\"type\",\"こんにちは\"]]"), "window", P("string", "付けると窓を前に出さずに操作する。使えるのは click(左) fill type key(単独) scroll wait と [\"menu\",[\"ファイル\",\"保存\"]]"), "view", O("type", "string", "enum", new[] { "auto", "full", "none" }, "description", "操作後に返す画面。auto は変化した所だけ"), "finished", P("string", Fin)),
            Tool("reflex", "反射で動く", "規則を渡すと、PC側が毎コマ判定してその場で動く。ゲーム、動く標的、出た瞬間に押す物に使う。前面の窓の中だけで働き、利用者が触るか窓が変わると止まる。条件: {\"color\":\"#00ff00\",\"in\":[x,y,幅,高さ],\"min\":面積} {\"text\":\"文字\",\"in\":[..]} {\"moving\":true,\"in\":[..]} {\"not\":条件}。操作: [\"click\",\"match\"] [\"key\",\"space\"] [\"drag\",\"match\",[x,y]]。match は当たった物の中心。", false, new[] { "rules" },
                "rules", O("type", "array", "description", "[{\"if\":[条件],\"do\":操作,\"cooldown\":ミリ秒}]", "items", O("type", "object")), "until", O("type", "object", "description", "この条件を満たしたら終わる"), "ms", P("number", "上限ミリ秒(既定20000)"), "max", P("number", "動く回数の上限")),
            Tool("task", "丸ごと任せる", "用件を文章で渡すと、Kestrelの速い操作役(Claude Haiku。詰まると Sonnet)が画面を見ながら最後まで進め、結果を返す。利用者の Claude の利用枠を使う。goal を省くと進行中の用件の続きを待つ。", false, new string[0], "goal", P("string", "用件。必要な値や条件はすべて書く"), "model", O("type", "string", "enum", new[] { "haiku", "sonnet" }), "wait", P("number", "待つ秒数(既定45)。過ぎたら途中経過を返す")),
            Tool("recipe", "手順を覚える", "決まった手順を名前で覚え、Claude を通さずに再生する。steps は act と同じ形で、相手は番号や座標ではなく名前で指す。{宛名} のように書いた所は run のとき with で埋める。", false, new[] { "do" }, "do", O("type", "string", "enum", new[] { "list", "save", "run", "delete" }), "name", P("string", "手順の名前"), "steps", Arrays("save で覚える手順"), "with", O("type", "object", "description", "run で埋める値")),
            Tool("agree", "解釈を共有して始める", "新しい用件の最初に1回だけ呼ぶ。用件をどう受け取り、何をするかを利用者に見せて合意を得る。steps に最初の操作を書いておけば、合意が出た瞬間に続けて実行し、その結果の画面が返る。違えば利用者がその場で直した文が返るので、直してもう一度呼ぶ。合意の後は途中の確認が出ない。同じ用件の途中では呼ばない。チャットで尋ねるよう返ったら、その質問をそのまま出し、返事の後に何も付けずに agree を呼ぶ。", false, new string[0], "understanding", P("string", "利用者の言葉での解釈。何をして、どうなれば終わりか。50字くらいの1文で。迷った点があるときだけ、どちらに決めたかを足す"), "irreversible", O("type", "array", "items", O("type", "string"), "description", "行う予定の取り消せない操作を「種類: 内容」で全部。種類は " + Guard.KindList + "(英語なら " + Guard.KindListEn + ")。例 [\"送信: 田中さんへ見積書を添付して\"]。無ければ []"),
                "steps", Arrays("合意が出たら続けて実行する操作。書き方は act の steps と同じ。見てから決めようとせず、用件の最後(保存や、答えの出る画面)まで見当で書き切る。名前が少し違っても、メニューの奥にあっても、手元で探して押す。外れたらそこで止まり、今の画面が返る。画面は必ず返るので look は書かない。ショートカットは ctrl+s のような確かな物だけにし、モードやメニューの項目は名前で指す(名前の違いは手元で直せるが、キーの違いは別の事が起きる)。相手は名前で指す(番号と座標はまだ使えない。絵を描く所は [\"drag\",\"キャンバス\",[30,30],[70,70]] のように、部品の中の割合で指す)。アプリがまだ開いていなければ [\"open\",…]、開いていれば [\"focus\",…] から始める。例 [[\"open\",\"メモ帳\"],[\"type\",\"こんにちは\"],[\"key\",\"ctrl+s\"]]"), "finished", P("string", "steps で用件が全部済む見込みのときに付ける、結果の一言(act の finished と同じ)。understanding を書かずにこれだけを渡すと、用件が済んだ合図になる"), "bar", P("boolean", "true ならチャットではなくPCのバーで尋ねる")),
        };

        public class Session
        {
            readonly Stream io; readonly Pilot pilot; readonly IFace face; readonly string dir; readonly Ops o; readonly Back back; readonly object wr = new object(); volatile bool stop, closed; string running;
            static JavaScriptSerializer J() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 100 }; }
            public Session(Stream s, Pilot p, IFace f, string d, bool unattended) { io = s; pilot = p; face = f; dir = d; o = new Ops(p.Eye, p.Reader, p.Watch, f) { Grants = new HashSet<string>(), Halt = () => stop || closed, Unattended = unattended }; back = new Back(o); }
            public bool Heard(string q, string[] ls, string a, string note) { return o.Heard(q, ls, a, note); }
            string extra; bool halted; Deal last; double lastAt; Dictionary<string, object> pend;       // last: 済んだと知らされたばかりの用件の合意。pend: チャットの返事を待っている agree
            public void Stop() { stop = true; last = null; if (o.Deal != null) { o.Deal = null; halted = true; face.State("idle"); } }
            public bool Take(string t) { if (o.Deal == null) return false; extra = (extra == null ? "" : extra + " / ") + t; stop = true; return true; }
            void Send(object m) { var b = U8.GetBytes(J().Serialize(m) + "\n"); try { lock (wr) { io.Write(b, 0, b.Length); io.Flush(); } } catch { closed = true; } }
            public void Loop()
            {
                Log.W("接続"); try
                {
                    using (var r = new StreamReader(io, U8)) { string l; while ((l = r.ReadLine()) != null) { if (l.Trim() == "") continue; Dictionary<string, object> m; try { m = J().Deserialize<Dictionary<string, object>>(l); } catch { Send(O("jsonrpc", "2.0", "id", null, "error", O("code", -32700, "message", "parse error"))); continue; } Handle(m); } }
                }
                catch (Exception e) { Log.W("接続の終わり: " + e.Message); }
                closed = true; if (o.Deal != null) { o.Deal = null; face.State("idle"); } if (Eye.Org != System.Drawing.Point.Empty) try { o.Do("display", new object[] { "display", "auto" }); } catch { } if (Hand.Held) try { Hand.Button(false); } catch { } Log.W("切断");
            }
            // MCP の elicitation。道具の引数ではなく接続先の画面で利用者本人に尋ねるので、Claude が承認を名乗ることはできない
            readonly Dictionary<string, Far> asks = new Dictionary<string, Far>();
            Far Ask(string q)
            {
                string id = "ask-" + Guid.NewGuid().ToString("N"), go = L.T("go"), no = L.T("cancel"); var f = new Far(); lock (asks) asks[id] = f;
                f.Drop = () => { bool open; lock (asks) open = asks.Remove(id); if (open) Send(O("jsonrpc", "2.0", "method", "notifications/cancelled", "params", O("requestId", id))); };
                Send(O("jsonrpc", "2.0", "id", id, "method", "elicitation/create", "params", O("mode", "form", "message", q, "requestedSchema", O("type", "object", "properties",
                    O("answer", O("type", "string", "title", "Kestrel", "enum", new[] { go, no }), "change", O("type", "string", "title", L.T("change"))), "required", new[] { "answer" })))); return f;
            }
            void Answer(string id, Dictionary<string, object> m)
            {
                Far f; lock (asks) { if (!asks.TryGetValue(id, out f)) return; asks.Remove(id); } object v; var r = m.TryGetValue("result", out v) ? v as Dictionary<string, object> : null; string act = r == null ? "" : S(r, "action");
                if (act == "decline") { f.Said = true; return; } var c = act == "accept" && r.TryGetValue("content", out v) ? v as Dictionary<string, object> : null; string a = c == null ? "" : S(c, "answer"), fix = c == null ? "" : S(c, "change").Trim();
                if (a == L.T("cancel")) f.Said = true; else if (a != L.T("go")) { f.Lost = true; Log.W("離れた所では尋ねられなかった: " + (act == "" ? "エラー" : act)); }      // 閉じただけ・中身の無い返事は、承認とみなさずバーで待つ
                else { if (fix != "") f.Fix = fix; else f.Yes = true; f.Said = true; }
            }
            void Handle(Dictionary<string, object> m)
            {
                object id, mt, v; m.TryGetValue("id", out id); m.TryGetValue("method", out mt); var ps = m.TryGetValue("params", out v) && v is Dictionary<string, object> ? (Dictionary<string, object>)v : new Dictionary<string, object>();
                if (mt == null && (m.ContainsKey("result") || m.ContainsKey("error"))) { Answer(Convert.ToString(id), m); return; }
                Action<object> reply = x => Send(O("jsonrpc", "2.0", "id", id, "result", x));
                switch (mt as string)
                {
                    case "initialize":
                        object ci; string who = ps.TryGetValue("clientInfo", out ci) && ci is Dictionary<string, object> && ((Dictionary<string, object>)ci).ContainsKey("name") ? Convert.ToString(((Dictionary<string, object>)ci)["name"]) : ""; o.Who = who.IndexOf("code", StringComparison.OrdinalIgnoreCase) >= 0 ? "Claude Code" : "Claude"; if (o.Who == "Claude Code" || who.StartsWith("local-agent-mode", StringComparison.OrdinalIgnoreCase)) o.ByChat = Hooked;      // デスクトップアプリの Code タブは、道具をアプリ経由の別名でつなぐことがある
                        Log.W("相手: " + who);
                        if (ps.TryGetValue("capabilities", out v) && v is Dictionary<string, object> && ((Dictionary<string, object>)v).ContainsKey("elicitation")) o.Abroad = Ask;
                        reply(O("protocolVersion", ps.TryGetValue("protocolVersion", out v) ? v : "2025-06-18", "capabilities", O("tools", O()), "serverInfo", O("name", "kestrel", "title", "Kestrel", "version", "2.0.0"), "instructions", Intro)); break;
                    case "ping": reply(O()); break;
                    case "kestrel/answer": reply(O("ok", FromClaude(io) && Mcp.Heard(ps))); break;
                    case "tools/list": reply(O("tools", Tools)); break;
                    case "notifications/cancelled": object rid; if (ps.TryGetValue("requestId", out rid) && Convert.ToString(rid) == running) { stop = true; if (pilot.Running && pilot.O.Grants == o.Grants) pilot.Stop(); } break;
                    case "tools/call": new Thread(() => Call(id, ps, reply)) { IsBackground = true }.Start(); break;
                    default: if (id != null) Send(O("jsonrpc", "2.0", "id", id, "error", O("code", -32601, "message", "unknown method"))); break;
                }
            }
            void Call(object id, Dictionary<string, object> ps, Action<object> reply)
            {
                object v, token = null; string name = ps.TryGetValue("name", out v) ? Convert.ToString(v) : ""; var a = ps.TryGetValue("arguments", out v) && v is Dictionary<string, object> ? (Dictionary<string, object>)v : new Dictionary<string, object>();
                if (ps.TryGetValue("_meta", out v) && v is Dictionary<string, object>) ((Dictionary<string, object>)v).TryGetValue("progressToken", out token);
                var text = new StringBuilder(); var shots = new List<Shot>(); bool err = false, got = false; int beat = 0; double t0 = Eye.Now;
                var tick = token == null ? null : new Timer(_ => Send(O("jsonrpc", "2.0", "method", "notifications/progress", "params", O("progressToken", token, "progress", ++beat))), null, 8000, 8000);
                try
                {
                    if (name == "task") { Task(a, text, ref err); return; }
                    if (!(got = Monitor.TryEnter(Ops.Turn, 30000))) throw new OpError("別の操作が実行中。少し待ってから試す"); running = Convert.ToString(id); stop = false; o.Limit(true); face.State(name == "look" || name == "agree" ? "think" : "act");
                    if (Guard.PrivateFront() && name != "agree") throw new OpError("見せない設定のアプリが前面にある。利用者に閉じてもらう");
                    if (o.Deal != null && Eye.Now - o.Deal.Used > 1800000) o.Deal = null;       // 30分使わなければ、次は新しい用件とみなす
                    
                    // 済んだはずの用件に続きがあったら、すぐ後なら聞き直さずに続けられる。利用者が次の用件を頼むより短い間だけ。取り消せない操作の許しは引き継がない
                    if (o.Deal == null && last != null && !halted && (name == "act" || name == "look" || name == "reflex") && Eye.Now - lastAt < 30000) { Log.W("用件の続き"); o.Deal = new Deal { Text = last.Text }; } last = null;
                    if (halted && name != "agree") throw new OpError("利用者が止めた。続けてよいかは、利用者に聞いてから agree で確かめる"); if (o.Deal != null) o.Deal.Used = Eye.Now; else if (name != "agree" && !(name == "recipe" && S(a, "do") != "run")) throw new OpError("先に agree で、用件をどう受け取ったかを利用者に見せる。まだ何もしていない");
                    switch (name)
                    {
                        case "look": Look(a, text, shots); break;
                        case "act": string end = S(a, "finished"); if (end != "" && !Any(a, "steps")) { Over(end, text); break; } err = !Act(a, text, shots); if (end != "") { if (err) text.Append("\n途中で止まったので、用件はまだ終えていない"); else Over(end, text); } break;
                        case "reflex": var d = new Dictionary<string, object>(a); err = !Run(new List<object[]> { new object[] { "reflex", d } }, null, text); Show("auto", text, shots); break;
                        case "recipe": Recipe(a, text, shots, ref err); break;
                        case "agree": Agree(a, text, shots); break;
                        default: throw new OpError("知らない道具: " + name);
                    }
                }
                catch (Later e) { text.Append(e.Message); }
                catch (Refused e) { err = true; text.Append(e.Message).Append("。別の方法で同じことを試みず、利用者に確かめる"); }
                catch (OpError e) { err = true; text.Append("失敗: ").Append(e.Message); }
                catch (Exception e) { err = true; Log.W(name + ": " + e); text.Append("失敗: ").Append(e.Message); }
                finally
                {
                    if (tick != null) tick.Dispose(); if (got) { o.Limit(false); running = null; Monitor.Exit(Ops.Turn); face.State(o.Deal != null && !closed ? "between" : "idle"); } if (extra != null) { text.Append("\n利用者の追加指示(これを優先): ").Append(extra); extra = null; }
                    var c = new List<object>(); if (text.Length > 0) c.Add(O("type", "text", "text", text.ToString())); foreach (var s in shots) c.Add(O("type", "image", "data", Convert.ToBase64String(s.Jpg), "mimeType", "image/jpeg"));
                    reply(O("content", c, "isError", err)); Log.W(string.Format("道具 {0} {1:0}ms 画像{2} {3}KB{4}", name, Eye.Now - t0, shots.Count, shots.Sum(s => s.Jpg.Length) / 1024, err ? " 失敗" : ""));
                }
            }
            static bool Any(Dictionary<string, object> a, string k) { object v; var l = a.TryGetValue(k, out v) ? Ops.Arr(v) : null; return l != null && l.Length > 0; }
            void Over(string say, StringBuilder text) { last = o.Deal; lastAt = Eye.Now; o.Deal = null; face.Say(say); text.Append(text.Length > 0 ? "\n" : "").Append("用件を終えた。画像を一目見ておかしな所がなければ、確かめ直さずに1〜2文で答える"); }
            // 画面を見る前でも、相手を取り違えようのない操作か。だめなら訳を返す
            static string Unseen(object[] s)
            {
                string n = Convert.ToString(s[0]); if (!System.Text.RegularExpressions.Regex.IsMatch(n, "^(open|focus|click|fill|type|key|scroll|drag|move|when|wait|expect|say|shot|clip)$")) return n + " は画面を見てから行う";
                var d = s.Length > 1 ? s[1] as Dictionary<string, object> : null; bool at = d != null ? d.ContainsKey("at") || d.ContainsKey("change") : (n == "click" || n == "fill" || n == "scroll" || n == "move" || n == "drag") && !(n == "drag" && s.Length == 4 && s[1] is string) && s.Skip(1).Take(n == "drag" ? 2 : 1).Any(q => !(q is string) && !(Ops.Arr(q) != null && Ops.Arr(q).Length == 3 && Ops.Arr(q)[0] is string)); return at ? "番号と座標は画面を見てから使う" : null;
            }
            // 解釈への合意を得て、一緒に書かれていた最初の操作をそのまま続ける。合意が出るまでは何もしない
            void Agree(Dictionary<string, object> a, StringBuilder text, List<Shot> shots)
            {
                halted = false; if (S(a, "understanding").Trim() == "" && S(a, "finished") == "" && pend != null) { bool bar = B(a, "bar"); a = new Dictionary<string, object>(pend); if (bar) a["bar"] = true; }      // チャットの返事を受け取った後
                string plan = S(a, "understanding").Trim(), end = S(a, "finished"), why = null; if (plan == "" && end != "") { Over(end, text); return; }
                object firm; a.TryGetValue("irreversible", out firm); var all = Any(a, "steps") ? Steps(a["steps"]) : new List<object[]>(); while (all.Count > 0 && "look".Equals(all[all.Count - 1][0])) all.RemoveAt(all.Count - 1); pend = null; try { o.Agree(plan, firm, B(a, "bar")); } catch (Later) { pend = a; throw; }
                text.Append("合意した。この用件の間は確認が出ない。最後まで進める\n"); bool ok = true; var go = new List<object[]>();
                try
                {
                    string head = all.Count > 0 ? Convert.ToString(all[0][0]) : ""; bool led = head == "open" || head == "focus", aimed = led || o.Aim(plan);
                    foreach (var s in all) { why = aimed ? Unseen(s) : "前にある窓が用件の相手か確かめられない。focus か open で相手を決める"; if (why != null) break; go.Add(s); }
                    if (go.Count > 0) { o.Blind = 2; try { ok = Run(go, null, text); } catch (Refused e) { ok = false; text.Append(e.Message); } finally { o.Blind = 0; } text.Append('\n'); Rest(go, ok); }
                    if (ok && why != null) text.Append((go.Count + 1) + "番目からは行っていない(" + why + ")\n");
                    var t = new StringBuilder(); try { Look(new Dictionary<string, object> { { "full", true } }, t, shots); } finally { text.Append("今の画面(look は要らない):\n").Append(t); }
                }
                catch (OpError e) { ok = false; text.Append(e.Message); }
                if (end != "") { if (ok && why == null && go.Count > 0) Over(end, text); else text.Append("\n用件はまだ終えていない。続きを行う"); }
            }
            static bool B(Dictionary<string, object> a, string k) { object v; return a.TryGetValue(k, out v) && v is bool && (bool)v; }
            static string S(Dictionary<string, object> a, string k) { object v; return a.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : ""; }
            void Fore() { if (o.Target != IntPtr.Zero && Native.IsWindow(o.Target) && Ops.AppKey(Hand.External()) == "claude") Hand.Activate(o.Target); }
            void Show(string mode, StringBuilder text, List<Shot> shots, bool film = false) { var v = o.Look(mode, film, 1100); if (text.Length > 0) text.Append('\n'); text.Append(v.Text); shots.AddRange(v.Images); }

            void Look(Dictionary<string, object> a, StringBuilder text, List<Shot> shots)
            {
                string w = S(a, "window"), f = S(a, "find"); if (w == "list") { text.Append("窓(番号 アプリ 題名):\n").Append(Back.List(o)); return; }
                if (w != "") { var v = back.Look(back.Pick(w)); text.Append(Filter(v.Text, f)); shots.AddRange(v.Images); Keep(a, text, shots); return; }
                if (S(a, "display") != "") text.Append(o.Do("display", new object[] { "display", S(a, "display") })); Fore();
                var fg = Hand.External(); if (!o.Shown(fg) && (o.Target == IntPtr.Zero || !Native.IsWindow(o.Target)) && Ops.AppKey(fg) != "claude" && Ops.AppKey(fg) != "explorer") o.Gate(fg); if (o.Shown(fg)) o.Target = fg;
                object z; bool film = false; if (a.TryGetValue("watch", out z) && Ops.Num(z)) { o.Do("watch", new object[] { "watch", z }); film = true; } if (a.TryGetValue("zoom", out z) && Ops.Arr(z) != null) o.Do("zoom", new object[] { "zoom", z });
                var t = new StringBuilder(); Show(B(a, "full") || f != "" ? "full" : "auto", t, shots, film); if (text.Length > 0) text.Append('\n'); text.Append(Filter(t.ToString(), f));
                if (o.Grants.Count == 0) text.Append("\n黒い所は、まだ使っていないアプリ。act の open / focus で相手を出せば見える"); Keep(a, text, shots);
            }
            static string Filter(string s, string f) { if (f == "") return s; int i = s.IndexOf("\n部品"); if (i < 0) return s; var l = s.Substring(i + 1).Split('\n'); return s.Substring(0, i + 1) + l[0] + "\n" + string.Join("\n", l.Skip(1).Where(x => Reader.Same(x, f))); }
            void Keep(Dictionary<string, object> a, StringBuilder text, List<Shot> shots) { if (!B(a, "save")) return; string d = Path.Combine(dir, "work", "shots"); Directory.CreateDirectory(d); int n = 0; foreach (var s in shots) { string p = Path.Combine(d, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + ++n + ".jpg"); File.WriteAllBytes(p, s.Jpg); text.Append("\n保存: ").Append(p); } }

            // 並んだ操作を実行する。全部済めば true
            bool Run(List<object[]> steps, Back b, StringBuilder text)
            {
                int n = 0; double t0 = Eye.Now, user = o.Watch.LastUser;
                foreach (var s in steps)
                {
                    string js = J().Serialize(s); if (js.Length > 160) js = js.Substring(0, 160) + "…"; n++;
                    if (o.Halt()) { text.Append("利用者が止めた。" + (n - 1) + "/" + steps.Count + " まで実行"); return false; }
                    if (b == null) { if (!o.Yield(15000)) { text.Append("利用者が操作中のため待ったが空かなかった。" + (n - 1) + "/" + steps.Count + " まで実行"); return false; } if (n > 1 && o.Watch.LastUser > user) { text.Append("途中で利用者が自分で操作した。" + (n - 1) + "/" + steps.Count + " まで実行。今の画面を見て続ける"); return false; } face.State("act"); }
                    try { double a = Eye.Now; string op = s.Length > 0 ? Convert.ToString(s[0]) : ""; o.Next = b == null && o.Blind > 0 ? steps.Skip(n).Take(2).Where(q => q.Length == 2 && q[1] is string && Convert.ToString(q[0]) == "click").Select(q => (string)q[1]).ToArray() : null; if (b == null && o.Blind == 2 && op != "open" && op != "focus") o.Before(op == "click" || op == "fill"); string note = b != null ? b.Do(op, s) : o.Do(op, s); if (o.Blind == 2 && op != "open" && op != "focus") o.Blind = 1; Log.W(string.Format("  +{0:0}ms {1}{2}", Eye.Now - a, js, o.LastName != null ? " 〈" + o.LastName + "〉" : "")); if (note != null) text.Append(note).Append('\n'); user = o.Watch.LastUser; }
                    catch (OpError e)
                    {
                        string past = b == null && o.Blind > 0 && e.Message.StartsWith("見つからない") ? Guess(steps, n - 1) : null; if (past != null) { text.Append("「" + s[1] + "」という物は無かった。続きは「" + past + "」の中にあったので進めた\n"); Log.W("  飛ばした " + js + " → " + past); continue; }
                        text.Append("実行 " + (n - 1) + "/" + steps.Count + "。" + n + "番目 " + js + " で失敗: " + e.Message); Log.W("  失敗 " + js + " " + e.Message); return false;
                    }
                    catch (Refused e) { text.Append("実行 " + (n - 1) + "/" + steps.Count + "。"); throw e; }
                }
                text.Append(string.Format("実行 {0}/{0} {1:0.00}秒", n, (Eye.Now - t0) / 1000)); return true;
            }
            // 見る前に当て推量で書いた「開くボタン」が無かったとき、続きの物がどのメニューの中かを返す
            string Guess(List<object[]> l, int i)
            {
                Func<int, string> at = k => k < l.Count && l[k].Length == 2 && Convert.ToString(l[k][0]) == "click" ? l[k][1] as string : null; string x = at(i); return x == null ? null : o.Past(x, at(i + 1), at(i + 2));
            }
            static List<object[]> Steps(object v) { var l = Ops.Arr(v); if (l == null || l.Length == 0) throw new OpError("steps が空"); if (l[0] is string) l = new object[] { v }; while (l.Length > 1 && Ops.Arr(l[l.Length - 1]) != null && Ops.Arr(l[l.Length - 1]).Length == 1 && "look".Equals(Ops.Arr(l[l.Length - 1])[0])) l = l.Take(l.Length - 1).ToArray();      // 画面はどのみち返る
                return l.Select(x => { var q = Ops.Arr(x); if (q == null || q.Length == 0) throw new OpError("1つの操作は [\"click\",…] のような配列"); return q; }).ToList(); }
            // 操作の結果が出そろうまで待つ
            void Rest(List<object[]> st, bool ok)
            {
                double t = Eye.Now, t1; bool sure = ok && Convert.ToString(st[st.Count - 1][0]) == "expect"; if (ok) o.Stir(400); pilot.Eye.Settle(sure ? 50 : 125, sure ? 300 : ok && o.Landed ? 180 : 1500, o.Halt); t1 = Eye.Now; if (ok && !sure) { o.Ready(o.Acted); o.Arrive(); } Log.W(string.Format("  収まり {0:0}ms 読み込みの確かめ {1:0}ms", t1 - t, Eye.Now - t1)); if (Ops.Only != null && t1 - t > 150) Log.W("  変化: " + pilot.Eye.Recent(t));
            }
            bool Act(Dictionary<string, object> a, StringBuilder text, List<Shot> shots)
            {
                object v; a.TryGetValue("steps", out v); var st = Steps(v); string w = S(a, "window"), view = S(a, "view");
                if (w != "") { var h = back.Pick(w); bool r = Run(st, back, text); if (view != "none") { Thread.Sleep(120); if (Native.IsWindow(h)) { var x = back.Look(h); text.Append('\n').Append(x.Text); shots.AddRange(x.Images); } } return r; }
                bool film = st.Any(s => (string)s[0] == "watch"), ok = Run(st, null, text); Rest(st, ok); if (view != "none" || !ok) Show(view == "full" ? "full" : "auto", text, shots, film); return ok;
            }
            void Recipe(Dictionary<string, object> a, StringBuilder text, List<Shot> shots, ref bool err)
            {
                string d = S(a, "do"), n = S(a, "name"); object v; if (d == "list") { text.Append(Recipes.List()); return; } if (n == "") throw new OpError("name が要る");
                if (d == "delete") { text.Append(Recipes.Delete(n) ? "消した: " + n : "ない: " + n); return; }
                if (d == "save") { a.TryGetValue("steps", out v); var st = Steps(v); foreach (var s in st) if ((string)s[0] == "click" || (string)s[0] == "fill") if (s.Length < 2 || !(s[1] is string)) throw new OpError("覚える手順では、相手を番号や座標ではなく名前で指す"); Recipes.Save(n, st.ToArray()); text.Append("覚えた: " + n); return; }
                a.TryGetValue("with", out v); var r = Recipes.Get(n, v as Dictionary<string, object>); if (r == null) throw new OpError("その手順はない: " + n + "\n" + Recipes.List()); err = !Run(r, null, text); pilot.Eye.Settle(110, 1500, o.Halt); Show("auto", text, shots);
            }
            void Task(Dictionary<string, object> a, StringBuilder text, ref bool err)
            {
                string g = S(a, "goal"), m = S(a, "model"); object v; double wait = a.TryGetValue("wait", out v) && Ops.Num(v) ? Math.Min(600, Convert.ToDouble(v)) : 45; bool mine = pilot.Running && pilot.O.Grants == o.Grants;
                if (g == "" && !mine) { text.Append(pilot.O.Grants == o.Grants ? "終わっている: " + pilot.Result : "進行中の用件はない"); return; }
                if (g != "")
                {
                    if (o.Deal == null) throw new OpError("先に agree で、用件をどう受け取ったかを利用者に見せる。まだ何もしていない");
                    if (pilot.Running && !mine) throw new OpError("利用者のバーから頼まれた別の用件が進行中"); if (!mine) { pilot.O.Grants = o.Grants; pilot.O.Deal = o.Deal; pilot.O.Target = o.Target; pilot.O.Who = o.Who; Fore(); } string keep = pilot.Model; if (m != "") pilot.Model = m; pilot.Tell(g);
                    if (m != "" && m != keep) ThreadPool.QueueUserWorkItem(_ => { pilot.Join(); pilot.Model = keep; });
                }
                double t = Eye.Now; while (pilot.Running && Eye.Now - t < wait * 1000 && !closed) Thread.Sleep(15); if (pilot.Running) { text.Append("進行中(" + pilot.O.Done() + "手まで)。goal を省いてもう一度呼ぶと続きを待つ"); return; }
                o.Target = pilot.O.Target; o.Forget(); err = !pilot.Success; text.Append(pilot.Result);
            }
        }
    }
}
