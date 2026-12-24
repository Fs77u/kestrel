// MCP の試験。使い方: node test/mcp.mjs <試験名>  試験用の本体(--test)は、題名が「試験場」の窓だけを自動で許可する
import {spawn,execSync} from 'node:child_process';import fs from 'node:fs';fs.mkdirSync('work',{recursive:true});
const p=spawn(process.env.EXE||'./kestrel.exe',['--mcp','--test','--pipe','kestrel.test'],{stdio:['pipe','pipe','inherit']});let b='',id=0;const w=new Map();
p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
const rpc=(method,params)=>new Promise(r=>{w.set(++id,r);p.stdin.write(JSON.stringify({jsonrpc:'2.0',id,method,params})+'\n')});
export const call=async(name,a={},quiet)=>{const t=Date.now(),r=await rpc('tools/call',{name,arguments:a});const c=r.result?.content||[{type:'text',text:JSON.stringify(r)}];const im=c.filter(x=>x.type==='image');im.forEach((x,i)=>fs.writeFileSync(`work/t${i}.jpg`,Buffer.from(x.data,'base64')));const text=c.filter(x=>x.type==='text').map(x=>x.text).join('\n');console.log(`▶ ${name} ${Date.now()-t}ms ${r.result?.isError?'[エラー] ':''}画像${im.length} ${quiet?text.slice(0,quiet):text}`);return {text,err:r.result?.isError,im}};
const init=await rpc('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'claude-code'}});p.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
if(process.argv[2]!=='deal')await call('agree',{understanding:'試験場の中だけで、試験の操作をします',irreversible:['reflex','bar'].includes(process.argv[2])?['送信: 試験場の送信ボタン']:[]});
const T={
 async deal(){const no=[['key','ctrl+a']];await call('act',{steps:no,view:'none'});await call('look',{});await call('agree',{understanding:'x',irreversible:['掃除: 部屋']});await call('agree',{understanding:'試験場の中だけで、送信まで行います',irreversible:['送信: 試験の内容']});await call('act',{steps:[['focus','試験場 合意'],['click','送信']],view:'none'});await call('act',{steps:[['click','削除']],view:'none'});await call('act',{steps:[['fill','メモ','続き']]},300)},
 async basic(){console.log(JSON.stringify(init.result).slice(0,160));const l=await rpc('tools/list');console.log('道具',l.result.tools.map(t=>t.name).join(' '),JSON.stringify(l.result).length,'字');
  await call('look',{},500);await call('act',{steps:[['focus','試験場'],['fill','氏名','山田花子'],['fill','都道府県','京都府'],['fill','備考','午後に電話'],['click','連絡してもよい'],['click','登録'],['expect',{ok:['登録済み'],ng:['エラー']}]]},900);
  await call('act',{steps:[['click','登録済み'],['expect',{ok:['絶対に出ない文字'],ms:900}]]},260);
  await call('act',{steps:[['click','集計を始める'],['expect',{ok:['集計完了'],ms:5000}],['click','結果を開く'],['expect',{ok:['合計128件']}]]},700);
  await call('look',{zoom:[300,300,300,150],find:'登録',save:true},500);await call('act',{steps:[['click','氏名'],['key','ctrl+a'],['key','ctrl+c'],['clip'],['cursor'],['display','auto']],view:'none'})},
 async safe(){await call('act',{steps:[['focus','試験場']]},80);await call('act',{steps:[['click','連絡してもよい'],['key','tab',1],['type','x']],view:'none'});await call('act',{steps:[['open','電卓']]},200);await call('look',{window:'list'});await call('act',{steps:[['key','win+h']],view:'none'});await call('look',{full:true},200)},
 async back(){await call('look',{window:'試験場'},500);await call('act',{window:'試験場',steps:[['fill','氏名','背面 太郎'],['fill','都道府県','大阪府'],['click','連絡可'],['click','登録']]},700);await call('act',{window:'試験場',steps:[['key','ctrl+s']],view:'none'})},
 async race(){for(let i=0;i<12;i++){await call('act',{steps:[['focus','試験場'],['fill','氏名','試験 '+i+'号'],['fill','都道府県',i%2?'京都府':'大阪府'],['fill','備考','備考'+i],['click','登録']],view:'none'},60)}},
 async page(){await call('look',{window:'試験場'},300);fs.copyFileSync('work/t0.jpg','work/page0.jpg');await call('act',{steps:[['focus','試験場'],['wait',1]]},500);fs.copyFileSync('work/t0.jpg','work/page1.jpg')},
 async reflex(){await call('act',{steps:[['focus','試験場']]},60);await call('reflex',{rules:[{if:[{color:'#ffd700',in:[280,130,760,330],min:200}],do:['click','match'],cooldown:400}],max:8,ms:8000},200)},
 async recipe(){await call('act',{steps:[['focus','試験場']]},60);await call('recipe',{do:'save',name:'試験登録',steps:[['focus','試験場'],['fill','氏名','{名前}'],['click','登録']]});await call('recipe',{do:'run',name:'試験登録',with:{名前:'再生 花子'}},200);await call('recipe',{do:'delete',name:'試験登録'});await call('task',{goal:'試験場の備考欄に「任せた」と入れて登録ボタンを押して'})},
 // 休止の試験: 眠っている間に変わった所を、起きたときに見落とさないか
 // 回らない見出しを指しても、中の欄を最後まで回せるか
 async roll(){await call('look',{},200);await call('act',{steps:[['scroll','利用の手引き','down','end']]},200);await call('act',{steps:[['scroll','利用の手引き','down','end']]},200)},
 // 記憶の試験: 同じ用件を同じ画面で続けて頼む。画面が少しでも違えば、記憶を使わず見直すか。 node test/mcp.mjs memo form,form,form2,form3,form4
 async memo(){const Q={form:'代表者は鈴木、4名、午後で、プロジェクターも使うにして会議室を予約して',modal:'続きを読むを開いて',table:'在庫がいちばん少ない品物を補充して',scroll:'手引きの最後に書いてある確認番号を入力して照合して',slider:'音量を70にして保存して',wizard:'届け先は職場、時間帯は夜、包装なしで最後まで進めて',drag:'見積もりのカードを完了の箱へ移して',fix:'電話番号 090-1234-5678 を登録して'};
  const ps=a=>execSync('powershell -NoProfile -ExecutionPolicy Bypass -File test/chrome.ps1 '+a).toString().trim(),dir=process.cwd().replace(/\\/g,'/');
  const src=fs.readFileSync('test/web/suite.html','utf8');   // 末尾の数字: 2=文字が1か所だけ違う 3=色だけ違う 4=見えている部品は同じで、並び順だけ違う
  for(const k of process.argv.slice(3).join(',').split(',')){const n=k.replace(/\d/,''),v=k.slice(n.length);fs.writeFileSync('work/memo.html',v=='2'?src.replace('会議室の予約</h1>','会議室の予約(仮)</h1>'):v=='3'?src.replace('body{','body{background:#ffe9e9;'):v=='4'?src.replace('<option>2名<option>4名','<option>4名<option>2名'):src);const w=ps(`-Profile "${process.env.LOCALAPPDATA}\\Temp\\kestrel-test" -Page "file:///${dir}/work/memo.html?t=${n}"`);if(!/^\d+$/.test(w)){console.log('× 窓なし');continue}
   const t=Date.now();await call('task',{goal:Q[n]},1);const s=((Date.now()-t)/1000).toFixed(2),d=new TextDecoder('shift_jis').decode(execSync('powershell -NoProfile -ExecutionPolicy Bypass -File test/chrome.ps1 -Close '+w)).trim(),l=fs.readFileSync('logs/kestrel.log','utf8').split('\n').filter(x=>/完了 [\d.]+秒|記憶と違う/.test(x)).slice(-2).map(x=>x.trim().slice(0,60));console.log(`◆ ${/済み/.test(d)?'○':'×'} ${k} ${s}秒 | ${d} | ${l.join(' / ')}`)}},
 // 動く的を20回押し、当たった数とずれを題名で報告させる
 async aim(){for(let i=0;i<20;i++){if(i%5==0)await call('look',{full:true},i?1:500);await call('act',{steps:[['click','動く物'+(i%3+1)]],view:'none'},90)}await call('look',{},120)},
 // 終わらない読み込みの印が残っていても、関係のない操作は待たされないか。本当の処理中は終わりまで待つか
 async busy(){const c=async b=>{const t=Date.now(),r=await call('act',{steps:[['click',b]]},1);return [Date.now()-t,r.text]};await call('act',{steps:[['focus','試験場']]},1);const s=await c('図を出す'),a=await c('次へ'),b=await c('次へ'),d=await c('保存');console.log(`図 ${s[0]}ms / 次へ ${a[0]} ${b[0]}ms / 保存 ${d[0]}ms`);console.log(s[0]<4500&&a[0]<2000&&b[0]<2000&&d[0]>1400&&d[1].includes('保存済み')?'○ busy':'× busy')},
 // アドレス欄の移動を、入力欄の書き換えと取り違えないか(chrome.ps1 -Bar で開いた窓で行う)
 async bar(){await call('act',{steps:[['focus','試験場']]},1);const r=[];for(let i=0;i<2;i++){r.push(await call('act',{steps:[['click','あとで移動']]},1));await new Promise(r=>setTimeout(r,1500));r.push(await call('act',{steps:[['click','次へ']]},200))}r.push(await call('act',{steps:[['key','ctrl+l'],['type',process.argv[3]+'#typed'],['key','enter'],['wait',.6],['click','次へ']]},200));console.log(r.every(x=>!x.err)?'○ bar':'× bar')},
 // 窓の切り替え画面(Win+Tab)が開いていても、相手の窓へ戻れるか
 async tab(){await call('act',{steps:[['focus','試験場']]},1);execSync(`powershell -NoProfile -Command "Add-Type -Name K -Namespace W -MemberDefinition '[DllImport(\\"user32.dll\\")]public static extern void keybd_event(byte k,byte s,int f,int e);'; [W.K]::keybd_event(0x5B,0,0,0);[W.K]::keybd_event(9,0,0,0);[W.K]::keybd_event(9,0,2,0);[W.K]::keybd_event(0x5B,0,2,0)"`);await new Promise(r=>setTimeout(r,1200));const r=await call('act',{steps:[['focus','試験場'],['wait',.3],['click','次へ']]},250);console.log(!r.err?'○ tab':'× tab')},
 // 長い文を、見えている行しか読めない編集欄へ入れられるか(test/web/editor.html。部品を esm.sh から読む)
 async cm(){const t=fs.readFileSync('README.md','utf8').replace(/\r/g,''),h=(await import('node:crypto')).createHash('sha256').update(t).digest('hex').slice(0,8);await call('act',{steps:[['focus','試験場'],['wait',1]]},1);const a=await call('act',{steps:[['fill','本文の編集欄',t]]},300),r=await call('act',{steps:[['click','照合'],['wait',0.4]]},1);console.log(!a.err&&r.text.includes(h)?'○ cm':'× cm 届いた文字:'+r.text.includes(h)+' 報告:'+(a.err?'失敗':'成功'))},
 async nap(){await call('look',{},300);await new Promise(r=>setTimeout(r,20000));await call('look',{},900);await call('look',{},300)},
};
await T[process.argv[2]]();p.stdin.end();setTimeout(()=>process.exit(),300);
