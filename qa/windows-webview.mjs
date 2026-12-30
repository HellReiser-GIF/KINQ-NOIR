// Test the actual published EXE via WebView2's loopback debugging port, in an isolated QA directory.
import fs from 'node:fs/promises';
import path from 'node:path';
import {journalFixture,assertJournalUnchanged,verifyUpdateEvent,journalHash} from './windows-journal-check.mjs';
const out=process.env.QA_OUT;
const verifyJournal=process.env.QA_JOURNAL_FIXTURE === '1';
const journalPath=process.env.QA_JOURNAL_PATH;
let journalEvidence=null, afterUpdater=null;
if(verifyJournal){
 if(!journalPath || !path.isAbsolute(journalPath))throw new Error('Isolated journal path missing');
 assertJournalUnchanged(await fs.readFile(journalPath),journalFixture,'before application navigation');
 journalEvidence={initialSha256:journalHash(journalFixture),filteredPages:[]};
}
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
 const publicBrandIdentity=await evaluate(`(() => ({title:document.title,wordmark:document.querySelector('.kinq-wordmark strong')?.textContent?.trim(),subtitle:document.querySelector('.kinq-wordmark small')?.textContent?.trim()}))()`);
 if(publicBrandIdentity.title!=='KINQ NOIR'||publicBrandIdentity.wordmark!=='KINQ.'||publicBrandIdentity.subtitle!=='NOIR')throw new Error('Public branding mismatch '+JSON.stringify(publicBrandIdentity));
 console.log('Actual KINQ NOIR title and wordmark verified');
 const verifyLayout=process.env.QA_LAYOUT_TEST==='1';
 let layoutEvidence=null;
 const layoutKey='kinq-noir.interface-layout.v1';
 const activeMode=()=>evaluate(`document.querySelector('.app-shell')?.dataset.layoutMode`);
 const navIds=()=>evaluate(`Array.from(document.querySelectorAll('nav [data-layout-nav]')).map(b=>b.dataset.layoutNav)`);
 const cardIds=()=>evaluate(`Array.from(document.querySelectorAll('[data-layout-card]')).map(b=>b.dataset.layoutCard)`);
 const click=async selector=>{
  const clicked=await evaluate(`(() => {const b=document.querySelector(${JSON.stringify(selector)});if(!b||b.disabled)return false;b.click();return true})()`);
  if(!clicked)throw new Error('Interface control missing: '+selector); await sleep(250);
 };
 const textClick=async (scope,label)=>{
  const clicked=await evaluate(`(() => {const b=[...document.querySelectorAll(${JSON.stringify(scope)}+' button')].find(x=>x.innerText.trim()===${JSON.stringify(label)});if(!b||b.disabled)return false;b.click();return true})()`);
  if(!clicked)throw new Error('Interface text control missing: '+label);await sleep(250);
 };
 const required=['overview','profiles','components','settings','more'];
 const assertSimple=async()=>{
  const ids=await navIds(),extra=ids.filter(id=>!required.includes(id));
  if(await activeMode()!=='simple'||!required.every(id=>ids.includes(id))||extra.some(id=>id!=='diagnostics'))throw new Error('Unsafe simple navigation '+JSON.stringify(ids));
 };
 if(verifyLayout){
  const settingsPath=process.env.QA_LAYOUT_SETTINGS_PATH;
  if(!settingsPath||!path.isAbsolute(settingsPath))throw new Error('Isolated settings path missing');
  const initialSettings=await fs.readFile(settingsPath);
  await assertSimple();
  if((await cardIds()).length||!await evaluate(`!!document.querySelector('.overview-primary')`))throw new Error('Simple landing content missing or overloaded');
  const defaultNav=await navIds();
  await click('[data-layout-nav="more"]');
  if(await evaluate(`document.querySelectorAll('dialog[open] .navigation-search-results button').length`)!==11)throw new Error('More must expose all eleven pages');
  await textClick('dialog[open]','Telegram');
  if(await evaluate(`document.querySelector('.kinq-topbar strong')?.innerText`)!=='Telegram'||await evaluate(`document.querySelector('[data-layout-nav=more]')?.getAttribute('aria-current')`)!=='page')throw new Error('Hidden page route/current state failed');
  await click('[data-layout-nav="settings"]');
  if(!await evaluate(`!!document.querySelector('[data-testid=kinq-check-updates]') && document.querySelectorAll('details.settings-section:not([open])').length===2`))throw new Error('Simple settings lost updater or advanced disclosure');
  await textClick('[data-testid="interface-layout-settings"]','Свой');
  await click('[aria-label="Раздел: Память сетей"]');
  await click('[aria-label="Карточка: Недавние события"]');
  const stored=await evaluate(`JSON.parse(localStorage.getItem(${JSON.stringify(layoutKey)}))`);
  if(JSON.stringify(stored)!==JSON.stringify({schema:1,mode:'custom',pages:['memory'],cards:['recentActivity']}))throw new Error('Custom settings mismatch '+JSON.stringify(stored));
  if(!(await navIds()).includes('memory'))throw new Error('Custom navigation not projected');
  await click('[data-layout-nav="overview"]');
  if(JSON.stringify(await cardIds())!==JSON.stringify(['recentActivity']))throw new Error('Custom cards mismatch');
  await click('[data-layout-nav="settings"]');
  await textClick('[data-testid="interface-layout-settings"]','Сбросить интерфейс');
  await assertSimple();
  if(JSON.stringify(await evaluate(`JSON.parse(localStorage.getItem(${JSON.stringify(layoutKey)}))`))!==JSON.stringify({schema:1,mode:'simple',pages:[],cards:[]}))throw new Error('Reset did not clear visual selection');
  // Run every original full-navigation and journal assertion without weakening them.
  await textClick('[data-testid="interface-layout-settings"]','Расширенный');
  if(await activeMode()!=='advanced'||(await navIds()).length!==12)throw new Error('Advanced mode must expose all routes plus More');
  if(!(await fs.readFile(settingsPath)).equals(initialSettings))throw new Error('Visual changes modified isolated native settings bytes');
  if(verifyJournal)assertJournalUnchanged(await fs.readFile(journalPath),journalFixture,'after visual-only changes');
  layoutEvidence={defaultNav,moreAll:true,hiddenRoute:true,custom:stored,reset:true,advancedAll:true,nativeSettingsUnchanged:true};
 }
 const labels=await evaluate(`Array.from(document.querySelectorAll('nav button')).map(b=>b.getAttribute('aria-label'))`);
 const expected=['Обзор','Стратегии','Smart Split','Память сетей','Игровая защита','Контроль и откат','Telegram','Сеть','Компоненты','Диагностика','Настройки'];
 const results=[];
 for(const name of expected){
  const selected=await evaluate(`(() => {const button=[...document.querySelectorAll('nav button')].find(x=>x.getAttribute('aria-label').startsWith(${JSON.stringify(name)}));if(!button)return false;button.click();return true})()`);if(!selected)throw new Error('Missing page: '+name);
  await sleep(350);
  const info=await evaluate(`(() => ({active:document.querySelector('nav button[aria-current="page"]')?.getAttribute('aria-label'),main:document.querySelector('main')?.innerText?.slice(0,2000),top:document.querySelector('.kinq-topbar')?.innerText}))()`);
  if(!info.active?.startsWith(name)||!info.main?.trim())throw new Error('Page did not render: '+name);
  results.push({name,active:info.active,mainTextLength:info.main.length});
  {try{const image=await cdp('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(out,'window-'+expected.indexOf(name)+'.png'),Buffer.from(image.data,'base64'));}catch(e){console.log('Screenshot unavailable:',name);}}
  if(verifyJournal && (name==='Компоненты' || name==='Контроль и откат')){
   assertJournalUnchanged(await fs.readFile(journalPath),journalFixture,'before opening '+name);
   const open=await evaluate(`(() => {const button=[...document.querySelectorAll('main button')].find(x=>x.innerText.trim()==='Журнал действий');if(!button||button.disabled)return false;button.click();return true})()`);
   if(!open)throw new Error('Action journal unavailable on '+name);
   let ready=false;
   for(let i=0;i<30;i++){
    ready=await evaluate(`!![...document.querySelectorAll('dialog[open] button')].find(b=>b.innerText.trim()==='Диагностика (1)')`);
    if(ready)break;await sleep(250);
   }
   if(!ready)throw new Error('Journal fixture categories missing on '+name);
   for(const [label,count,total] of [['Диагностика (1)',1,4],['Обновления (3)',3,4],['Все (4)',4,4]]){
    const clicked=await evaluate(`(() => {const b=[...document.querySelectorAll('dialog[open] button')].find(x=>x.innerText.trim()===${JSON.stringify(label)});if(!b)return false;b.click();return true})()`);
    if(!clicked)throw new Error('Missing category '+label);await sleep(150);
    const detail=await evaluate(`(() => {const d=document.querySelector('dialog[open]'),b=[...d.querySelectorAll('button')].find(x=>x.innerText.trim()===${JSON.stringify(label)});return {count:d.querySelectorAll('ol li').length,pressed:b?.getAttribute('aria-pressed'),text:d.innerText}})()`);
    if(detail.count!==count||detail.pressed!=='true'||!detail.text.includes('Показано '+count+' из '+total))throw new Error('Incorrect journal count '+JSON.stringify(detail));
   }
   const closed=await evaluate(`(() => {const b=[...document.querySelectorAll('dialog[open] button')].find(x=>x.innerText.trim()==='Закрыть');if(!b)return false;b.click();return true})()`);
   if(!closed)throw new Error('Action journal close missing');await sleep(250);
   assertJournalUnchanged(await fs.readFile(journalPath),journalFixture,'after closing '+name);
   journalEvidence.filteredPages.push(name);
   results.at(-1).actionJournalCategoryControls=true;
  }
  if(name==='Настройки'){
   await textClick('main','О программе');
   const identity=await evaluate(`(() => {const dialog=document.querySelector('dialog[open]');return {name:dialog?.querySelector('.about-content strong')?.innerText,notice:dialog?.querySelector('.about-disclaimer')?.innerText,projects:dialog?.querySelector('.about-projects')?.innerText}})()`);
   if(identity?.name!=='KINQ NOIR 1.4.0'||identity.notice!=='KINQ NOIR — самостоятельная сборка на основе ZapretManager (Valturere), не официальный проект Flowseal или Zapret.'||!identity.projects?.includes('Flowseal/zapret-discord-youtube')||!identity.projects?.includes('bol-van/zapret'))throw new Error('Public About identity or upstream credit mismatch '+JSON.stringify(identity));
   await textClick('dialog[open]','Закрыть');
   results.at(-1).publicAboutIdentityAndUpstreamCredit=true;
  }
  if(name==='Стратегии'){const rows=await evaluate(`Array.from(document.querySelectorAll('main tr')).length`); results.at(-1).visibleRows=rows;}
  if(name==='Компоненты'){
   const catalog=await evaluate(`(() => {const section=[...document.querySelectorAll('article')].find(x=>x.querySelector('h2')?.innerText==='Каталог стратегий');return section ? {button:[...section.querySelectorAll('button')].some(b=>b.innerText==='Проверить каталог'),text:section.innerText}:null})()`);
   if(!catalog?.button || !catalog.text.includes('доверенным ключом'))throw new Error('Signed strategy catalogue control missing');
   results.at(-1).strategyCatalogControls=true;
   if(process.env.QA_JOURNAL_FIXTURE === '1'){
    const version=await evaluate(`(() => ({title:document.querySelector('.kinq-update-card h2')?.innerText,changelog:document.querySelector('.kinq-candidate-changelog summary')?.innerText}))()`);
    if(version.title!=='KINQ NOIR · 1.4.0'||version.changelog!=='Изменения версии 1.4.0')throw new Error('Candidate version or changelog mismatch '+JSON.stringify(version));
   }
  }
  if(name==='Контроль и откат'){
   const diagnostics=await evaluate(`(() => {const section=document.querySelector('[data-testid="noir-service-diagnostics"]');return section ? {buttons:[...section.querySelectorAll('button')].map(b=>b.innerText),text:section.innerText}:null})()`);
   if(!diagnostics || !diagnostics.buttons.some(s=>s.includes('Проверить YouTube')) ||
      !diagnostics.buttons.some(s=>s.includes('Проверить Discord')) ||
      !diagnostics.text.includes('14 доменов / 15 целей') || !diagnostics.text.includes('12 доменов / 13 целей') || !diagnostics.text.includes('буферизация — не проверено') || !diagnostics.text.includes('голос (UDP)'))
      throw new Error('Separate service diagnostics controls or explicit limitations missing');
   results.at(-1).serviceDiagnosticsControls=true;
   const historyControls=await evaluate(`(() => {const section=document.querySelector('[data-testid="noir-service-diagnostics"]');const slots=section?.querySelector('[data-testid="service-diagnostics-slot"]');return {slots:slots ? [...slots.options].map(x=>x.value) : [],defaultSlot:slots?.value,lastYoutube:!!section?.querySelector('[data-testid="service-last-success-youtube"]'),lastDiscord:!!section?.querySelector('[data-testid="service-last-success-discord"]'),text:section?.innerText||''}})()`);
   if(JSON.stringify(historyControls.slots)!=='["A","B"]'||historyControls.defaultSlot!=='A'||!historyControls.lastYoutube||!historyControls.lastDiscord||!historyControls.text.includes('Слоты не переключают профиль')||!historyControls.text.includes('Последний полный успешный замер транспорта'))throw new Error('Diagnostic history controls or honesty labels missing: '+JSON.stringify(historyControls));
   results.at(-1).diagnosticHistoryControls=true;
   const trendControls=await evaluate(`(() => {const section=document.querySelector('[data-testid="noir-service-diagnostics"]');return ['youtube','discord'].every(s=>!!section?.querySelector('[data-testid="service-observation-history-'+s+'"]')) && section.innerText.includes('Нет сохранённых полных замеров') && section.innerText.includes('Не является измерением стабильности воспроизведения');})()`);
   if(!trendControls)throw new Error('Empty diagnostic observation history or limitations missing');
   results.at(-1).diagnosticObservationControls=true;

   // Do not trigger provider traffic or change the isolated fixture.
  }
 }
 // Verify the real UI displays both separate service selectors and all migrated profiles.
 // Deliberately do not start a connectivity probe or write via the isolated manager.
 if (process.env.QA_PACK_COUNT) {
  const profilesNav=await evaluate('(() => {const button=[...document.querySelectorAll("nav button")].find(x=>x.getAttribute("aria-label")==="Стратегии");if(!button)return false;button.click();return true})()');
  if(!profilesNav)throw new Error('Strategies navigation unavailable');
  await sleep(350);
  const expectedProfiles=String(24+Number(process.env.QA_PACK_COUNT));
  for(const service of ['youtube','discord']){
   const selector='[data-testid=target-service-'+service+']';
   const selected=await evaluate('(() => {const button=document.querySelector('+JSON.stringify(selector)+');if(!button || button.disabled)return false;button.click();return true})()');
   if(!selected)throw new Error('Service target unavailable: '+service);
   await sleep(250);
   const detail=await evaluate('(() => ({pressed:document.querySelector('+JSON.stringify(selector)+')?.getAttribute("aria-pressed"),count:document.querySelector('+JSON.stringify(selector)+')?.querySelector("span")?.innerText,all:!!document.querySelector("[data-testid=probe-all-profiles]")}))()');
   if(detail.pressed!=='true'||detail.count!==expectedProfiles||!detail.all)throw new Error('Service profile count/selector mismatch: '+service+' '+JSON.stringify(detail));
   const serviceShot=await cdp('Page.captureScreenshot',{format:'png'});
   await fs.writeFile(path.join(out,'window-strategies-'+service+'.png'),Buffer.from(serviceShot.data,'base64'));
  }
  console.log('Both service selectors expose',expectedProfiles,'profiles in the retained old engine folder');
  const found=await evaluate('(() => {const button=[...document.querySelectorAll("nav button")].find(x=>x.getAttribute("aria-label")==="Smart Split"); if(!button)return false;button.click();return true})()');
  if(!found)throw new Error('Smart Split navigation unavailable');
  let ready=false;
  for(let i=0;i<30;i++){
   ready=await evaluate('(() => {const b=document.querySelector("[data-testid=split-create-pack]");return !!b&&!b.disabled})()');
   if(ready)break;await sleep(1000);
  }
  if(!ready)throw new Error('Smart Split compatibility pack button never became ready');
  const screenshot=await cdp('Page.captureScreenshot',{format:'png'});
  await fs.writeFile(path.join(out,'window-compatibility-pack.png'),Buffer.from(screenshot.data,'base64'));
  const settings=await evaluate('(() => {const button=[...document.querySelectorAll("nav button")].find(x=>x.getAttribute("aria-label")==="Настройки");if(!button)return false;button.click();return true})()');
  if(!settings)throw new Error('Unable to return to Settings for updater test');
  await sleep(350);
 }
 const brand=await evaluate(`(() => ({image:[...document.querySelectorAll('.kinq-owner img')].map(img=>({loaded:img.complete && img.naturalWidth>0,alt:img.alt})),svg:!!document.querySelector('.kinq-owner svg[role="img"]'),privateBadge:document.querySelector('.kinq-private')?.innerText}))()`);
 if((!brand.svg && (!brand.image.length || !brand.image.every(x=>x.loaded))) || /PRIVATE EDITION/i.test(brand.privateBadge||'')) throw new Error('Public branding logo/label check failed: '+JSON.stringify(brand));
 // The first-party static catalog may not yet be deployed on main for QA builds.
 // Verify the real button terminates, differentiating checked/no-update from unavailable.
 if(verifyJournal){
  assertJournalUnchanged(await fs.readFile(journalPath),journalFixture,'before explicit update check');
  if(journalEvidence.filteredPages.length!==2)throw new Error('Both journal entry points must be tested');
  journalEvidence.filteringPreserved=true;
 }
 const clicked=await evaluate(`(() => {const button=document.querySelector('[data-testid="kinq-check-updates"]'); if(!button || button.disabled)return false;button.click();return true})()`);
 if(!clicked)throw new Error('Update check button unavailable in Settings');
 let updateStatus='',updateOutcome='';
 for(let i=0;i<60;i++){
  const state=await evaluate(`(() => ({status:document.querySelector('[data-testid="kinq-update-status"]')?.innerText||'',error:document.querySelector('[data-testid="kinq-update-error"]')?.innerText||'',disabled:document.querySelector('[data-testid="kinq-check-updates"]')?.disabled}))()`);
  if(!state.disabled && state.error){updateStatus=state.error;updateOutcome='unavailable';break;}
  if(!state.disabled && state.status.includes('В опубликованном каталоге более новая версия не найдена')){updateStatus=state.status;updateOutcome='checked-no-update';break;}
  await sleep(1000);
 }
 if(!updateOutcome)throw new Error('Update check did not reach a truthful terminal state: '+updateStatus);
 if(updateOutcome==='unavailable')console.warn('Live catalog not confirmed: '+updateStatus+'; do not mark stable until owner publishes catalog and live check passes.');
 if(verifyJournal){
  afterUpdater=await fs.readFile(journalPath);
  journalEvidence.updaterCode=verifyUpdateEvent(afterUpdater,updateOutcome);
  journalEvidence.afterUpdateSha256=journalHash(afterUpdater);
 }
 const shot=await cdp('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(out,'window-update-check.png'),Buffer.from(shot.data,'base64'));
 // Soak: exercise real app navigation repeatedly for 10 minutes, watching for JS exceptions or blank pages.
 const duration=600000,start=Date.now();let cycles=0,navigations=0;
 while(Date.now()-start<duration){
  for(const name of expected){
   const current=await evaluate(`(() => {const button=[...document.querySelectorAll('nav button')].find(x=>x.getAttribute('aria-label').startsWith(${JSON.stringify(name)}));if(!button)return false;button.click();return true})()`);
   if(!current)throw new Error('Navigation missing during soak: '+name);
   await sleep(350);
   const ok=await evaluate(`!!document.querySelector('main')?.innerText?.trim() && document.querySelector('nav button[aria-current="page"]')?.getAttribute('aria-label')===${JSON.stringify(name)}`);
   if(!ok||exceptions.length)throw new Error('Soak UI failure: '+name+' '+JSON.stringify(exceptions));navigations++;
  }
  cycles++;await sleep(2000);
 }
 const soak={seconds:Math.round((Date.now()-start)/1000),cycles,navigations,exceptions:exceptions.length};console.log('10-minute navigation soak',JSON.stringify(soak));
 if(verifyJournal){
  assertJournalUnchanged(await fs.readFile(journalPath),afterUpdater,'after navigation soak');
  journalEvidence.afterSoakSha256=journalHash(afterUpdater);
  journalEvidence.soakPreserved=true;
 }
 if(verifyLayout){
  // Leave synthetic custom state for a separate, real application restart test.
  await click('[data-layout-nav="settings"]');
  await textClick('[data-testid="interface-layout-settings"]','Сбросить интерфейс');
  await textClick('[data-testid="interface-layout-settings"]','Свой');
  await click('[aria-label="Раздел: Память сетей"]');
  await click('[aria-label="Карточка: Недавние события"]');
  if(JSON.stringify(await evaluate(`JSON.parse(localStorage.getItem(${JSON.stringify(layoutKey)}))`))!==JSON.stringify(layoutEvidence.custom))throw new Error('Custom state not ready for native restart');
  if(verifyJournal)assertJournalUnchanged(await fs.readFile(journalPath),afterUpdater,'after custom persistence preparation');
  layoutEvidence.restartReady=true;
  await sleep(500);
 }
 await fs.writeFile(path.join(out,'webview-result.json'),JSON.stringify({entry:target.url,labels,pages:results,brand,updateStatus,updateOutcome,soak,exceptions,journal:journalEvidence,layout:layoutEvidence},null,2));
 console.log('Actual WebView2 application pages rendered:',results.length,'of',expected.length,'exceptions:',exceptions.length);
 if(exceptions.length)throw new Error('WebView2 runtime reported uncaught exceptions');
} finally { ws.close(); }
