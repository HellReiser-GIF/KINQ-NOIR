import { History } from 'lucide-react';
import { useState } from 'react';
import { Button } from './primitives';
import { confirm, useWorkspace } from '../workspace';
import { ScrollArea } from './ScrollArea';
import { actionHistoryLabels } from '../action-journal';

// Shared entry point; no diagnostic results or update metadata are returned by this journal.
export function ActionHistoryButton({ disabled = false }: { disabled?: boolean }) {
  const ctx = useWorkspace();
  const [historyBusy, setHistoryBusy] = useState(false);
  function openHistoryDialog(names: string[] | null) {
    ctx.dialog({
      title: 'Журнал действий',
      description: 'До 24 последних результатов обновлений и диагностики, только на этом устройстве. Без адресов, версий, времени, настроек или текста ошибок.',
      body: close => <>
        <ScrollArea label="Журнал действий" className="report-scroll">
          <div className="dialog-content">
            {names === null ? <p role="status">Не удалось прочитать локальный журнал действий.</p>
              : names.length ? <ol>{names.map((name,i) => <li key={i}>{name}</li>)}</ol>
              : <p className="muted">История пока пуста.</p>}
          </div>
        </ScrollArea>
        <footer className="dialog-actions">
          <Button onClick={close}>Закрыть</Button>
          {!ctx.preview && ctx.invoke && <Button disabled={names?.length === 0} kind="quiet" onClick={() => {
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
      openHistoryDialog(actionHistoryLabels(events));
    } catch { openHistoryDialog(null); }
    finally { setHistoryBusy(false); }
  }

  return <Button icon={History} kind="quiet" busy={historyBusy} disabled={disabled || historyBusy || !!ctx.state.operation}
    onClick={() => void showHistory()}>Журнал действий</Button>;
}
