import { useRef, useState } from 'react';
import { Button, Callout } from '../ui/primitives';
import { useWorkspace } from '../workspace';

type Status = { configured:boolean; sequence:number; enabled:boolean };
type Candidate = { current:boolean; sequence:number; count:number };
export function KinqStrategyCatalog(){
  const ctx=useWorkspace();
  const [status,setStatus]=useState<Status|null>(null);
  const [candidate,setCandidate]=useState<Candidate|null>(null);
  const [error,setError]=useState('');
  const [busy,setBusy]=useState(false);
  const [checking,setChecking]=useState(false);
  const [message,setMessage]=useState('');
  const cancelled=useRef(false);
  async function check(){
    if(!ctx.invoke || ctx.preview)return;
    cancelled.current=false;setBusy(true);setChecking(true);setError('');setMessage('');setCandidate(null);
    try {
      const current=await ctx.invoke<Status>({operation:'strategyCatalogStatus',payload:{}});
      setStatus(current);
      if(!current.configured||cancelled.current)return;
      const found=await ctx.invoke<Candidate>({operation:'strategyCatalogCheck',payload:{}});
      if(cancelled.current)return;
      if(found.current)setMessage('Установлен актуальный каталог.');else setCandidate(found);
    } catch(e){if(!cancelled.current)setError(e instanceof Error?e.message:'Каталог недоступен.')}
    finally{setBusy(false);setChecking(false)}
  }
  async function change(restore:boolean){
    if(!ctx.invoke)return;setBusy(true);setError('');
    try{
      setStatus(await ctx.invoke<Status>({operation:restore?'strategyCatalogRestore':'strategyCatalogApply',payload:{confirmed:true}}));
      setCandidate(null);
    }catch(e){setError(e instanceof Error?e.message:'Не удалось сохранить каталог.')}
    finally{setBusy(false)}
  }
  function confirmChange(restore:boolean){
    ctx.dialog({title:restore?'Вернуть штатный приоритет?':'Применить подписанный каталог стратегий?',
      description:restore?'Дополнительные профили не удаляются и доступны вручную. Автоматический подбор вернётся к прежнему набору; активное подключение сохранится.':'Проверенные варианты будут созданы локально. Активное подключение и пользовательские списки не изменятся.',
      body:close=><footer className="dialog-actions"><Button onClick={close}>Отмена</Button><Button kind="primary" onClick={()=>{close();void change(restore)}}>Подтвердить</Button></footer>});
  }
  return <article className="kinq-update-card"><h2>Каталог стратегий</h2>
    <p>Дополнительные локально создаваемые стратегии. Требуется подпись отдельным доверенным ключом.</p>
    <p role="status">{status?.configured===false?'Каталог ещё не опубликован; штатные стратегии доступны.':status?.enabled?'Подписанный каталог №'+status.sequence:'Штатный приоритет стратегий'}</p>
    <Button disabled={busy||!!ctx.state.operation||ctx.preview} onClick={()=>void check()}>Проверить каталог</Button>
    {checking&&<Button onClick={()=>{cancelled.current=true;setMessage('Проверка отменена.');void ctx.invoke?.({operation:'strategyCatalogCancel',payload:{}}).catch(()=>{});}}>Отмена</Button>}
    {!busy&&candidate&&<><p>Каталог №{candidate.sequence}: {candidate.count} проверенных локальных вариантов.</p><Button disabled={!!ctx.state.operation} onClick={()=>confirmChange(false)}>Применить каталог</Button></>}
    {!busy&&status?.enabled&&<Button disabled={!!ctx.state.operation} onClick={()=>confirmChange(true)}>Вернуть штатный приоритет</Button>}
    {message&&<p role="status">{message}</p>}
    {error&&<Callout tone="error">{error}</Callout>}
  </article>
}
