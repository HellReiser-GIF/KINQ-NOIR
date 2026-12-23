// Test the actual published EXE via WebView2's loopback debugging port, in an isolated QA directory.
import fs from 'node:fs/promises';
import path from 'node:path';
const out=process.env.QA_OUT;
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
let target;
for(let i=0;i<60;i++){
 try { const list=await (await fetch('http://127.0.0.1:9223/json/list',{signal:AbortSignal.timeout(1000)})).json(); target=list.find(x=>x.type==='page' && x.url==='https://zapretmanager.local/index.html'); if(target)break; } catch {}
 await sleep(1000);
}
if(!target)throw new Error('Published executable did not expose its WebView2 local entry within 60 seconds');
const ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((ok,fail)=>{ws.addEventListener('open',ok,{once:true});ws.addEventListener('error',fail,{once:true});});
let id=0;const pending=new Map();const exceptions=[];
ws.addEventListener('message',e=>{const m=JSON.parse(e.data);if(m.id && pending.has(m.id)){const [ok,fail]=pending.get(m.id);pending.delete(m.id);if(m.error)fail(new Error(JSON.stringify(m.error)));else ok(m.result)} else if(m.method==='Runtime.exceptionThrown')exceptions.push(m.params.exceptionDetails.text)});
const cdp=(method,params={})=>new Promise((resolve,reject)=>{const n=++id;const t=setTimeout(()=>{pending.delete(n);reject(new Error(method+' timeout'))},10000);pending.set(n,[x=>{clearTimeout(t);resolve(x)},x=>{clearTimeout(t);reject(x)}]);ws.send(JSON.stringify({id:n,method,params}));});
const evaluate=async expression=>{const r=await cdp('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw new Error(r.exceptionDetails.text);return r.result.value;};
try{
 await cdp('Runtime.enable');await cdp('Page.enable');
 let ready=false;for(let i=0;i<20;i++){ready=await evaluate(`!!document.querySelector('nav[aria-label="Основная навигация"]') && !!window.chrome?.webview`);if(ready)break;await sleep(500)}
 if(!ready)throw new Error('WebView loads but application navigation never became ready');
 const labels=await evaluate(`Array.from(document.querySelectorAll('nav button')).map(b=>b.getAttribute('aria-label'))`);
 const expected=['Обзор','Стратегии','Smart Split','Память сетей','Игровая защита','Контроль и откат','Telegram','Сеть','Компоненты','Диагностика','Настройки'];
 const results=[];
 for(const name of expected){
  const selected=await evaluate(`(() => {const button=[...document.querySelectorAll('nav button')].find(x=>x.getAttribute('aria-label').startsWith(${JSON.stringify(name)}));if(!button)return false;button.click();return true})()`);if(!selected)throw new Error('Missing page: '+name);
  await sleep(350);
  const info=await evaluate(`(() => ({active:document.querySelector('nav button[aria-current="page"]')?.getAttribute('aria-label'),main:document.querySelector('main')?.innerText?.slice(0,2000),top:document.querySelector('.kinq-topbar')?.innerText}))()`);
  if(!info.active?.startsWith(name)||!info.main?.trim())throw new Error('Page did not render: '+name);
  results.push({name,active:info.active,mainTextLength:info.main.length});
  if(['Обзор','Стратегии','Smart Split','Контроль и откат'].includes(name)){try{const image=await cdp('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(out,'window-'+expected.indexOf(name)+'.png'),Buffer.from(image.data,'base64'));}catch(e){console.log('Screenshot unavailable:',name);}}
  if(name==='Стратегии'){const rows=await evaluate(`Array.from(document.querySelectorAll('main tr')).length`); results.at(-1).visibleRows=rows;}
 }
 await fs.writeFile(path.join(out,'webview-result.json'),JSON.stringify({entry:target.url,labels,pages:results,exceptions},null,2));
 console.log('Actual WebView2 application pages rendered:',results.length,'of',expected.length,'exceptions:',exceptions.length);
 if(exceptions.length)throw new Error('WebView2 runtime reported uncaught exceptions');
} finally { ws.close(); }
