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
