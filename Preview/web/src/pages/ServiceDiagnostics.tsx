import { Activity, Globe2 } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { Button, Callout, Status } from '../ui/primitives';
import { useWorkspace } from '../workspace';

type Service = 'youtube' | 'discord';
type Slot = 'A' | 'B';
type Row = { id: string; label: string; endpoint: string; status: string; httpStatus?: number | null; elapsedMs?: number | null; detail: string };
type Report = { service: Service; checkedAt: string; rows: Row[] };
type Saved = { report: Report; context: { mode: string; profileLabel?: string | null }; isRetry: boolean; slot: Slot };
type History = { latest: Saved[]; lastFull: Saved[]; lastSuccess: Saved[]; comparable: Record<Service, boolean> };
const empty: History = { latest: [], lastFull: [], lastSuccess: [], comparable: {youtube:false, discord:false} };
const labels: Record<string, string> = {
  ok: 'HTTPS отвечает', 'http-error': 'HTTP-ответ (транспорт доступен)', 'ws-ok': 'WebSocket Upgrade 101',
  'ws-rejected': 'WebSocket не подтверждён', timeout: 'Тайм-аут', 'dns-error': 'Ошибка DNS',
  'tls-error': 'Ошибка TLS', 'network-error': 'Нет соединения', restricted: 'Непубличный адрес',
};
const services = ['youtube','discord'] as const;
const serviceName = (s: Service) => s === 'youtube' ? 'YouTube' : 'Discord';
const pick = (items: Saved[], service: Service, slot: Slot) => items.find(x => x.report.service === service && x.slot === slot);
const retryable = (r: Row) => r.httpStatus == null && ['timeout','dns-error','tls-error','network-error'].includes(r.status);
const responses = (s: Saved) => s.report.rows.filter(r => r.httpStatus != null).length;
const time = (s: Saved) => new Date(s.report.checkedAt).toLocaleString('ru-RU');
const contextLabel = (s: Saved) => s.context.mode === 'not-confirmed' ? 'Активный профиль не подтверждён' : `${s.context.profileLabel ?? 'Активный профиль'} (${s.context.mode === 'service' ? 'служба' : 'ручной режим'})`;

export function ServiceDiagnostics() {
  const ctx = useWorkspace();
  const controller = useRef<AbortController | null>(null);
  const [busy, setBusy] = useState<Service | null>(null);
  const [history, setHistory] = useState<History>(empty);
  const [loading,setLoading] = useState(false);
  const [slot, setSlot] = useState<Slot>('A');
  const [error,setError] = useState('');
  useEffect(() => {
    if (!ctx.invoke || ctx.preview) return;
    const load = new AbortController();
    setLoading(true);
    void ctx.invoke<History>({operation:'kinqServiceDiagnosticsGet',payload:{}},load.signal).then(result => {
      if (!load.signal.aborted) setHistory(result);
    }).catch(reason => {
      if (!load.signal.aborted) setError(reason instanceof Error ? reason.message : String(reason));
    }).finally(() => { if (!load.signal.aborted) setLoading(false); });
    return () => load.abort();
  }, [ctx.preview, ctx.invoke]);
  useEffect(() => () => controller.current?.abort(), []);
  async function check(service: Service, retry = false) {
    if (!ctx.invoke || ctx.preview || controller.current || ctx.state.operation) return;
    const run = new AbortController();
    controller.current = run;
    setBusy(service);
    setError('');
    try {
      const report = await ctx.invoke<History>({ operation: 'kinqServiceDiagnostics', payload: {service,slot,retry} }, run.signal);
      if (!run.signal.aborted) setHistory(report);
    } catch (reason) {
      if (!run.signal.aborted) setError(reason instanceof Error ? reason.message : String(reason));
    } finally {
      if (controller.current === run) { controller.current = null; setBusy(null); }
    }
  }
  async function exportReport(service: Service) {
    if (!ctx.invoke || ctx.preview || ctx.state.operation) return;
    setError('');
    try {
      const result = await ctx.invoke<{saved:boolean}>({operation:'kinqServiceDiagnosticsExport', payload:{service,slot}});
      if(result.saved) ctx.notify('Обезличенный отчёт сохранён');
    } catch(reason) { setError(reason instanceof Error ? reason.message : String(reason)); }
  }
  function cancel() {
    controller.current?.abort();
    controller.current = null;
    setBusy(null);
    setError('Проверка отменена; неполный результат не сохранён.');
  }
  const disabled = loading || !!ctx.state.operation || !!busy || ctx.preview || !ctx.invoke;
  return <section className="kinq-health-card" data-testid="noir-service-diagnostics">
    <div className="kinq-health-head"><div className="kinq-health-icon"><Globe2 size={22} /></div><div>
      <h2>Диагностика YouTube и Discord</h2>
      <p>Проверка через текущий сетевой путь Windows (без системного HTTP-прокси), без смены профиля. YouTube: 14 доменов / 15 целей; Discord: 12 доменов / 13 целей. До 7 с на цель, не более двух одновременно. Полная проверка может занять до минуты. Без авторизации и загрузки медиа.</p>
    </div></div>
    <label className="kinq-health-select-label">Слот замера<select data-testid="service-diagnostics-slot" aria-label="Слот сравнения диагностики" disabled={disabled} value={slot} onChange={event => setSlot(event.target.value as Slot)}><option value="A">A</option><option value="B">B</option></select></label>
    <p className="muted">Запишите полный замер A, затем при необходимости вручную выберите другой профиль и запишите B. Слоты не переключают профиль. Приложение отмечает профиль менеджера до и после замера; маршрут трафика не доказан.</p>
    <div className="kinq-health-actions">
      <Button icon={Activity} kind="primary" disabled={disabled} onClick={() => void check('youtube')}>Проверить YouTube</Button>
      <Button icon={Activity} kind="primary" disabled={disabled} onClick={() => void check('discord')}>Проверить Discord</Button>
      {busy && <Button onClick={cancel}>Отменить</Button>}
    </div>
    {busy && <p role="status">Проверяется {serviceName(busy)}…</p>}
    {error && <Callout tone="warn">{error}</Callout>}
    {services.map(service => {
      const saved = pick(history.latest, service, slot);
      const lastSuccess = pick(history.lastSuccess, service, slot);
      const full = pick(history.lastFull, service, slot);
      const a = pick(history.lastFull,service,'A'), b = pick(history.lastFull,service,'B');
      const rows = saved?.report.rows ?? [];
      const domain = (r: Row) => new URL(r.endpoint).hostname;
      const domains = new Set(rows.map(domain));
      const respondingDomains = new Set(rows.filter(r => r.httpStatus != null).map(domain));
      const wss = rows.filter(r => r.endpoint.startsWith('wss://'));
      const repeatCount = rows.filter(retryable).length;
      return <div key={service}>
        <h3>{serviceName(service)} · слот {slot}{saved ? ' · ' + time(saved) : ''}</h3>
        {saved ? <>
          <p className="muted">{contextLabel(saved)} · {saved.isRetry ? 'Отдельный повторный замер; итоги полной проверки не изменены' : 'Полный замер'}</p>
          <p className="muted" role="status">Ответ транспорта: {respondingDomains.size}/{domains.size} доменов · HTTPS 2xx/3xx: {rows.filter(r => r.status === 'ok').length}/{rows.length - wss.length} · HTTP вне 2xx/3xx: {rows.filter(r => r.status === 'http-error').length}{wss.length ? " · WSS: " + wss.filter(r => r.status === 'ws-ok').length + "/" + wss.length : ""}</p>
          <div className="kinq-health-table" role="table" aria-label={serviceName(service) + ': отдельные проверки'}>
            {rows.map(r => <div key={r.id} className="kinq-health-row" role="row">
              <div role="cell"><strong>{r.label}</strong><small>{r.endpoint}</small></div>
              <div role="cell"><Status tone={r.status === 'ok' || r.status === 'ws-ok' ? 'ok' : r.httpStatus != null || r.status === 'restricted' ? 'warn' : 'error'}>{labels[r.status] ?? r.status}</Status><small>{r.detail}</small></div>
              <code role="cell">{r.httpStatus ?? '—'} / {r.elapsedMs ?? '—'} мс</code>
            </div>)}
          </div>
          <div className="kinq-health-actions">
            <Button disabled={disabled || repeatCount===0 || saved.context.mode==='not-confirmed'} onClick={() => void check(service,true)}>Повторить без ответа ({repeatCount})</Button>
            <Button disabled={disabled} onClick={() => void exportReport(service)}>Сохранить обезличенный отчёт</Button>
          </div>
          {saved.context.mode==='not-confirmed' && repeatCount>0 && <p className="muted">Повтор ограничен тем же подтверждённым активным профилем. Выполните полную проверку, если профиль неизвестен или изменился.</p>}
          {saved.isRetry && full && <p className="muted">Последний полный замер: {time(full)} · {responses(full)}/{full.report.rows.length} ответов транспорта.</p>}
        </> : <p className="muted">Замер ещё не сохранён.</p>}
        <p data-testid={'service-last-success-'+service} className="muted">Последний полный успешный замер транспорта: {lastSuccess ? `${time(lastSuccess)} · ${contextLabel(lastSuccess)}` : 'нет'}. HTTPS-ответы от всех целей и подтверждённый WSS, если предусмотрен.</p>
        {lastSuccess && <details><summary>Посмотреть сохранённый успешный замер</summary><ul>
          {lastSuccess.report.rows.map(r => <li key={r.id}>{r.label}: {labels[r.status] ?? r.status} · {r.httpStatus ?? '—'} / {r.elapsedMs ?? '—'} мс</li>)}
        </ul></details>}
        {a && b && <div className="kinq-health-checkpoint" data-testid={'service-comparison-'+service}>
          <div><strong>Сравнение полных замеров A / B</strong>
            <p>A: {contextLabel(a)} · {time(a)} · {responses(a)}/{a.report.rows.length} ответов</p>
            <p>B: {contextLabel(b)} · {time(b)} · {responses(b)}/{b.report.rows.length} ответов</p>
            {history.comparable[service] ? <p>Разница ответов B − A: {responses(b)-responses(a)}. Разные подтверждённые профили менеджера одной установки и режима; состояние сети могло измениться.</p> : <p>Не сравниваем разницу: нужны два полных замера с различными подтверждёнными профилями одной установки и режима.</p>}
          </div><Status tone={history.comparable[service] ? 'ok' : 'warn'}>{history.comparable[service] ? 'Два профиля' : 'Недостаточно данных'}</Status>
        </div>}
        {a && b && history.comparable[service] && <details><summary>Посмотреть сравнение отдельных целей</summary><ul>
          {a.report.rows.map(r => {const second = b.report.rows.find(other => other.id===r.id)!; return <li key={r.id}>{r.label}: A — {labels[r.status] ?? r.status} ({r.httpStatus ?? '—'} / {r.elapsedMs ?? '—'} мс); B — {labels[second.status] ?? second.status} ({second.httpStatus ?? '—'} / {second.elapsedMs ?? '—'} мс)</li>;})}
        </ul></details>}
      </div>;
    })}
    <p className="muted kinq-health-note">HTTP 4xx/5xx или редирект показывает ответ транспорта, а не исправность сервиса. Время — до заголовков, не скорость видео. CDN-серверы одного сеанса могут отличаться.</p>
    <div className="kinq-health-checkpoint"><div><strong>YouTube: видео / буферизация — не проверено</strong><p>Откройте разрешённое вам видео в приложении YouTube, выберите нужное качество и смотрите 60 секунд: отметьте начало воспроизведения и паузы вручную. HTTPS и редиректор не доказывают поток.</p></div><Status tone="warn">Вручную</Status></div>
    <div className="kinq-health-checkpoint"><div><strong>Discord: чат / голос (UDP) / трансляции — не проверено</strong><p>Даже успешный WebSocket Upgrade не подтверждает вход или голосовое соединение. В своём клиенте откройте чат, подключитесь к доступному голосовому каналу и отдельно проверьте звук и просмотр разрешённой трансляции. Мы не входим в аккаунт и не записываем звонки.</p></div><Status tone="warn">Вручную</Status></div>
  </section>;
}
