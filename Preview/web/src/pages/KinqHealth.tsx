import { Activity, CircleCheck, Globe2, History, ShieldCheck } from 'lucide-react';
import { useEffect, useState } from 'react';
import type { BackendRequest } from '../contract';
import { Button, Callout, PageHeader, Status } from '../ui/primitives';
import { confirm, useWorkspace } from '../workspace';
import { ServiceDiagnostics } from './ServiceDiagnostics';
import './kinq-health.css';

type HealthResult = { domain: string; status: string; httpStatus?: number | null; elapsedMs?: number | null; detail: string; responded?: boolean };
type HealthState = {
  defaults: string[];
  lastMeasurement?: { checkedAt: string; results: HealthResult[] } | null;
  checkpoint?: { profile: string; mode: 'service' | 'manual'; savedAt: string; version: string; valid: boolean; controlCount: number } | null;
  lastSwitch?: string | null;
};
const defaults = ['example.com', 'www.microsoft.com', 'www.cloudflare.com'];
const labels: Record<string, string> = {
  ok: 'HTTPS отвечает', 'http-error': 'Ответ HTTP с ошибкой', timeout: 'Тайм-аут', 'dns-error': 'Ошибка DNS',
  'tls-error': 'Ошибка TLS', 'network-error': 'Нет соединения', restricted: 'Непубличный адрес',
};
function humanTime(value: string) {
  const time = new Date(value);
  return Number.isNaN(time.valueOf()) ? '—' : time.toLocaleString('ru-RU');
}

export function KinqHealth() {
  const ctx = useWorkspace();
  const [domains, setDomains] = useState(defaults.join('\n'));
  const [health, setHealth] = useState<HealthState>({ defaults });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [selected, setSelected] = useState('');
  const profiles = ctx.state.components.zapret.installation?.profiles ?? [];
  const running = ctx.state.zapret === 'service' || ctx.state.zapret === 'running';
  const runningProfile = ctx.state.runningProfile;
  const switchable = profiles.filter(p => p.id !== runningProfile && !ctx.state.hidden.includes(p.id));
  const target = switchable.find(p => p.id === selected) ?? switchable[0];
  const disabled = busy || !!ctx.state.operation || ctx.preview || !ctx.invoke;
  const results = health.lastMeasurement?.results ?? [];
  const answered = results.filter(r => r.httpStatus != null).length;
  const checkpoints = health.checkpoint;
  const parsed = domains.split(/[\r\n,;]+/).map(x => x.trim()).filter(Boolean);

  useEffect(() => {
    if (ctx.preview || !ctx.invoke) return;
    let mounted = true;
    void ctx.invoke<HealthState>({ operation: 'kinqHealthGet', payload: {} }).then(value => {
      if (mounted) setHealth(value);
    }).catch(reason => {
      if (mounted) setError(reason instanceof Error ? reason.message : String(reason));
    });
    return () => { mounted = false; };
  }, [ctx.preview, ctx.invoke]);

  async function execute(request: BackendRequest) {
    if (!ctx.invoke || ctx.preview || busy) return;
    setBusy(true);
    setError('');
    try { setHealth(await ctx.invoke<HealthState>(request)); }
    catch (reason) { setError(reason instanceof Error ? reason.message : String(reason)); }
    finally { setBusy(false); }
  }

  return <div className="page kinq-health-page">
    <PageHeader title="Доступность и откат" description="Проверяйте доступ к выбранным сайтам и сохраняйте рабочие профили перед переключением." />
    {ctx.preview && <Callout tone="warn">Демонстрационный режим: сетевые запросы и переключение профилей здесь отключены.</Callout>}
    {error && <Callout tone="error"><strong>{error}</strong></Callout>}
    <ServiceDiagnostics />
    <section className="kinq-health-card">
      <div className="kinq-health-head"><div className="kinq-health-icon"><Globe2 size={22} /></div><div><h2>Проверка HTTPS-доступности</h2><p>До 8 публичных доменов, по одному в строке. Только ручная проверка заголовков HTTPS с проверкой сертификата. Без авторизации, редиректов и фонового мониторинга.</p></div></div>
      <textarea className="kinq-health-input" aria-label="Домены для проверки" rows={4} maxLength={2400} value={domains} onChange={event => setDomains(event.target.value)} placeholder="example.com" />
      <div className="kinq-health-actions"><Button icon={Activity} kind="primary" disabled={disabled || parsed.length === 0 || parsed.length > 8} onClick={() => void execute({ operation: 'kinqHealthCheck', payload: { domains: parsed } })}>Проверить</Button><Button disabled={busy} onClick={() => setDomains(defaults.join('\n'))}>Контрольные домены</Button><span className="muted">Тайм-аут до 7 с на домен</span></div>
      {health.lastMeasurement && <>
        <p className="kinq-health-summary"><CircleCheck size={16} /> HTTPS-ответы {answered} из {results.length} · {humanTime(health.lastMeasurement.checkedAt)}</p>
        <div className="kinq-health-table" role="table" aria-label="Результаты проверки">
          <div className="kinq-health-row kinq-health-tablehead" role="row"><span role="columnheader">Домен</span><span role="columnheader">Результат</span><span role="columnheader">Код / время</span></div>
          {results.map(r => <div key={r.domain} className="kinq-health-row" role="row"><strong role="cell">{r.domain}</strong><div role="cell"><Status tone={r.status === 'ok' ? 'ok' : r.status === 'http-error' || r.status === 'restricted' ? 'warn' : 'error'}>{labels[r.status] ?? r.status}</Status><small>{r.detail}</small></div><code role="cell">{r.httpStatus ?? '—'} / {r.elapsedMs ?? '—'} мс</code></div>)}
        </div>
        <p className="muted kinq-health-note">HTTP 4xx/5xx означает, что сервер ответил; это не равнозначно сетевой блокировке. Результат отражает только момент проверки, включая действующие сетевые фильтры.</p>
      </>}
    </section>
    <section className="kinq-health-card">
      <div className="kinq-health-head"><div className="kinq-health-icon"><History size={22} /></div><div><h2>Контрольная точка профиля</h2><p>Сохраняет работающий профиль той же сборки после проверки минимум двух независимых HTTPS-доменов. Не является резервной копией DNS, списков или всей системы.</p></div></div>
      {checkpoints ? <div className="kinq-health-checkpoint"><div><small>ПРОФИЛЬ</small><strong>{checkpoints.profile}</strong><p>{checkpoints.mode === 'service' ? 'Служба Windows' : 'Ручной режим'} · {checkpoints.version} · {humanTime(checkpoints.savedAt)}</p><p>Контрольных HTTPS-ответов: {checkpoints.controlCount}</p></div><Status tone={checkpoints.valid ? 'ok' : 'warn'}>{checkpoints.valid ? 'Совместима' : 'Файл или сборка изменились'}</Status></div> : <p className="muted">Контрольная точка пока не создана.</p>}
      <div className="kinq-health-actions"><Button disabled={disabled || !running || !runningProfile} onClick={() => void execute({ operation: 'kinqCheckpointSave', payload: {} })}>Сохранить текущий профиль</Button>
        <Button kind="danger" disabled={disabled || !checkpoints?.valid} onClick={() => confirm(ctx, 'Восстановить сохранённый профиль?', 'Текущий профиль или служба может быть ненадолго остановлен. Будет восстановлен сохранённый профиль, без изменения DNS, версии ядра и списков.', 'Восстановить', () => void execute({ operation: 'kinqRollback', payload: { confirmed: true } }), true)}>Откатить профиль</Button></div>
    </section>
    <section className="kinq-health-card">
      <div className="kinq-health-head"><div className="kinq-health-icon"><ShieldCheck size={22} /></div><div><h2>Безопасное переключение</h2><p>Сначала проверяет текущий профиль и сохраняет контрольную точку. После подтверждённого переключения проверяет запуск и доступность; при сбое запуска или отсутствии HTTPS-ответов от всех контрольных доменов в двух последовательных тестах возвращает прежний профиль.</p></div></div>
      <label className="kinq-health-select-label">Новый профиль<select aria-label="Профиль для безопасного переключения" disabled={disabled || !running} value={target?.id ?? ''} onChange={event => setSelected(event.target.value)}>{switchable.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}</select></label>
      <div className="kinq-health-actions"><Button kind="primary" icon={ShieldCheck} disabled={disabled || !running || !runningProfile || !target} onClick={() => target && confirm(ctx, 'Начать безопасное переключение?', 'Произойдёт короткая остановка Zapret. Перед изменением приложение проверит связь и сохранит предыдущий профиль. Откат не срабатывает на единичную недоступность сайта. Не запускайте проверку во время игры или звонка.', 'Переключить с проверкой', () => void execute({ operation: 'kinqSafeSwitch', payload: { profile: target.id, confirmed: true } }))}>Переключить с проверкой</Button><span className="muted">Работает только по подтверждению</span></div>
      <p className="kinq-health-note muted">Откат не восстанавливает сеть при аварии у провайдера; восстановление профиля подтверждает запуск, не гарантирует доступ к каждому сайту.</p>
      {health.lastSwitch && <p className="kinq-health-outcome" role="status">{health.lastSwitch}</p>}
    </section>
  </div>;
}
