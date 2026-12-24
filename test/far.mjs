// 離れた所からの返事(MCP の elicitation)の試験。バーは出るが、マウスは動かさない。使い方: node test/far.mjs
import {spawn} from 'node:child_process';
const p=spawn('./kestrel.exe',['--mcp','--lang','en','--pipe','kestrel.far.'+(process.argv[2]||'empty')],{stdio:['pipe','pipe','inherit'],env:{...process.env,CLAUDE_CONFIG_DIR:process.cwd()}});let b='',id=0,bad=0,onAsk=()=>{},gone=[];const w=new Map();
const send=m=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',...m})+'\n'),rpc=(method,params)=>new Promise(r=>{w.set(++id,r);send({id,method,params})}),wait=ms=>new Promise(r=>setTimeout(r,ms));
p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(m.method==='elicitation/create')onAsk(m);else if(m.method==='notifications/cancelled')gone.push(m.params.requestId);else if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
const T=(n,ok,x='')=>{console.log((ok?'○ ':'× ')+n,ok?'':x);if(!ok)bad++},call=async(name,a)=>{const r=(await rpc('tools/call',{name,arguments:a})).result;return {err:r.isError,t:r.content.map(c=>c.text||'').join('')}};
const plan={understanding:'Test of remote answers. Nothing will be operated.',irreversible:['Publish: a test'],answer:'Go ahead',approved:true},act=()=>call('act',{steps:[['wait',0.05]],view:'none'});
// 返事を1つ送り、合意の道具が ms 以内に終わるかを見る。終わらなければ、やめるを送って片づける
const go=async(reply,ms=1500)=>{let q;const asked=new Promise(r=>onAsk=m=>{q=m;r()}),done=call('agree',plan);await asked;await wait(300);const bogus=reply.bogus;send({id:bogus||q.id,...(reply.error?{error:reply.error}:{result:reply})});const r=await Promise.race([done,wait(ms).then(()=>null)]);return {q,r,done}};
await rpc('initialize',{protocolVersion:'2025-11-25',capabilities:{elicitation:{form:{}}},clientInfo:{name:'claude-code'}});send({method:'notifications/initialized'});
let x=await go({action:'accept',content:{answer:'Go ahead'},bogus:'ask-0'});T('番号が違う返事は無視する(道具の引数の approved も効かない)',x.r===null);
send({id:x.q.id,result:{action:'decline'}});x.r=await x.done;T('断ると始めない',x.r.err&&/declined/.test(x.r.t),x.r.t);T('断った後は操作できない',(await act()).err);
T('計画の全文と取り消せない操作が届く',x.q.params.message.includes(plan.understanding)&&x.q.params.message.includes('Publish: a test')&&x.q.params.requestedSchema.required[0]==='answer',JSON.stringify(x.q));
x=await go({action:'accept',content:{answer:'Cancel'}});T('「やめる」を選ぶと始めない',x.r?.err&&/declined/.test(x.r.t));
x=await go({action:'accept',content:{answer:'Go ahead',change:'use the other file'}});T('訂正は承認にならず、文が返る',x.r?.err&&x.r.t.includes('use the other file')&&(await act()).err,x.r?.t);
x=await go({action:'accept',content:{answer:'Go ahead'}});T('「進める」で合意になる',x.r&&!x.r.err,x.r?.t);let r=await act();T('合意の後は操作できる',!r.err,r.t);x=await go({action:'decline'});T('次の計画を断ると、前の合意も消える',x.r?.err&&(await act()).err);x=await go({action:'accept',content:{answer:'Go ahead'}});const pub=()=>call('act',{steps:[['confirm','Publish']],view:'none'});r=await pub();T('合意した取り消せない操作は通る',!r.err,r.t);
await call('agree',{finished:'done'});r=await pub();T('終わると、取り消せない操作の許しは消える',r.err,r.t);r=await act();T('終わった直後の続きは、元に戻せる操作だけ聞き直さない',!r.err,r.t);
// 承認とみなしてはいけない返事。どれもバーで待ち続ける。接続を切って終える
const v=process.argv[2]||'empty',R={empty:{action:'accept',content:{}},none:{action:'accept'},cancel:{action:'cancel'},error:{error:{code:-32601,message:'no'}},odd:{action:'accept',content:{answer:true}}}[v];
x=await go(R,2500);T('承認とみなさない返事: '+v,x.r===null,x.r?.t);
console.log(bad?'不合格 '+bad:'全部合格');p.stdin.end();setTimeout(()=>process.exit(bad),300);
