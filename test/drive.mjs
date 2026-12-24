// Kestrel に手で指示を送るための中継。接続(=許可)を保ったまま使い続ける。このPCの中からだけ使える
// 起動: node test/drive.mjs serve   呼び出し: node test/drive.mjs look '{"full":true}'
import http from 'node:http';import fs from 'node:fs';import {spawn} from 'node:child_process';import crypto from 'node:crypto';
const [,, cmd,arg]=process.argv,F='work/drive.json';fs.mkdirSync('work',{recursive:true});
if(cmd==='serve'){
  const p=spawn('./kestrel.exe',arg==='test'?['--mcp','--test','--pipe','kestrel.test']:['--mcp'],{stdio:['pipe','pipe','inherit']});let b='',id=0;const w=new Map(),key=crypto.randomUUID();
  p.stdout.setEncoding('utf8');p.stdout.on('data',d=>{b+=d;let i;while((i=b.indexOf('\n'))>=0){const l=b.slice(0,i);b=b.slice(i+1);try{const m=JSON.parse(l);w.get(m.id)?.(m);w.delete(m.id)}catch{}}});
  const rpc=(method,params)=>new Promise(r=>{w.set(++id,r);p.stdin.write(JSON.stringify({jsonrpc:'2.0',id,method,params})+'\n')});
  await rpc('initialize',{protocolVersion:'2025-06-18',capabilities:{},clientInfo:{name:'claude-code'}});p.stdin.write('{"jsonrpc":"2.0","method":"notifications/initialized"}\n');
  const s=http.createServer((q,r)=>{let t='';q.on('data',d=>t+=d).on('end',async()=>{if(q.headers['x-key']!==key){r.writeHead(403).end();return}const {name,args}=JSON.parse(t);if(name==='quit'){r.end('{}');p.stdin.end();setTimeout(()=>process.exit(),300);return}r.end(JSON.stringify(await rpc('tools/call',{name,arguments:args})))})});
  s.listen(0,'127.0.0.1',()=>{fs.writeFileSync(F,JSON.stringify({port:s.address().port,key}));console.log('ready')});p.on('exit',()=>process.exit());
}else{
  const {port,key}=JSON.parse(fs.readFileSync(F)),a=arg?JSON.parse(arg.startsWith('@')?fs.readFileSync(arg.slice(1),'utf8'):arg):{},t=Date.now();
  const m=await (await fetch(`http://127.0.0.1:${port}`,{method:'POST',headers:{'x-key':key},body:JSON.stringify({name:cmd,args:a})})).json();let n=0;
  for(const c of m.result?.content||[])if(c.type==='text')console.log(c.text.slice(0,9000));else{const f=`work/drive-${n++}.jpg`;fs.writeFileSync(f,Buffer.from(c.data,'base64'));console.log('[画像]',f)}
  if(m.error)console.log(m.error);console.log(((Date.now()-t)/1000).toFixed(2)+'秒',m.result?.isError?'失敗':'');
}
