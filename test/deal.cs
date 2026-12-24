// 合意の決まりごとを、画面を使わずに確かめる
using System;using System.Collections.Generic;using System.Drawing;
namespace Kestrel{ class Face:IFace{ public bool Yes;public string F,Seen;public int N;public bool Light;public void State(string s){}public void Say(string s){}public void Mark(string k,Rectangle a,Point b,string l){}public void ClearMarks(){}public bool Confirm(string w,Func<bool> s,bool light){N++;Seen=w;Light=light;return Yes;}public string Fix{get{return F;}}public void Stat(string s){}public bool Composing{get{return false;}}}
static class DealTest{ static int bad; static void T(string n,bool ok){Console.WriteLine((ok?"○ ":"× ")+n);if(!ok)bad++;} static string E(Action a){try{a();return "";}catch(Exception e){return e.GetType().Name+":"+e.Message;}}
[STAThread] static int Main(){ Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput(),new System.Text.UTF8Encoding(false)){AutoFlush=true}); var f=new Face(); var eye=new Eye{Hidden=Guard.HiddenRects,Quiet=Guard.Quiet}; var o=new Ops(eye,new Reader(eye),new Watcher(),f){Grants=new HashSet<string>()};
L.Set("ja"); T("合意の前は操作できない",E(()=>o.Do("key",new object[]{"key","f13"})).StartsWith("OpError:まだ解釈")&&E(()=>o.Do("clip",new object[]{"clip"})).StartsWith("OpError:まだ解釈"));
T("断られたら止まる",E(()=>o.Agree("a",new object[0])).StartsWith("Refused")&&o.Deal==null); f.F="宛先は佐藤さん"; T("訂正が返る",E(()=>o.Agree("a",new object[0])).StartsWith("Fixed:利用者の訂正: 宛先は佐藤さん")&&o.Deal==null);
f.F=null;f.Yes=true; T("種類の無い書き方は通さない",E(()=>o.Agree("a",new object[]{"送信する"})).StartsWith("OpError")&&o.Deal==null);
T("取り消せない操作に当たらない物は、見せるだけで許しを出さない",E(()=>o.Agree("a",new object[]{"掃除: 部屋"}))==""&&f.Seen.Contains("掃除: 部屋")&&o.Deal.Kinds.Count==0&&E(()=>o.Check(Guard.Click("送信"))).StartsWith("OpError"));
T("合意できる",E(()=>o.Agree("報告を送る",new object[]{"送信: 田中さんへ"}))==""&&f.Seen.Contains("田中さんへ")&&!f.Light); int n=f.N;
T("合意した送信は聞かずに通る",E(()=>o.Check(Guard.Click("送信")))==""&&E(()=>o.Check(Guard.Click("Send")))==""&&f.N==n);
foreach(var w in new[]{"削除","購入する","注文を確定する","予約を確定","投稿する","公開","同意する","ログイン","アンインストール","Delete","Buy now","送信して購入","すべて許可"}) T("合意に無い物は聞かずに見送る: "+w,E(()=>o.Check(Guard.Click(w))).StartsWith("OpError:合意に無い")&&f.N==n);
T("4言語の文がそろっている",L.Missing()==null);
foreach(var c in new[]{"en","ja","zh","ko"}){L.Set(c);foreach(var k in L.T("kinds").Split(new[]{", ","・","、"},StringSplitOptions.None)) if(Guard.Kinds(k).Count!=1) T("種類名を読めない: "+c+" "+k,false);} L.Set("ja");
foreach(var w in "发送 购买 立即支付 删除 发布 登录 允许 보내기 결제하기 삭제 게시 로그인 동의".Split(' ')) if(Guard.Click(w)==null||Guard.Kinds(Guard.Click(w)).Count==0) T("中国語・韓国語の危険なボタン: "+w,false);
T("コマンド入力も見送る",E(()=>o.Check("コマンド画面に入力します: dir")).StartsWith("OpError:合意に無い"));
foreach(var w in "送信 送る 投稿 公開 ツイート ポストする 返信する 購入 注文 支払 決済 振込 送金 申し込 申込 予約を確定 確定する 完全に削除 削除 消去 ごみ箱を空 初期化 フォーマット アンインストール 退会 解約 サインアウト ログアウト 同意 承認 許可 同期 サインイン ログイン 有効にする オンにする send post publish tweet reply buy purchase order pay checkout transfer delete remove erase discard format uninstall unsubscribe sync enable agree accept allow approve confirm submit".Split(' ')) if(Guard.Click(w)==null||Guard.Kinds(Guard.Click(w)).Count==0) T("種類が決まらない: "+w,false);
foreach(var w in new[]{"sign out","log out","sign in","log in","turn on"}) if(Guard.Kinds(Guard.Click(w)).Count==0) T("種類が決まらない: "+w,false);
foreach(var w in "同期 サインイン 同意 規約 プライバシー 削除 支払 購入 許可 送信 上書き 変更を破棄 sync consent terms privacy delete pay purchase permission overwrite discard".Split(' ')) if(Guard.Kinds("「"+w+"」に関する画面で「OK」を押します").Count==0) T("確認画面の種類が決まらない: "+w,false);
f.Yes=false; T("次の計画を断ると、前の合意も消える",E(()=>o.Agree("別の用件",new object[0])).StartsWith("Refused")&&o.Deal==null); f.Yes=true;
var b=new Ops(eye,o.Reader,o.Watch,f); b.Agree("開く",new object[0]); T("自分のバーで危険が無ければEnterで進める",f.Light); b.Agree("消す",new object[]{"削除: 下書き"}); T("取り消せない操作があればEnterでは進まない",!f.Light);
Console.WriteLine(bad==0?"全部合格":"不合格 "+bad); Environment.Exit(bad); return bad; } } }
