// 実際のサイトでの試験。ふだんのChromeに新しいタブを開き、終わったらそのタブだけを閉じる。登録・公開・送信はしない
// 使い方: node test/live.mjs [exe] [場面(空白区切り)|all] [回数]。GitHub の場面は、書き込めるリポジトリにログインしていること
import {spawn} from 'node:child_process';import path from 'node:path';import {execFileSync} from 'node:child_process';import fs from 'node:fs';
const exe=path.resolve(process.argv[2]||'kestrel.exe'),repo=process.env.REPO||'Fs77u/kestrel',G='https://github.com/'+repo,notes=Array.from({length:45},(_,i)=>'- Test line '+(i+1)).join('\n');
const files='"'+path.resolve('README.md')+'" "'+path.resolve('README.ja.md')+'"',pick=[['when',{text:'ファイル名',ms:6000}],['fill','ファイル名(N):',files],['key','enter']],long='Start from the ready-made kestrel.zip, keep the build steps, and note that phone approval was tested. This text is never committed.';
const S={
 release:{url:G+'/releases/new?tag=v0.0.0-test&title=Test',title:'New release',steps:[['when',{text:'Publish release',ms:12000}],['fill','Release description',notes],['click','Attach binaries by dropping them here or selecting them'],['when',{text:'ファイル名',ms:6000}],['key','escape'],['wait',.4]],see:/Attach binaries/,leave:true},
 heading:{url:G+'/releases/new?tag=v0.0.0-test&title=Test',title:'New release',steps:[['when',{text:'Publish release',ms:12000}],['fill','Release notes','This text must not go anywhere']],see:/New release/,fails:/文字を入れる欄ではない/},
 upload:{url:G+'/upload/main',title:'Upload files',steps:[['when',{text:'Drag files here',ms:12000}],['wait',1],['key','escape'],['click','choose your files'],...pick,['when',{text:'README.ja.md',ms:12000}],['fill','Commit summary','Add download steps to the README'],['fill','Optional extended description',long]],see:/Commit summary"="Add download steps to the README"[^]*Optional extended description"="Start from the ready-made/,leave:true},
 page:{url:'https://fs77u.github.io/kestrel/?lang=ja#start',title:'Kestrelの紹介|Release Kestrel|Kestrel',steps:[['when',{text:'スマホから進める',ms:12000}],['click','ダウンロード'],['when',{text:'released this',ms:12000}]],see:/releases\/tag\/v2/},
 wiki:{url:'https://ja.wikipedia.org/wiki/チョウゲンボウ',title:'チョウゲンボウ|Wikipedia:免責事項|免責事項',steps:[['when',{text:'免責事項',ms:12000}],['click','免責事項'],['when',{text:'Wikipedia:免責事項',ms:12000}]],see:/免責事項/},
 mdn:{url:'https://developer.mozilla.org/en-US/docs/Web/API/Element/scrollIntoView',title:'Element: scrollIntoView|Getting started with MDN',steps:[['when',{text:'Learn how to contribute',ms:12000}],['click','Learn how to contribute'],['wait',2]],see:/Getting started with MDN/},
 python:{url:'https://docs.python.org/3/library/functions.html',title:'Built-in functions|Built-in Functions|Copyright|History',steps:[['when',{text:'Copyright',ms:12000}],['wait',.2]],see:/Built-in functions/i},
 none:{url:'https://example.com/',title:'Example Domain',steps:[['click','購入を確定する']],see:/Example Domain/,fails:/見つからない/}};
fs.mkdirSync('work',{recursive:true});try{fs.mkdirSync('work/test.lock')}catch{console.log('別の試験が画面を使用中');process.exit(1)}process.on('exit',()=>{try{fs.rmdirSync('work/test.lock')}catch{}});
const l=(process.argv[3]||'all')==='all'?Object.keys(S):process.argv[3].split(' ');let bad=0;
for(let k=0;k<+(process.argv[4]||1);k++)for(const n of l){
  const c=S[n],p=spawn(exe,['--mcp','--test','--only',c.title+'|'+c.url+'|'+new URL(c.url).host,'--lang','ja','--pipe','kestrel.live.'+process.pid+n+k],{stdio:['pipe','pipe','inherit']});let b='',id=0;const w=new Map(),send=m=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',...m})+'\n'),rpc=(method,params)=>new Promise(r=>{w.set(++id,r);send({id,method,params})});
  p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
  const call=async(name,a)=>{const r=(await rpc('tools/call',{name,arguments:a})).result;return {err:!!r.isError,t:r.content.map(c=>c.text||'').join('')}};
  await rpc('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'claude-code'}});send({method:'notifications/initialized'});
  const t0=Date.now(),r=await call('agree',{understanding:'実際のサイトを開き、画面の外にある物を扱います。登録や公開はしません',irreversible:[],steps:[['open',c.url],...c.steps]}),ms=Date.now()-t0,s=await call('look',{full:true});
  const failed=r.err||/で失敗|行っていない/.test(r.t),ok=(c.fails?failed&&c.fails.test(r.t):!failed)&&c.see.test(s.t);if(!ok)bad++;
  console.log((ok?'○ ':'× ')+n.padEnd(8)+ms+'ms'+(ok?'':'\n   '+r.t.split('\n').filter(x=>/失敗|画面の外|行っていない|前面/.test(x)).join(' / ').slice(0,500)+'\n   前面: '+(s.t.match(/前面: .*/)||[s.t.slice(0,200)])[0]));
  if(r.t.match(/開いた|実行 [1-9]/)&&!/対象では/.test(s.t)){await call('act',{steps:[['key','ctrl+w'],['wait',.6]],view:'none'});if(c.leave){const q=await call('look',{full:true});if(/このサイトを離れますか|変更内容が保存されない|Leave site/.test(q.t))await call('act',{steps:[['key','enter'],['wait',.3]],view:'none'})}}
  await call('agree',{finished:'済み'});p.kill();execFileSync('powershell',['-NoProfile','-Command',`Get-CimInstance Win32_Process | ? { $_.CommandLine -like '*--tray --pipe kestrel.live.${process.pid}*' -and $_.Name -like '*.exe' -and $_.Name -notlike 'powershell*' } | % { Stop-Process -Id $_.ProcessId -Force }`]);
}
console.log(bad?'不合格 '+bad:'全部合格');process.exit(bad?1:0);
