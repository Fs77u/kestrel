using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;

namespace Kestrel
{
    public interface IFace
    {
        void State(string s); void Say(string s); void Mark(string kind, Rectangle a, Point b, string label); void ClearMarks();
        bool Confirm(string what, Func<bool> stop, bool light); string Fix { get; } void Stat(string s); bool Composing { get; }
    }

    // 見る→考える→動く を回す
    public class Pilot
    {
        public static readonly string Prompt = Texts.Get("prompt.txt");

        public readonly Eye Eye; public readonly Reader Reader; public readonly Watcher Watch; readonly IFace face; readonly string dir;
        public string Model = "haiku"; public int OpsDone; public bool Running; public bool Unattended;
        Brain brain; readonly object gate = new object();
        volatile bool stop, dropping; string steer; Thread th; Brain spare; public readonly Ops O; public string Result = ""; public bool Success; public static bool AlwaysFull;

        public Pilot(Eye e, Reader r, Watcher w, IFace f, string d) { Eye = e; Reader = r; Watch = w; face = f; dir = d; O = new Ops(e, r, w, f) { Halt = Halt }; w.Esc += Stop; }

        public void Warm()
        {
            lock (gate)
            {
                if (brain != null && brain.Alive && brain.Model == Model && tongue == L.Code) return; if (tongue != L.Code) lock (spareGate) { if (spare != null) spare.Dispose(); spare = null; }
                if (brain != null) brain.Dispose();
                var jit = Task.Run(() => { Eye.Hold(true); try { lock (Ops.Turn) { O.Forget(); O.Look("full", false, 1100); Eye.Area(0); O.Reader.ReadText(new Rectangle(0, 0, 200, 60)); O.Forget(); } } catch { } finally { Eye.Hold(false); } });   // 初回だけ遅い処理を、準備中に済ませておく
                brain = Start(Model); jit.Wait(3000);
            }
        }
        readonly object spareGate = new object();
        string tongue = "";
        Brain Start(string model)
        {
            tongue = L.Code;
            var b = new Brain(model, "low", Prompt + "\n- plan・say・ask・done と circle・arrow の説明は、必ず" + L.T("tongue") + "で書く。用件や画面が別の言語でも変えない。plan の種類名は次から選ぶ: " + L.T("kinds"), Path.Combine(dir, "work"));
            var ready = new ManualResetEventSlim(); b.End = x => { if (x != null) { Log.W("準備: " + x); face.Say(x); } ready.Set(); };
            b.Send("準備確認。[\"done\",\"\"] とだけ返す。"); ready.Wait(20000); Log.W("頭脳 準備 " + (int)b.TotalMs + "ms " + model); return b;
        }
        // 用件にある動作を、実際に行った操作と突き合わせる(完了の早合点を手元で見つける)
        string Missing(string goal)
        {
            string did = new JavaScriptSerializer().Serialize(O.Trace);
            foreach (var w in new[] { "登録", "保存", "送信", "削除", "検索", "追加" }) if (goal.Contains(w) && !did.Contains(w) && !O.Named.Contains(w) && !(w == "保存" && did.Contains("ctrl+s")) && !(w != "保存" && did.Contains("enter"))) return w;
            if (System.Text.RegularExpressions.Regex.IsMatch(goal, "に.{0,12}(入れて|入力|書いて|記入)") && O.Typed == 0) return "入力"; return null;
        }
        void End(string s) { Result = s; face.Say(s); }

        // 「覚えて:名前」で直前の成功を手順にし、次からは名前だけで Claude なしに再生する
        bool Instant(string text)
        {
            double t0 = Eye.Now; var steps = Quick.Plan(text, O); if (steps == null) return false; face.State("act"); Log.W("即時: " + text); string note = null; if (O.Grants == null) O.Deal = new Deal { Text = text, All = true };      // 書いてある操作そのものなので、解釈の余地がない
            try { foreach (var s in steps) { O.Yield(double.MaxValue); note = O.Do(Convert.ToString(s[0]), s); } }
            catch (Refused e) { End(L.T("undone", e.Message)); return true; }
            catch (OpError e) { Log.W("即時の失敗: " + e.Message); if (O.Grants == null) O.Deal = null; return false; }
            Success = true; double ms = Eye.Now - t0; Log.W(string.Format("完了 {0:0.00}秒 往復0 操作{1}", ms / 1000, steps.Count)); face.Stat(L.Sec(ms)); if (note != null) End(note); else Result = L.T("did"); return true;
        }
        bool Replay(string text)
        {
            var m = System.Text.RegularExpressions.Regex.Match(text, @"^(?:覚えて|remember|save as|记住|기억해?)\s*[::]\s*(.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) { if (O.Trace.Count == 0 || !O.Traceable) End(L.T("unlearn")); else { Recipes.Save(m.Groups[1].Value.Trim(), O.Trace.ToArray()); Success = true; End(L.T("learned", m.Groups[1].Value.Trim(), O.Trace.Count)); } return true; }
            var steps = Recipes.Get(text.Trim(), null); if (steps == null) return false; double t0 = Eye.Now; face.State("act"); Log.W("再生: " + text);
            try { if (O.Grants == null) { var risky = steps.Where(s => s.Length > 1 && s[1] is string && Convert.ToString(s[0]) == "click" && Guard.Click((string)s[1]) != null).SelectMany(s => Guard.Kinds((string)s[1]).Select(k => k + ": " + L.T("press", s[1]))).Distinct().ToArray(); if (risky.Length > 0) O.Agree(L.T("replay", text.Trim()), risky); else O.Deal = new Deal { Text = text }; }
                foreach (var s in steps) { if (Halt()) { End(L.T("stopped")); return true; } O.Yield(double.MaxValue); O.Do(Convert.ToString(s[0]), s); } }
            catch (Refused e) { End(L.T("undone", e.Message)); return true; }
            catch (OpError e) { Log.W("再生の失敗: " + e.Message); if (O.Grants == null) O.Deal = null; return false; }        // 画面が変わっていたら、Claude に引き継ぐ
            Success = true; Log.W(string.Format("完了 {0:0.00}秒 往復0 操作{1}", (Eye.Now - t0) / 1000, steps.Count)); End(L.T("didName", text.Trim())); return true;
        }
        // 入力中に先回りして部品を読んでおく
        public void Prefetch() { if (!Running) Task.Run(() => { Eye.Hold(true); try { Reader.Look(800, false); } catch { } finally { Eye.Hold(false); } }); }

        public void Tell(string text)
        {
            if (Running) { steer = text; dropping = true; Log.W("割り込み: " + text); var b = brain; if (b != null) b.Interrupt(); return; }
            Running = true; stop = false; steer = null; Success = false; Result = "";
            th = new Thread(() => { try { lock (Ops.Turn) { O.Unattended = Unattended; if (O.Grants == null) O.Deal = null; O.Limit(true); Ops.ToTest(); O.Gate(Hand.External()); if (!Replay(text) && !Instant(text)) Drive(text); } } catch (Exception e) { Log.W("停止: " + e); Result = L.T("crash", e.Message); face.Say(Result); } finally { O.Limit(false); Running = false; face.State(O.Grants != null && O.Deal != null ? "between" : "idle"); } }) { IsBackground = true, Name = "pilot" };
            th.SetApartmentState(ApartmentState.MTA); th.Start();
        }
        public void Stop() { if (!Running) return; stop = true; dropping = true; if (brain != null) brain.Interrupt(); Log.W("停止要求"); }
        public void Quit() { if (brain != null) brain.Dispose(); if (spare != null) spare.Dispose(); }
        public void Join() { while (Running) Thread.Sleep(10); }
        bool Halt() { return stop || steer != null; }

        void SendView(string head, bool film, string mode)
        {
            var v = O.Look(mode, film, mode == "full" ? 1100 : 450); brain.Send(head + "\n" + v.Text, v.Images.Select(i => i.Jpg).ToArray());
        }

        void Drive(string goal)
        {
            double t0 = Eye.Now; OpsDone = 0; face.ClearMarks(); face.State("think"); Log.W("用件: " + goal);
            if (brain == null || !brain.Alive || brain.Model != Model || tongue != L.Code || brain.Turns > 60) { if (brain != null) { brain.Dispose(); brain = null; } Warm(); }
            O.Forget(); O.Trace.Clear(); O.Named = ""; O.Typed = 0; O.Traceable = true; bool refused = false, look = false, bad = false; string head = "新しい用件: " + goal + "\n(用件に答えが書いてある分は、まだ見えない次の画面の選択肢も名前で最後まで先に書く。最後は look ではなく check か done。" + L.T("nudge") + ")"; int stuck = 0; bool doubted = false, scolded = false, replan = O.Deal == null, asked = false; var tried = new List<string>(); 
            for (int turn = 1; turn <= 60; turn++)
            {
                if (Guard.PrivateFront()) { End(L.T("private")); return; }
                var box = new BlockingCollection<string>(); string error = null; dropping = false;
                brain.Line = l => { if (!dropping) try { box.Add(l); } catch { } }; brain.End = e => { error = e; box.CompleteAdding(); };
                SendView(head, look, turn == 1 || bad || AlwaysFull ? "full" : "auto"); bad = false; int ok = 0; string fail = null, final = null; look = false; double userAt = Watch.LastUser; var told = new StringBuilder(); int opsAt = OpsDone; bool passed = false;
                foreach (var line in box.GetConsumingEnumerable())
                {
                    if (Halt() || fail != null) continue;
                    object[] op; try { op = new JavaScriptSerializer().Deserialize<object[]>(line); } catch { op = null; }
                    if (op == null || op.Length == 0 || !(op[0] is string)) { Log.W("読めない行: " + line); if (line.StartsWith("[")) { fail = "JSONとして読めない行: " + line; dropping = true; brain.Interrupt(); } continue; }
                    O.Yield(double.MaxValue);
                    if (Halt()) continue;
                    if (Watch.LastUser > userAt) { Log.W("  本人の操作を検知"); fail = "利用者がいったん自分で操作した。聞き返さず、今の画面から用件の残りを続ける"; dropping = true; brain.Interrupt(); continue; }
                    double a = Eye.Now; string name = (string)op[0]; face.State("act");
                    try
                    {
                        if (name == "plan")
                        {
                            if (!replan) { ok++; continue; } object firm = op.Length > 2 ? op[2] : null; string all = string.Join("\n", (Ops.Arr(firm) ?? new object[0]).Select(Convert.ToString));
                            var gone = Guard.Kinds(goal).Where(k => !Guard.Kinds(all).Contains(k)).ToList(); if (gone.Count > 0 && !asked) { asked = true; Log.W("解釈の差し戻し: " + string.Join(",", gone)); told.Append("用件に「" + string.Join("・", gone) + "」に当たる言葉があるのに、plan の3つ目に無い。行うなら足し、行わないならそのまま plan から書き直す"); ok++; dropping = true; brain.Interrupt(); break; }
                            O.Agree(op.Length > 1 ? Convert.ToString(op[1]) : "", firm); replan = false; ok++; userAt = Eye.Now + 800; continue;      // 返事をした手がマウスから離れるまでは、割り込みと数えない
                        }
                        if (name == "look") { look = false; Log.W("続き: " + (op.Length > 1 ? op[1] : "")); told.Append("残り: ").Append(op.Length > 1 ? op[1] : ""); ok++; dropping = true; brain.Interrupt(); break; }
                        if (name == "check")
                        {   // うまくいった印が画面に出ていれば、Claude に見せ直さずに終える
                            string bad1 = O.Complaint(), proof = null; bool saw = turn > 1 && OpsDone == opsAt;      // この応答で何も操作していなければ、Claude が届いた画面を見て判断している
                            if (bad1 == null && !saw) { proof = O.Proof(4000); if (proof == null && O.Deal != null && O.Deal.Kinds.Count == 0 && O.LastOp != "drag" && Eye.AnyChange(O.Acted) && !O.Halt()) proof = "(文字の印は無いが、画面が変わりエラーも無い)"; } else if (saw && bad1 == null) proof = "(届いた画面で判断)";
                            Log.W("手元の確認: " + (proof ?? (bad1 != null ? "エラー " + bad1 : "印なし"))); if (proof != null) { name = "done"; passed = true; }
                            else { told.Append(bad1 != null ? "操作の後の画面に「" + bad1 + "」と出ている。原因を直して続ける" : "うまくいった印の文字は手元では見つからなかった。届いた画面で判断する"); ok++; dropping = true; brain.Interrupt(); break; }
                        }
                        if (name == "done" && !doubted && O.LastOp == "click" && O.Acted > 0) { double w = Eye.Now; while (!Eye.AnyChange(O.Acted) && Eye.Now - w < 350) Thread.Sleep(8); if (!Eye.AnyChange(O.Acted)) { doubted = true; Log.W("差し戻し: 変化なし"); told.Append("最後のクリックの後、画面は何も変わっていない。届いた画面を見て、本当に済んだかを確かめる"); ok++; dropping = true; brain.Interrupt(); break; } }
                        // 押した結果として出た文字にエラーがあれば、完了とは認めない
                        if (name == "done" && !scolded && !passed && O.Acted > 0) { string er = O.Complaint(); if (er != null) { scolded = doubted = true; Log.W("差し戻し: エラー表示 " + er); told.Append("done と書いたが、操作の後の画面に「").Append(er).Append("」と出ている。原因を直して続け、直せなければ ask"); ok++; dropping = true; brain.Interrupt(); break; } }
                        if (name == "done" && !doubted) { string miss = Missing(goal); if (miss != null) { doubted = true; Log.W("差し戻し: " + miss + " / " + op[op.Length - 1]); told.Append("done と書いたが、用件の「").Append(miss).Append("」に当たる操作がまだ見当たらない。残っていれば続け、本当に済んでいれば done だけ書く"); ok++; dropping = true; brain.Interrupt(); break; } }
                        if (name == "done" || name == "ask") { final = op.Length > 1 ? Convert.ToString(op[1]) : ""; Log.W(name + ": " + final); break; }
                        string note = O.Do(name, op); if (note != null) told.Append(note).Append('\n');
                        ok++; if (name != "say" && name != "when") OpsDone++;
                        Log.W(string.Format("  {0:0}ms +{1:0}ms {2}{3}", a - brain.SentAt, Eye.Now - a, line, O.LastName != null ? " 〈" + O.LastName + "〉" : ""));
                        if (name == "zoom" || name == "watch") { look = true; dropping = true; brain.Interrupt(); break; }   // 見る前に答えさせない
                    }
                    catch (Refused e) { fail = e.Message; refused = true; dropping = true; brain.Interrupt(); }
                    catch (Fixed e) { fail = e.Message; Log.W("  " + fail); dropping = true; brain.Interrupt(); }
                    catch (OpError e) { fail = line + " → " + e.Message; Log.W("  失敗 " + fail); dropping = true; brain.Interrupt(); }
                }
                if (fail != null && brain.Model == "haiku" && spare == null && !refused && !fail.Contains("予告")) Task.Run(() => { lock (spareGate) if (spare == null) spare = Start("sonnet"); });   // 詰まりそうなら交代要員を起こしておく
                foreach (var _ in box.GetConsumingEnumerable()) { }     // 打ち切り後の残りを読み捨てる
                face.Stat(L.Sec(brain.FirstMs));
                Log.W(string.Format("往復{0} 初動{1:0}ms 全体{2:0}ms 実行{3} {4}", turn, brain.FirstMs, brain.TotalMs, ok, brain.Usage));
                if (stop) { End(L.T("stopped")); return; }
                if (refused) { Log.W("不許可で終了: " + fail); End(L.T("undone", fail)); return; }
                if (steer != null) { head = "利用者の追加指示(これを優先): " + steer; steer = null; replan |= O.Grants == null; asked = true; head += "\n目的や取り消せない操作が変わるなら、最初に plan を書き直す。変わらないなら plan は書かない"; Log.W(head); face.State("think"); continue; }
                if (error != null && fail == null) { Log.W("エラー: " + error); End(error); return; }
                if (final != null) { Success = !final.EndsWith("?") && !final.EndsWith("？"); End(final); Log.W(string.Format("完了 {0:0.00}秒 往復{1} 操作{2}", (Eye.Now - t0) / 1000, turn, OpsDone)); return; }
                if (ok == 0 && fail == null) { End(L.T("empty")); return; }
                if (fail != null && !fail.StartsWith("利用者")) { stuck++; tried.Add(fail); } else if (ok > 0) stuck = 0;
                if (stuck == 2 && brain.Model == "haiku")
                {   // 詰まったら賢いモデルに交代する
                    Log.W("交代: sonnet"); face.State("think"); var old = brain; lock (spareGate) { brain = spare ?? Start("sonnet"); spare = null; } old.Dispose(); O.Forget();
                    head = "用件: " + goal + "\n途中まで進めたが、次の失敗で詰まった。別の方法で続ける:\n" + string.Join("\n", tried); fail = null; Eye.Settle(110, 800, Halt); continue;
                }
                face.State("think"); if (!look) { Eye.Settle(110, 1500, Halt); O.Ready(O.Acted); }
                bad = fail != null; head = fail != null ? "失敗: " + fail + "\n(残りは捨てた。成功" + ok + "件)" : "実行済み" + ok + "件"; if (told.Length > 0) head += "\n" + told;
            }
            End(L.T("limit"));
        }
    }
}
