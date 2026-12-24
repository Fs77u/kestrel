// チャットの質問からの返事の試験。バーもマウスも動かさない。使い方: node test/chat.mjs [接続元の名前。デスクトップアプリ経由は local-agent-mode-kestrel]
import {spawn,spawnSync} from 'node:child_process';import fs from 'node:fs';import os from 'node:os';import path from 'node:path';
const dir=fs.mkdtempSync(path.join(os.tmpdir(),'kestrel-'));fs.writeFileSync(path.join(dir,'settings.json'),'{"hooks":{"PostToolUse":[{"matcher":"AskUserQuestion","hooks":[{"command":"kestrel.exe","args":["--answer"]}]}]}}');
const env={...process.env,CLAUDE_CONFIG_DIR:dir},pipe='kestrel.chat.'+process.pid,exe=path.resolve('kestrel.exe'),p=spawn(exe,['--mcp','--lang','en','--pipe',pipe],{stdio:['pipe','pipe','inherit'],env});let b='',id=0,bad=0;const w=new Map();
const send=m=>p.stdin.write(JSON.stringify({jsonrpc:'2.0',...m})+'\n'),rpc=(method,params)=>new Promise(r=>{w.set(++id,r);send({id,method,params})});
p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const m=JSON.parse(b.slice(0,i));b=b.slice(i+1);if(w.has(m.id)){w.get(m.id)(m);w.delete(m.id)}}});
const T=(n,ok,x='')=>{console.log((ok?'○ ':'× ')+n,ok?'':x);if(!ok)bad++},call=async(name,a)=>{const r=(await rpc('tools/call',{name,arguments:a})).result;return {err:r.isError,t:r.content.map(c=>c.text||'').join('')}};
const act=()=>call('act',{steps:[['wait',0.05]],view:'none'}),ask=async u=>{const r=await call('agree',{understanding:u,irreversible:[]});return {...r,q:r.t.split('question(下の全部の行):\n')[1]}};
const ev=(q,a,o={})=>JSON.stringify({hook_event_name:'PostToolUse',tool_name:'AskUserQuestion',tool_input:{questions:[{question:q,header:'Kestrel',options:(o.labels||['Go ahead','Cancel']).map(label=>({label,description:'x'}))}]},tool_response:{answers:{[q]:a},...(o.note?{annotations:{[q]:{notes:o.note}}}:{})}});
// claude.exe という名の親から呼ぶ。node をその名で写して使う
const boss=path.join(dir,'claude.exe');fs.copyFileSync(process.execPath,boss);
const hook=(s,parent=boss)=>spawnSync(parent,['-e',`require('child_process').spawnSync(${JSON.stringify(exe)},['--answer','--pipe','${pipe}'],{input:${JSON.stringify(s)}})`],{env,timeout:8000});
await rpc('initialize',{protocolVersion:'2025-11-25',capabilities:{elicitation:{}},clientInfo:{name:process.argv[2]||'claude-code'}});send({method:'notifications/initialized'});
// 質問の途中で本体が起動し直した場合。控えの無い返事は、つないで最初の agree が同じ計画のときだけ、1度だけ使う
const lone=(x,a,o)=>ev("Here’s the plan: "+x+"\nCan’t be undone: nothing",a,o);
hook(lone('Test R.','Go ahead'),process.execPath);hook(lone('Test R.','Go ahead',{labels:['Go ahead','Yes','Cancel']}));hook(lone('Test R.','Go ahead'));
let r0=await ask('Test R.');T('起動し直した後の返事が使える',!r0.err&&!r0.q&&!(await act()).err,r0.t);await call('agree',{finished:'done'});
r0=await ask('Test R.');T('取っておいた返事は1度しか使えない',!!r0.q&&(await act()).err,r0.t);
let u='Test A. Nothing is operated.',r=await ask(u);T('チャットで出す質問が返り、まだ操作できない',!r.err&&r.q?.includes(u)&&(await act()).err,r.t);
const q=r.q;r=await ask(u);T('返事の前に呼び直しても合意にならない',r.q===q&&(await act()).err,r.t);
hook(ev(q,'Go ahead'),process.execPath);r=await ask(u);T('Claude Code 以外が運んだ返事は使わない',!!r.q);
hook(ev(q.replace('Test A','Test B'),'Go ahead'));r=await ask(u);T('文を変えた質問への返事は使わない',!!r.q);
hook(ev(q,'Go ahead',{labels:['Go ahead','Yes','Cancel']}));r=await ask(u);T('選択肢を変えた質問への返事は使わない',!!r.q);
hook(ev(q,''));r=await ask(u);T('空の返事は使わない',!!r.q);
hook(ev(q,'Go ahead'));r=await ask(u+' More.');T('合意した計画と違う計画は通らない',!!r.q&&r.q!==q);hook(ev(q,'Go ahead'));r=await ask(u+' More.');T('前の計画への返事は使わない',!!r.q);r=await ask(u);
hook(ev(r.q,'Cancel'));r=await ask(u);T('「やめる」で始めない',r.err&&/declined/.test(r.t)&&(await act()).err,r.t);
r=await ask(u);hook(ev(r.q,'use the other file'));r=await ask(u);T('書き込んだ文は訂正になる',r.err&&r.t.includes('use the other file')&&(await act()).err,r.t);
r=await ask(u);const t0=Date.now();hook(ev(r.q,'Go ahead'));const ms=Date.now()-t0;r=await ask(u);T('「進める」で合意になり、操作できる',!r.err&&!r.q&&!(await act()).err,r.t);
await call('agree',{finished:'done'});r=await ask(u);T('前に「進める」と答えた計画でも、次は聞き直す',!!r.q&&(await act()).err,r.t);
console.log('返事を運ぶ時間 '+ms+'ms(node の起動を含む)');console.log(bad?'不合格 '+bad:'全部合格');p.stdin.end();setTimeout(()=>process.exit(bad),300);
