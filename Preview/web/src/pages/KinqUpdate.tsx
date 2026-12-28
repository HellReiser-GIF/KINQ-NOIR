import { Download, RefreshCw, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { Button, Callout } from '../ui/primitives';
import { useWorkspace } from '../workspace';
import { ActionHistoryButton } from '../ui/ActionHistoryButton';

type UpdateResult = {
  current: string; available: boolean; version?: string; size?: number; sha256?: string;
};

export function KinqUpdate() {
  const ctx = useWorkspace();
  const version = ctx.state.components.manager.installed || '1.3.8';
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<UpdateResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [checkedAt, setCheckedAt] = useState<Date | null>(null);
  const [removed, setRemoved] = useState(false);
  const progress = ctx.state.operation || (busy ? 'Проверка обновлений KINQ NOIR' : '');

  async function check() {
    setBusy(true); setError(null); setResult(null); setCheckedAt(null); setRemoved(false);
    try {
      if (ctx.preview || !ctx.invoke) {
        return;
      }
      const update = await ctx.invoke<UpdateResult>({ operation: 'kinqCheckUpdate', payload: {} });
      setResult(update);
      setCheckedAt(new Date());
      if (update.available) {
        ctx.dialog({
          title: `Установить KINQ NOIR ${update.version}?`,
          description: 'Новая сборка скачана с официального GitHub и проверена по SHA-256. Программа сохранит настройки, завершит текущее окно и запустит новую версию. Предыдущая сборка и работающий сетевой движок останутся без изменений.',
          body: close => <>
            <div className="dialog-content">
              <p><ShieldCheck size={18} aria-hidden /> Контрольная сумма SHA-256 проверена</p>
              <p className="muted">Объём: {((update.size || 0) / 1048576).toFixed(1)} МБ. Для запуска новой сборки требуется подтверждение.</p>
            </div>
            <footer className="dialog-actions">
              <Button onClick={close}>Позже</Button>
              <Button kind="primary" icon={Download} onClick={() => {close(); void install();}}>Установить и перезапустить</Button>
            </footer>
          </>,
        });
      }
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Не удалось проверить обновление.');
    } finally { setBusy(false); }
  }

  async function install() {
    if (!ctx.invoke) return;
    setBusy(true); setError(null);
    try { await ctx.invoke({ operation: 'kinqInstallUpdate', payload: { confirmed: true } }); }
    catch (e) { setError(e instanceof Error ? e.message : 'Не удалось установить обновление.'); }
    finally { setBusy(false); }
  }
  async function cancel() {
    if (ctx.invoke && !ctx.preview) {
      try { await ctx.invoke({ operation: 'kinqCancelUpdate', payload: {} }); }
      catch (e) { setError(e instanceof Error ? e.message : 'Не удалось отменить загрузку.'); return; }
    }
    setResult(null);
    setRemoved(true);
  }

  return <article className="kinq-update-card">
    <div className="kinq-update-header">
      <div>
        <h2>KINQ NOIR · {version}</h2>
        <p>Проверка официальных Windows-сборок на GitHub. Если версия новее, загрузка начнётся автоматически, установка — только после подтверждения.</p>
      </div>
      <Button data-testid="kinq-check-updates" icon={RefreshCw} kind="primary" busy={busy} disabled={!!ctx.state.operation || busy}
        onClick={() => void check()}>Проверить обновления</Button>
    </div>
    <div role="status" aria-live="polite" data-testid="kinq-update-status">
      {busy && <p className="muted">{progress}</p>}
      {!busy && !error && !result && !removed && <p className="muted">{ctx.preview || !ctx.invoke ? 'Демонстрация: проверка не выполнялась.' : 'Обновления в этом окне ещё не проверялись.'}</p>}
      {!busy && result && (result.available
        ? <><p>Версия {result.version} загружена · SHA-256 проверен</p>
          <p className="muted">Объём: {((result.size ?? 0) / 1048576).toFixed(1)} МБ · ожидает подтверждения установки.</p>
          {result.sha256 && <details><summary>Проверенная контрольная сумма SHA-256</summary><code style={{overflowWrap:'anywhere'}}>{result.sha256}</code></details>}
          <p className="muted">Список изменений не включён в проверенные данные этого обновления.</p></>
        : <p>В опубликованном каталоге более новая версия не найдена.</p>)}
      {!busy && removed && <p className="muted">Загруженное обновление удалено. Установленная версия не изменилась.</p>}
      {checkedAt && <p className="muted">Последняя проверка в этом окне: {checkedAt.toLocaleString('ru-RU')}</p>}
    </div>
    {!ctx.preview && version === '1.3.8' && <details className="kinq-candidate-changelog">
      <summary>Изменения версии 1.3.8</summary>
      <ul><li>История полных ручных проверок с количеством ответов, пропусков и измеренным временем.</li>
        <li>Более понятные состояния диагностики, таблица и визуальные полосы наблюдений.</li>
        <li>Уточнение состояния обновления, времени проверки и проверенной суммы загруженного архива.</li>
        <li>Расширенные проверки YouTube и Discord, раздельные счётчики результатов и ответов.</li>
        <li>Фильтры измерений и быстрый поиск по разделам приложения.</li>
        <li>Локальный журнал результатов обновлений и ручной диагностики.</li></ul>
      <p className="muted">Ответы проверенных узлов не гарантируют работу воспроизведения видео или голосового чата.</p>
    </details>}
    <ActionHistoryButton disabled={busy} />
    {error && <div role="alert" data-testid="kinq-update-error"><Callout tone="error"><strong>Ошибка обновления</strong><p>{error}</p></Callout></div>}
    {!busy && result?.available && <div className="actions">
      <Button icon={Download} disabled={!!ctx.state.operation}
        onClick={() => ctx.dialog({title:'Установить загруженное обновление?',
          description:'Настройки сохранятся, старая сборка останется. Программа перезапустится из отдельной папки новой версии.',
          body: close => <footer className="dialog-actions"><Button onClick={close}>Отмена</Button>
            <Button kind="primary" onClick={() => {close(); void install();}}>Установить и перезапустить</Button>
          </footer>})}>Установить обновление</Button>
      <Button kind="quiet" disabled={!!ctx.state.operation} onClick={() => void cancel()}>Удалить загруженный файл</Button>
    </div>}
  </article>;
}
