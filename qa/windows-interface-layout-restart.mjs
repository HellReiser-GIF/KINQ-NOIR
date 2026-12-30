// Actual isolated published app, second process using the same profile directory.
// This complements the full WebView smoke and keeps all edits display-only.
import fs from 'node:fs/promises';
import path from 'node:path';
const out=process.env.QA_OUT, key='kinq-noir.interface-layout.v1';
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
let target;
for(let i=0;i<60;i++){
 try { const list=await (await fetch('http://127.0.0.1:9223/json/list',{signal:AbortSignal.timeout(1000)})).json();target=list.find(x=>x.type==='page' && x.url==='https://zapretmanager.local/index.html');if(target)break; } catch {}
 await sleep(1000);
}
if(!target)throw new Error('Restarted isolated WebView target missing');
const ws=new WebSocket(target.webSocketDebuggerUrl);await new Promise((ok,fail)=>{ws.addEventListener('open',ok,{once:true});ws.addEventListener('error',fail,{once:true})});
let id=0;const pending=new Map(),exceptions=[];
ws.addEventListener('message',e=>{const m=JSON.parse(e.data);if(m.id && pending.has(m.id)){const [ok,fail]=pending.get(m.id);pending.delete(m.id);if(m.error)fail(new Error(JSON.stringify(m.error)));else ok(m.result)}else if(m.method==='Runtime.exceptionThrown')exceptions.push(m.params.exceptionDetails.text)});
const cdp=(method,params={})=>new Promise((resolve,reject)=>{const n=++id;const t=setTimeout(()=>{pending.delete(n);reject(new Error(method+' timeout'))},10000);pending.set(n,[x=>{clearTimeout(t);resolve(x)},x=>{clearTimeout(t);reject(x)}]);ws.send(JSON.stringify({id:n,method,params}))});
const evaluate=async expression=>{const r=await cdp('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw new Error(r.exceptionDetails.text);return r.result.value};
try {
 await cdp('Runtime.enable');await cdp('Page.enable');
 let ready=false;for(let i=0;i<40;i++){ready=await evaluate(`!!document.querySelector('.app-shell') && !!window.chrome?.webview`);if(ready)break;await sleep(500)}
 if(!ready)throw new Error('Restarted app did not render');
 const before=await evaluate(`({mode:document.querySelector('.app-shell').dataset.layoutMode,stored:JSON.parse(localStorage.getItem(${JSON.stringify(key)})),nav:[...document.querySelectorAll('[data-layout-nav]')].map(e=>e.dataset.layoutNav)})`);
 const expected={schema:1,mode:'custom',pages:['memory'],cards:['recentActivity']};
 if(before.mode!=='custom'||JSON.stringify(before.stored)!==JSON.stringify(expected)||!before.nav.includes('memory'))throw new Error('Restart lost customization '+JSON.stringify(before));
 await evaluate(`document.querySelector('[data-layout-nav=settings]').click()`);await sleep(300);
 const controls=await evaluate(`({page:document.querySelector('main h1')?.innerText,section:document.querySelector('[aria-label="Раздел: Память сетей"]')?.getAttribute('aria-checked'),card:document.querySelector('[aria-label="Карточка: Недавние события"]')?.getAttribute('aria-checked')})`);
 if(controls.page!=='Настройки'||controls.section!=='true'||controls.card!=='true')throw new Error('Restart lost custom controls '+JSON.stringify(controls));
 const screenshot=await cdp('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(out,'window-layout-restarted.png'),Buffer.from(screenshot.data,'base64'));
 const reset=await evaluate(`(() => {const b=[...document.querySelectorAll('[data-testid=interface-layout-settings] button')].find(x=>x.innerText==='Сбросить интерфейс');if(!b)return false;b.click();return true})()`);
 if(!reset)throw new Error('Reset unavailable after restart');await sleep(300);
 const after=await evaluate(`({mode:document.querySelector('.app-shell').dataset.layoutMode,stored:JSON.parse(localStorage.getItem(${JSON.stringify(key)}))})`);
 if(after.mode!=='simple'||JSON.stringify(after.stored)!==JSON.stringify({schema:1,mode:'simple',pages:[],cards:[]})||exceptions.length)throw new Error('Reset or exception after restart '+JSON.stringify({after,exceptions}));
 await fs.writeFile(path.join(out,'layout-restart-result.json'),JSON.stringify({persisted:true,reset:true,before,after,exceptions},null,2));
 console.log('Actual isolated WebView app restart preserved customization and reset returned simple mode.');
} finally { ws.close(); }
