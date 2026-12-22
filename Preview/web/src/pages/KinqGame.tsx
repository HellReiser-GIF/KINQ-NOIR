import { Gamepad2, LockKeyhole, RefreshCw, ShieldCheck, ShieldOff } from 'lucide-react';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Button, Callout, PageHeader, Status, Switch } from '../ui/primitives';
import { confirm, useWorkspace } from '../workspace';

export interface KinqGameState {
  enabled: boolean;
  processes: string[];
  active: boolean;
  detected: string[];
  checkError: string | null;
}

const defaults = [
  'PathOfExile.exe', 'PathOfExileSteam.exe', 'PathOfExile_x64.exe', 'PathOfExile_x64Steam.exe',
  'PathOfExileEpic.exe', 'PathOfExile_x64Epic.exe',
  'PathOfExile2.exe', 'PathOfExile2Steam.exe', 'PathOfExile2_x64.exe', 'PathOfExile2_x64Steam.exe',
  'PathOfExile2Epic.exe', 'PathOfExile2_x64Epic.exe',
];

export function KinqGame() {
  const workspace = useWorkspace();
  const { invoke, preview, notify, registerDirty } = workspace;
  const [state, setState] = useState<KinqGameState | null>(null);
  const [enabled, setEnabled] = useState(true);
  const [text, setText] = useState(defaults.join('\n'));
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const first = useRef(true);
  const pending = useRef(false);
  const dirty = state !== null && (enabled !== state.enabled || text !== state.processes.join('\n'));
  const normalize = (value: string) => value.split(/\r?\n/).map(x => x.trim()).filter(Boolean);
  const invalid = normalize(text).length === 0 || normalize(text).length > 64 ||
    normalize(text).some(x => !/^[\p{L}\p{Nd}_() .-]{1,104}$/u.test(x) || x.startsWith('.') || x.endsWith('.'));

  const refresh = useCallback(async () => {
    if (pending.current) return;
    if (preview || !invoke) {
      if (first.current) {
        const fixture = { enabled: true, processes: defaults, active: false, detected: [], checkError: null };
        setState(fixture);
        setEnabled(fixture.enabled);
        setText(fixture.processes.join('\n'));
        first.current = false;
      }
      return;
    }
    pending.current = true;
    try {
      const result = await invoke<KinqGameState>({ operation: 'kinqGameStatus', payload: {} });
      setState(result);
      if (first.current) {
        setEnabled(result.enabled);
        setText(result.processes.join('\n'));
        first.current = false;
      }
      setError('');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Не удалось получить состояние защиты.');
    } finally { pending.current = false; }
  }, [invoke, preview]);

  useEffect(() => {
    void refresh();
    const timer = window.setInterval(() => { void refresh(); }, 5000);
    return () => window.clearInterval(timer);
  }, [refresh]);

  useEffect(() => {
    registerDirty(dirty);
    return () => registerDirty(false);
  }, [dirty, registerDirty]);

  async function save() {
    if (invalid || busy) return;
    setBusy(true);
    setError('');
    try {
      const result = preview || !invoke
        ? { enabled, processes: normalize(text), detected: [], active: false, checkError: null }
        : await invoke<KinqGameState>({ operation: 'kinqGameSave', payload: { enabled, processes: normalize(text) } });
      setState(result);
      setEnabled(result.enabled);
      setText(result.processes.join('\n'));
      notify('Игровой режим сохранён.');
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Не удалось сохранить игровой режим.');
      notify('Настройки не сохранены.', 'error');
    } finally { setBusy(false); }
  }

  function submit() {
    if (state?.active && dirty) {
      confirm(workspace, 'Изменить игровой режим во время игры?',
        'Изменение списка или выключение защиты может разрешить сетевые операции, которые нарушат игровое соединение.',
        'Изменить', () => void save(), true);
    } else void save();
  }

  return <section className="page settings-page" aria-label="Игровая защита">
    <PageHeader title="Игровая защита" description="Сохраняет стабильность интернет-соединения во время игры.">
      <Button icon={RefreshCw} onClick={() => void refresh()}>Обновить статус</Button>
    </PageHeader>
    <div className="overview-primary" style={{ gridTemplateColumns: '80px minmax(0,1fr)', marginBottom: 18 }}>
      <div className="overview-signal" data-tone={state?.active ? 'ok' : 'muted'}><Gamepad2 size={32} /></div>
      <div className="overview-head">
        <div className="kinq-eyebrow"><span className="kinq-live" data-tone={state?.active ? 'ok' : 'muted'} /> GAME GUARD</div>
        <h2>{!state ? 'Читаем состояние…' : state.checkError ? 'Проверка недоступна' : state.active ? 'Подключение защищено' : state.enabled ? 'В ожидании игры' : 'Защита выключена'}</h2>
        <p>{state?.active
          ? 'Сетевые переключения и тесты заблокированы до закрытия выбранных игр.'
          : 'При обнаружении указанного процесса приложение заблокирует рискованные сетевые действия.'}</p>
        <div className="actions" style={{ marginTop: 10 }}>
          <Status tone={state?.active ? 'ok' : 'muted'}>{!state ? 'Проверяем' : state.active ? 'Активна' : state.enabled ? 'Готова' : 'Выключена'}</Status>
          {state?.detected.map(name => <span key={name}>{name}</span>)}
        </div>
      </div>
    </div>
    {preview && <Callout>Демонстрационные данные. Реальные процессы не проверяются в предпросмотре.</Callout>}
    {state?.checkError && <Callout tone="error">{state.checkError} Отредактируйте настройки и сохраните их.</Callout>}
    {error && <Callout tone="error">{error}</Callout>}
    <div className="kinq-build-card" style={{ alignItems: 'flex-start', marginTop: 16 }}>
      <div style={{ flex: 1 }}>
        <h2>Защищать при запуске игры</h2>
        <p>Проверка только по именам процессов из списка. Игра и сетевой драйвер не изменяются.</p>
      </div>
      <Switch label="Защищать при запуске игры" checked={enabled} onChange={setEnabled} disabled={busy}/>
    </div>
    <div className="kinq-build-card" style={{ display: 'block' }}>
      <h2>Список игровых процессов</h2>
      <p>По одному имени EXE в строке. По умолчанию включены распространённые имена Path of Exile 2 и его версий Steam/Epic.</p>
      <textarea aria-label="Имена игровых процессов" value={text} onChange={event => setText(event.target.value)} rows={9}
        style={{ width:'100%', marginTop:12, border:'1px solid var(--line)', borderRadius:10, background:'var(--field)', color:'var(--text)', resize:'vertical', padding:12, font:'12px var(--mono)' }}
        disabled={busy}/>
      {invalid && <Callout tone="warn">Укажите от 1 до 64 корректных имён файлов .exe без пути.</Callout>}
      <div className="actions" style={{ marginTop:12, justifyContent:'space-between' }}>
        <Button onClick={() => setText(defaults.join('\n'))} disabled={busy}>Вернуть список PoE</Button>
        <Button icon={enabled ? ShieldCheck : ShieldOff} kind="primary" onClick={submit} disabled={busy || invalid || (!dirty && !state?.checkError)}>Сохранить</Button>
      </div>
    </div>
    <div className="kinq-build-card"><LockKeyhole size={28}/><div>
      <h2>Что защищено</h2>
      <p>Запуск, остановка и перезапуск Zapret; смена стратегии или службы; DNS и системные списки; обновления компонентов и профилирование.
      Если игра запустится во время теста, проверка будет отменена и предыдущий режим восстановлен стандартным механизмом Zapret.</p>
      <p>Просмотр журнала и статуса остаётся доступен.</p>
    </div></div>
  </section>;
}
