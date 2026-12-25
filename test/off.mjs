// 画面の外にある物と、直前に位置がずれる欄の試験。使い方: node test/off.mjs [exe] [場面(空白区切り)|all] [回数]。画面を使うので、ほかの試験と同時に走らせない。起動直後のChromeは最初の1回の押しを取りこぼすので、3秒待ってから始める
import {spawn,execFileSync} from 'node:child_process';import path from 'node:path';import fs from 'node:fs';
const exe=path.resolve(process.argv[2]||'kestrel.exe'),prof=path.join(process.env.LOCALAPPDATA,'Temp','kestrel-test');fs.mkdirSync('work',{recursive:true});try{fs.mkdirSync('work/test.lock')}catch{console.log('別の試験が画面を使用中');process.exit(1)}process.on('exit',()=>{try{fs.rmdirSync('work/test.lock')}catch{}});
const ps=(...a)=>{try{return execFileSync('powershell',['-NoProfile','-ExecutionPolicy','Bypass','-Command',"[Console]::OutputEncoding=[Text.Encoding]::UTF8; & './test/chrome.ps1' "+a.map(x=>/^-\w+$|^\d+$/.test(x)?x:"'"+x+"'").join(' ')],{encoding:'utf8'}).trim()}catch(e){return (e.stdout||'').trim()}};
const p=spawn(exe,['--mcp','--test','--lang','ja','--pipe','kestrel.off.'+process.pid],{stdio:['pipe','pipe','inherit']});let b='',id=0,bad=0;const w=new Map();
const send=m=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',...m})+'\n'),rpc=(method,params)=>new Promise(r=>{w.set(++id,r);send({id,method,params})});
p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
const call=async(name,a)=>{const r=(await rpc('tools/call',{name,arguments:a})).result;return {err:!!r.isError,t:r.content.map(c=>c.text||'').join('')}};
const L='一つ目の行です。長い文なので貼り付けで入ります。確かめのための文章をここに入れておきます。',long=Array.from({length:40},(_,i)=>(i+1)+'行目').join('\n');
const shift=[['fill','件名','短い件名'],['fill','説明',L]],okShift=(r,s)=>!r.err&&s.includes('値 短い件名|'+L),go=[['click','公開する'],['wait',.3]],pub=(r,s)=>!r.err&&s.includes('済み 公開する');
const T={shift0:[shift,okShift],shift40:[shift,okShift],shift90:[shift,okShift],shift160:[shift,okShift],shift300:[shift,okShift],press:[[['fill','件名','あ'],['click','登録'],['wait',.3]],(r,s)=>!r.err&&s.includes('済み 登録')],
 far:[[['when',{text:'公開する',ms:4000}],['when',{text:'スマホの使い方',ms:4000}],...go],pub],head:[[['click','同じ名前の見出し'],['wait',.3],...go],pub],hand:[[['click','押せる文字'],['wait',.3],...go],(r,s)=>!r.err&&s.includes('済み 見えている方')],grow:[[['fill','本文',long],['click','ここを押してファイルを付ける'],['wait',.3]],(r,s)=>!r.err&&s.includes('済み ここ')],
 field:[[['fill','確認番号','4821']],(r,s)=>!r.err&&s.includes('値 4821')],cover:[go,pub],pane:[go,pub],twins:[go,(r,s)=>r.err&&s.includes('待機')&&/2個/.test(r.t)],hidden:[go,(r,s)=>r.err&&s.includes('待機')],danger:[[['click','アカウントを削除'],['wait',.3]],(r,s)=>r.err&&s.includes('待機')],
 old:[[['click','始める'],['when',{text:'集計完了',ms:6000}]],(r,s)=>!r.err&&s.includes('終わり')],late:[[['click','始める'],['when',{text:'集計完了',ms:6000}],['click','保存する'],['wait',.3]],(r,s)=>!r.err&&s.includes('済み 保存する')]};
await rpc('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'claude-code'}});send({method:'notifications/initialized'});
const l=(process.argv[3]||'all')==='all'?Object.keys(T):process.argv[3].split(' ');
for(let k=0;k<+(process.argv[4]||1);k++)for(const t of l){
  const W=ps('-Profile',prof,'-Page','file:///'+path.resolve('test/web/off.html').replaceAll('\\','/')+'?t='+t);if(!/^\d+$/.test(W)){console.log('× '+t+' 試験用Chromeなし: '+W);bad++;continue}
  await new Promise(r=>setTimeout(r,3000));const t0=Date.now(),r=await call('agree',{understanding:'試験場のページで、画面の外にある物を扱います',irreversible:t==='danger'?[]:['公開: 試験'],steps:[['focus','試験場'],...T[t][0]]}),ms=Date.now()-t0;await call('agree',{finished:'済み'});if(t==='late'||t==='old')await new Promise(r=>setTimeout(r,300));const s=ps('-Close',W),ok=T[t][1]({...r,err:r.err||/で失敗|行っていない/.test(r.t)},s);if(!ok)bad++;
  console.log((ok?'○ ':'× ')+t.padEnd(9)+ms+'ms '+s.slice(0,60)+(ok?'':'\n     '+r.t.split('\n').filter(x=>/失敗|画面の外|実行/.test(x)).join(' / ').slice(0,300)+(r.t.includes('実行')?'':r.t.slice(0,300))));
}
console.log(bad?'不合格 '+bad:'全部合格');p.kill();execFileSync('powershell',['-NoProfile','-Command',`Get-CimInstance Win32_Process | ? { $_.CommandLine -like '*--tray --pipe kestrel.off.${process.pid} *' -and $_.Name -like '*.exe' -and $_.Name -notlike 'powershell*' } | % { Stop-Process -Id $_.ProcessId -Force }`]);process.exit(bad?1:0);
