// アプリを開いた直後の入力が抜けないかの試験。電卓を毎回閉じて開き直す。使い方: node test/cold.mjs [exe] [回数]。電卓は終わると閉じる
import {spawn,execSync} from 'node:child_process';import path from 'node:path';
const exe=path.resolve(process.argv[2]||'kestrel.exe'),n=+(process.argv[3]||8),p=spawn(exe,['--mcp','--test','--only','電卓','--lang','ja','--pipe','kestrel.cold.'+process.pid],{stdio:['pipe','pipe','inherit']});let b='',id=0,ok=0,quiet=0;const w=new Map(),ms=[];
const send=m=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',...m})+'\n'),rpc=(method,params)=>new Promise(r=>{w.set(++id,r);send({id,method,params})}),wait=t=>new Promise(r=>setTimeout(r,t));
p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
const call=async(name,a)=>{const r=(await rpc('tools/call',{name,arguments:a})).result;return {err:r.isError,t:r.content.map(c=>c.text||'').join('')}},close=()=>{try{execSync('taskkill /im CalculatorApp.exe /f',{stdio:'ignore'})}catch{}};
await rpc('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'claude-code'}});send({method:'notifications/initialized'});
for(let k=0;k<n;k++){
  close();await wait(1200);const t=Date.now(),r=await call('agree',{understanding:'電卓で 1234×5678 を計算します',irreversible:[],steps:[['open','電卓'],['type','1234*5678=']]});ms.push(Date.now()-t);await wait(700);
  const s=await call('look',{full:true}),hit=/7,006,652/.test(s.t);if(hit)ok++;else if(!/変わらなかった/.test(r.t))quiet++;console.log((hit?'○':'×')+' '+ms.at(-1)+'ms '+(hit?'':r.t.split('\n').slice(0,4).join(' / ')));await call('agree',{finished:'済み'});
}
close();console.log(`入った ${ok}/${n}  黙って抜けた ${quiet}  中央値 ${ms.sort((a,b)=>a-b)[n>>1]}ms`);p.kill();process.exit(ok===n?0:1);
