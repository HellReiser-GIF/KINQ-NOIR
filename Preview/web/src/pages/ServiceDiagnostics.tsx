import { Activity, Globe2 } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { Button, Callout, Status } from '../ui/primitives';
import { useWorkspace } from '../workspace';

type Service = 'youtube' | 'discord';
type Row = { id: string; label: string; endpoint: string; status: string; httpStatus?: number | null; elapsedMs?: number | null; detail: string };
type Report = { service: Service; checkedAt: string; rows: Row[] };
const labels: Record<string, string> = {
  ok: 'HTTPS отвечает', 'http-error': 'HTTP-ответ 4xx/5xx (транспорт доступен)', 'ws-ok': 'WebSocket Upgrade 101',
  'ws-rejected': 'WebSocket не подтверждён', timeout: 'Тайм-аут', 'dns-error': 'Ошибка DNS',
  'tls-error': 'Ошибка TLS', 'network-error': 'Нет соединения', restricted: 'Непубличный адрес',
};
export function ServiceDiagnostics() {
  const ctx = useWorkspace();
  const controller = useRef<AbortController | null>(null);
  const [busy, setBusy] = useState<Service | null>(null);
  const [reports, setReports] = useState<Partial<Record<Service,Report>>>({});
  const [error,setError] = useState('');
  useEffect(() => () => controller.current?.abort(), []);
  async function check(service: Service) {
    if (!ctx.invoke || ctx.preview || controller.current || ctx.state.operation) return;
    const run = new AbortController();
    controller.current = run;
    setBusy(service);
    setError('');
    setReports(old => ({ ...old, [service]: undefined }));
    try {
      const report = await ctx.invoke<Report>({ operation: 'kinqServiceDiagnostics', payload: {service} }, run.signal);
      if (!run.signal.aborted) setReports(old => ({ ...old, [service]:report }));
    } catch (reason) {
      if (!run.signal.aborted) setError(reason instanceof Error ? reason.message : String(reason));
    } finally {
      if (controller.current === run) { controller.current = null; setBusy(null); }
    }
  }
  function cancel() {
    controller.current?.abort();
    controller.current = null;
    setBusy(null);
    setError('Проверка отменена; неполный результат не сохранён.');
  }
  const disabled = !!ctx.state.operation || !!busy || ctx.preview || !ctx.invoke;
  return <section className="kinq-health-card" data-testid="noir-service-diagnostics">
    <div className="kinq-health-head"><div className="kinq-health-icon"><Globe2 size={22} /></div><div>
      <h2>Диагностика YouTube и Discord</h2>
      <p>Проверка через текущий сетевой путь Windows (без системного HTTP-прокси), без смены профиля. YouTube: 14 доменов / 15 целей; Discord: 12 доменов / 13 целей. До 7 с на цель, не более двух одновременно. Полная проверка может занять до минуты. Без авторизации и загрузки медиа.</p>
    </div></div>
    <div className="kinq-health-actions">
      <Button icon={Activity} kind="primary" disabled={disabled} onClick={() => void check('youtube')}>Проверить YouTube</Button>
      <Button icon={Activity} kind="primary" disabled={disabled} onClick={() => void check('discord')}>Проверить Discord</Button>
      {busy && <Button onClick={cancel}>Отменить</Button>}
    </div>
    {busy && <p role="status">Проверяется {busy === 'youtube' ? 'YouTube' : 'Discord'}…</p>}
    {error && <Callout tone="warn">{error}</Callout>}
    {(['youtube','discord'] as const).map(service => {
      const report = reports[service];
      const rows = report?.rows ?? [];
      const domain = (r: Row) => new URL(r.endpoint).hostname;
      const domains = new Set(rows.map(domain));
      const respondingDomains = new Set(rows.filter(r => r.httpStatus != null).map(domain));
      const wss = rows.filter(r => r.endpoint.startsWith('wss://'));
      return report && <div key={service}>
        <h3>{service === 'youtube' ? 'YouTube' : 'Discord'} · {new Date(report.checkedAt).toLocaleString('ru-RU')}</h3>
        <p className="muted" role="status">Ответ транспорта: {respondingDomains.size}/{domains.size} доменов · HTTPS 2xx/3xx: {rows.filter(r => r.status === 'ok').length}/{rows.length - wss.length} · HTTP 4xx/5xx: {rows.filter(r => r.status === 'http-error').length}{wss.length ? " · WSS: " + wss.filter(r => r.status === 'ws-ok').length + "/" + wss.length : ""}</p>
        <div className="kinq-health-table" role="table"  aria-label={service === 'youtube' ? 'YouTube: отдельные проверки' : 'Discord: отдельные проверки'}>
          {report.rows.map(r => <div key={r.id} className="kinq-health-row" role="row">
            <div role="cell"><strong>{r.label}</strong><small>{r.endpoint}</small></div>
            <div role="cell"><Status tone={r.status === 'ok' || r.status === 'ws-ok' ? 'ok' : r.httpStatus != null || r.status === 'restricted' ? 'warn' : 'error'}>{labels[r.status] ?? r.status}</Status><small>{r.detail}</small></div>
            <code role="cell">{r.httpStatus ?? '—'} / {r.elapsedMs ?? '—'} мс</code>
          </div>)}
        </div>
      </div>;
    })}
    <p className="muted kinq-health-note">HTTP 4xx/5xx или редирект показывает ответ транспорта, а не исправность сервиса. Время — до заголовков, не скорость видео. CDN-серверы одного сеанса могут отличаться.</p>
    <div className="kinq-health-checkpoint"><div><strong>YouTube: видео / буферизация — не проверено</strong><p>Откройте разрешённое вам видео в приложении YouTube, выберите нужное качество и смотрите 60 секунд: отметьте начало воспроизведения и паузы вручную. HTTPS и редиректор не доказывают поток.</p></div><Status tone="warn">Вручную</Status></div>
    <div className="kinq-health-checkpoint"><div><strong>Discord: чат / голос (UDP) / трансляции — не проверено</strong><p>Даже успешный WebSocket Upgrade не подтверждает вход или голосовое соединение. В своём клиенте откройте чат, подключитесь к доступному голосовому каналу и отдельно проверьте звук и просмотр разрешённой трансляции. Мы не входим в аккаунт и не записываем звонки.</p></div><Status tone="warn">Вручную</Status></div>
  </section>;
}
