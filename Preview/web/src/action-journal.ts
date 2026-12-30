// Fixed labels only, not a generic raw-log viewer.
const labels: Readonly<Record<string, string>> = Object.freeze({
  UPDATE_CURRENT: 'Более новая версия не найдена',
  UPDATE_VERIFIED: 'Файл обновления загружен, SHA-256 проверен',
  CHECK_FAILED: 'Проверка или загрузка не завершена: ошибка',
  CHECK_CANCELLED: 'Проверка или загрузка отменена',
  LAUNCH_REQUESTED: 'Запуск новой сборки запрошен',
  INSTALL_FAILED: 'Подготовка или запуск новой сборки не завершены: ошибка',
  INSTALL_CANCELLED: 'Установка отменена',
  STAGED_CLEAR_REQUESTED: 'Очистка загруженного обновления запрошена',
  DIAGNOSTIC_COMPLETED: 'Диагностика завершена; это не подтверждение работы сервиса',
  DIAGNOSTIC_FAILED: 'Диагностика не завершена',
  DIAGNOSTIC_CANCELLED: 'Диагностика отменена',
});
export type ActionHistoryCategory = 'all' | 'updates' | 'diagnostics';
export type ActionHistoryRow = { label: string; category: Exclude<ActionHistoryCategory, 'all'> };
const diagnosticCodes = new Set(['DIAGNOSTIC_COMPLETED', 'DIAGNOSTIC_FAILED', 'DIAGNOSTIC_CANCELLED']);
export function actionHistoryRows(value: unknown): ActionHistoryRow[] | null {
  if (!Array.isArray(value) || value.length > 24) return null;
  if (!value.every(x => typeof x === 'string' && Object.hasOwn(labels, x))) return null;
  return value.map(x => ({ label: labels[x], category: diagnosticCodes.has(x) ? 'diagnostics' : 'updates' }));
}
export function filterActionHistory(rows: readonly ActionHistoryRow[], category: ActionHistoryCategory): ActionHistoryRow[] {
  return rows.filter(row => category === 'all' || row.category === category);
}
export function actionHistoryLabels(value: unknown): string[] | null {
  return actionHistoryRows(value)?.map(row => row.label) ?? null;
}
