import { useEffect, useState } from 'react';
import { Network, ShieldCheck, RefreshCw, Bookmark, ArrowRight, Trash2 } from 'lucide-react';
import { Button, Input, PageHeader, Callout, Status } from '../ui/primitives';
import { useWorkspace } from '../workspace';

type Memory = { key:string; label:string; profile:string; version:string; source:'manual'|'tested'; passed:number|null; total:number|null; savedAt:string; compatible:boolean; current:boolean };
type MemoryState = {network: {detection:'windows'|'adapter';tag:string;label:string}|null; current:Memory|null; memories:Memory[]; runningProfile:string;selectedProfile:string|null};
const example:Memory={key:'demo',label:'Домашняя сеть',profile:'general (ALT 2).bat',version:'2.0.0',source:'tested',passed:18,total:18,savedAt:new Date().toISOString(),compatible:true,current:true};
export function KinqMemory(){
 const ctx=useWorkspace();
 const [data,setData]=useState<MemoryState|null>(ctx.preview?{network:{detection:'windows',tag:'DEMO',label:example.label},current:example,memories:[example],runningProfile:example.profile,selectedProfile:example.profile}:null);
 const [label,setLabel]=useState(''); const [confirmed,setConfirmed]=useState(false);
 const [busy,setBusy]=useState(false);const [error,setError]=useState('');
 const invoke=ctx.invoke;
 async function refresh(){if(ctx.preview||!invoke)return;try{const d=await invoke<MemoryState>({operation:'kinqMemoryGet',payload:{}});setData(d);setError('');}catch(e){setError(String(e));}}
 useEffect(()=>{void refresh();const timer=setInterval(()=>{if(!document.hidden&&!busy)void refresh();},7000);return()=>clearInterval(timer);},[ctx.preview,invoke,busy]);
 useEffect(()=>{setLabel(data?.network?.label==='Новая сеть'?'':data?.network?.label??'');setConfirmed(false);},[data?.network?.tag]);
 async function act(kind:'save'|'select'|'delete',key?:string){
  if(ctx.preview){ctx.notify('Демонстрационный режим: системные настройки не меняются.','muted');return;}
  if(!invoke)return;setBusy(true);setError('');
  try{
   const next=kind==='save'?await invoke<MemoryState>({operation:'kinqMemorySave',payload:{label,confirmed}})
    :kind==='select'?await invoke<MemoryState>({operation:'kinqMemorySelect',payload:{}})
    :await invoke<MemoryState>({operation:'kinqMemoryDelete',payload:{key:key!}});
   setData(next);setConfirmed(false);
   ctx.notify(kind==='select'?'Профиль выбран без перезапуска сети.':kind==='save'?'Профиль сохранён для текущей сети.':'Запись удалена.','ok');
  }catch(e){setError(String(e));}finally{setBusy(false);}
 }
 return <div className="page kinq-feature-page">
  <PageHeader title="Память сетей" description="Рабочие стратегии запоминаются для каждой локальной сети."><Button icon={RefreshCw} onClick={()=>void refresh()} disabled={busy}>Обновить</Button></PageHeader>
  {error&&<Callout tone="error">{error}</Callout>}
  <section className="kinq-feature-hero"><div className="kinq-mark"><Network size={26}/></div><div><div className="kinq-eyebrow">NETWORK MEMORY / PRIVATE</div><h2>{data?.network?.label??'Сеть не определена'}</h2><p>{data?.network?data.network.detection==='windows'?'Определена локальным Windows Network List Manager.':'Определена по активному адаптеру и шлюзу; точность ниже.':'Подключитесь к сети, чтобы запомнить рабочую стратегию.'}</p></div></section>
  <div className="kinq-feature-grid">
   <section className="kinq-feature-card"><h2><ShieldCheck size={18}/> Рекомендация для текущей сети</h2>{data?.current?<><h3>{data.current.profile}</h3><Status tone={data.current.compatible?'ok':'warn'}>{data.current.compatible?'Совместим с текущей версией':'Профиль изменён — перепроверьте'}</Status><p>{data.current.source==='tested'?'Полностью успешная проверка: '+data.current.passed+'/'+data.current.total:'Работоспособность подтверждена вручную.'}</p><Button icon={ArrowRight} kind="primary" disabled={busy||!data.current.compatible} onClick={()=>void act('select')}>Выбрать без перезапуска</Button></>:<><p>Для этой сети ещё нет сохранённого профиля. Успешная полная проверка запомнит лучший результат.</p><Button onClick={()=>ctx.navigate('profiles')}>Каталог стратегий</Button></>}</section>
   <section className="kinq-feature-card"><h2><Bookmark size={18}/> Запомнить активный профиль</h2><p>{data?.runningProfile||'Активного профиля нет'}</p><Input label="Название сети" value={label} placeholder="Например, Ростелеком дома" onChange={e=>setLabel(e.target.value)}/><label className="kinq-checkbox-line"><input type="checkbox" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/> Проверил: профиль работает</label><Button kind="primary" disabled={busy||!confirmed||!label.trim()||!data?.runningProfile||!data.network} onClick={()=>void act('save')}>Запомнить</Button></section>
  </div>
  <section className="kinq-feature-card"><h2>Сохранённые сети</h2>{data?.memories.length?data.memories.map(m=><div className="kinq-feature-row" key={m.key}><div><strong>{m.label} {m.current?'· текущая':''}</strong><p>{m.profile} · {m.version} · {new Date(m.savedAt).toLocaleString('ru-RU')}</p></div><Status tone={m.compatible?'ok':'warn'}>{m.compatible?'В каталоге':'Требуется проверка'}</Status><Button icon={Trash2} kind="quiet" disabled={busy} onClick={()=>void act('delete',m.key)}>Удалить</Button></div>):<p>История пока пуста.</p>}</section>
  <Callout>Сведения хранятся только локально. Автоматического переключения работающего подключения нет: ты сам выбираешь профиль, а запуск происходит отдельно.</Callout>
 </div>;
}
