import { History } from 'lucide-react';
import { useState } from 'react';
import { Button, Segmented } from './primitives';
import { confirm, useWorkspace } from '../workspace';
import { ScrollArea } from './ScrollArea';
import { actionHistoryRows, filterActionHistory, type ActionHistoryCategory, type ActionHistoryRow } from '../action-journal';

const categories: {value: ActionHistoryCategory; label: string}[] = [
  {value:'all', label:'Все'}, {value:'updates', label:'Обновления'}, {value:'diagnostics', label:'Диагностика'},
];
function ActionHistoryList({ rows }: { rows: ActionHistoryRow[] | null }) {
  const [category, setCategory] = useState<ActionHistoryCategory>('all');
  if (rows === null) return <p role="status">Не удалось прочитать локальный журнал действий.</p>;
  const visible = filterActionHistory(rows, category);
  return <>
    <Segmented label="Категория действий" value={category} items={categories.map(item => ({
      value:item.value, label:`${item.label} (${filterActionHistory(rows,item.value).length})`,
    }))} onChange={value => { if (categories.some(item => item.value === value)) setCategory(value as ActionHistoryCategory); }} />
    <p role="status" className="muted">Показано {visible.length} из {rows.length}</p>
    {visible.length ? <ol>{visible.map((row,i) => <li key={i}>{row.label}</li>)}</ol>
      : <p className="muted">{rows.length ? 'В этой категории пока нет записей.' : 'История пока пуста.'}</p>}
  </>;
}

// Shared entry point; no diagnostic results or update metadata are returned by this journal.
export function ActionHistoryButton({ disabled = false }: { disabled?: boolean }) {
  const ctx = useWorkspace();
  const [historyBusy, setHistoryBusy] = useState(false);
  function openHistoryDialog(rows: ActionHistoryRow[] | null) {
    ctx.dialog({
      title: 'Журнал действий',
      description: 'До 24 последних результатов обновлений и диагностики, только на этом устройстве. Без адресов, версий, времени, настроек или текста ошибок.',
      body: close => <>
        <ScrollArea label="Журнал действий" className="report-scroll">
          <div className="dialog-content">
            <ActionHistoryList rows={rows} />
          </div>
        </ScrollArea>
        <footer className="dialog-actions">
          <Button onClick={close}>Закрыть</Button>
          {!ctx.preview && ctx.invoke && <Button disabled={rows?.length === 0} kind="quiet" onClick={() => {
            close();
            confirm(ctx, 'Очистить журнал действий?', 'Удаляются только записи журнала действий. Установленная программа, настройки и подробные результаты диагностики не изменятся.', 'Очистить', () => {
              void ctx.invoke!<{cleared:boolean}>({operation:'kinqActionHistoryClear', payload:{confirmed:true}})
                .then(value => {
                  if (!value?.cleared) throw new Error('Clear was not confirmed');
                  ctx.notify('Журнал действий очищен.');
                })
                .catch(() => ctx.notify('Не удалось очистить журнал действий.', 'error'));
            });
          }}>Очистить историю</Button>}
        </footer>
      </>,
    });
  }

  async function showHistory() {
    setHistoryBusy(true);
    try {
      const events = ctx.preview || !ctx.invoke ? [] : await ctx.invoke<unknown>({operation:'kinqActionHistoryGet', payload:{}});
      openHistoryDialog(actionHistoryRows(events));
    } catch { openHistoryDialog(null); }
    finally { setHistoryBusy(false); }
  }

  return <Button icon={History} kind="quiet" busy={historyBusy} disabled={disabled || historyBusy || !!ctx.state.operation}
    onClick={() => void showHistory()}>Журнал действий</Button>;
}
