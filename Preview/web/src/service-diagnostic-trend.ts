export type TrendPoint = {
  service: 'youtube' | 'discord'; slot: 'A' | 'B'; checkedAt: string;
  targets: number; responded: number; noResponse: number; skipped: number; httpErrors: number;
  webSocketRejected: number; timedResponses: number; medianResponseMs: number | null;
};

export function diagnosticStatus(status: string) {
  switch (status) {
    case 'ok': return {label:'HTTPS отвечает', tone:'ok' as const, category:'response'};
    case 'http-error': return {label:'HTTP-ответ (не 2xx/3xx)', tone:'warn' as const, category:'response'};
    case 'ws-ok': return {label:'WebSocket Upgrade 101', tone:'ok' as const, category:'response'};
    case 'ws-rejected': return {label:'WebSocket не подтверждён', tone:'warn' as const, category:'response'};
    case 'restricted': return {label:'Не проверено: непубличный адрес', tone:'warn' as const, category:'skipped'};
    case 'timeout': return {label:'Тайм-аут', tone:'error' as const, category:'no-response'};
    case 'dns-error': return {label:'Ошибка DNS', tone:'error' as const, category:'no-response'};
    case 'tls-error': return {label:'Ошибка TLS', tone:'error' as const, category:'no-response'};
    case 'network-error': return {label:'Нет соединения', tone:'error' as const, category:'no-response'};
    default: return {label:'Неизвестный результат', tone:'warn' as const, category:'unknown'};
  }
}

export function trendSummary(items: TrendPoint[]) {
  const total = items.reduce((a,p) => ({
    targets: a.targets + p.targets, responded: a.responded + p.responded,
    noResponse: a.noResponse + p.noResponse, skipped: a.skipped + p.skipped,
  }), {targets:0, responded:0, noResponse:0, skipped:0});
  const attempted = total.responded + total.noResponse;
  return {...total, attempted, percentage:attempted === 0 ? null : Math.round(100 * total.responded / attempted)};
}

export function latencyText(p: TrendPoint) {
  if (p.medianResponseMs == null || p.timedResponses === 0) return 'Нет измерений';
  return `${p.medianResponseMs.toLocaleString('ru-RU', {maximumFractionDigits:1})} мс (${p.timedResponses} ответов)`;
}

/** Presentation only: never affects the stored report, retry set, or probe targets. */
export type ResultFilter = 'all' | 'successful' | 'attention' | 'skipped';
export function filterDiagnosticRows<T extends {status: string}>(rows: readonly T[], filter: ResultFilter): T[] {
  return rows.filter(row => {
    const category = diagnosticStatus(row.status).category;
    const success = row.status === 'ok' || row.status === 'ws-ok';
    switch (filter) {
      case 'successful': return success;
      case 'skipped': return category === 'skipped';
      case 'attention': return !success && category !== 'skipped';
      default: return true;
    }
  });
}

/** A small, intentionally redacted report built only from counts in the last full check. */
type SummaryRow = { status: string; httpStatus?: number | null };
type FullReport = { slot: 'A' | 'B'; isRetry: boolean; report: { service: 'youtube' | 'discord'; rows: readonly SummaryRow[] } };
export function shortDiagnosticReport(records: readonly FullReport[], slot: 'A' | 'B'): string | null {
  const relevant = records.filter(record => record.slot === slot && !record.isRetry);
  const lines: string[] = [];
  for (const service of ['youtube', 'discord'] as const) {
    const record = relevant.find(r => r.report.service === service);
    const name = service === 'youtube' ? 'YouTube' : 'Discord';
    if (!record || record.report.rows.length === 0) {
      lines.push(name + ': полного замера нет');
      continue;
    }
    const rows = record.report.rows;
    const skipped = rows.filter(r => diagnosticStatus(r.status).category === 'skipped').length;
    const responses = rows.filter(r => diagnosticStatus(r.status).category !== 'skipped'
      && Number.isInteger(r.httpStatus) && r.httpStatus! >= 100 && r.httpStatus! <= 599).length;
    const success = rows.filter(r => r.status === 'ok' || r.status === 'ws-ok').length;
    lines.push(name + ': целей ' + rows.length + '; ответов ' + responses + '; успешных проверок ' + success
      + '; без ответа ' + (rows.length - skipped - responses) + '; не проверено ' + skipped);
  }
  if (!relevant.some(r => ['youtube','discord'].includes(r.report.service) && r.report.rows.length > 0)) return null;
  return ['KINQ NOIR — краткая сводка · слот ' + (slot === 'B' ? 'B' : 'A'), ...lines,
    'Только последние полные замеры. Вход, видео и голос не проверялись.'].join('\n');
}
