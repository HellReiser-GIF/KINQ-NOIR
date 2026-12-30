import { test } from 'node:test';
import assert from 'node:assert/strict';
import { actionHistoryLabels, actionHistoryRows, filterActionHistory } from './.compiled/action-journal.js';

test('Journal displays fixed labels in order, preserving repeated operations', () => {
  assert.deepEqual(actionHistoryLabels(['UPDATE_CURRENT','UPDATE_CURRENT','CHECK_FAILED']), [
    'Более новая версия не найдена','Более новая версия не найдена','Проверка или загрузка не завершена: ошибка']);
  assert.deepEqual(actionHistoryLabels([]), []);
});
test('Journal refuses raw text, unknown codes, prototype names, numeric and overlong data', () => {
  for (const bad of [null, {}, ['https://private.invalid/secret'], ['__proto__'], [0], Array(25).fill('UPDATE_CURRENT')])
    assert.equal(actionHistoryLabels(bad), null);
});

test('Mixes diagnostic completion, cancellation and failure without claiming service success', () => {
  assert.deepEqual(actionHistoryLabels(['DIAGNOSTIC_CANCELLED','DIAGNOSTIC_FAILED','DIAGNOSTIC_COMPLETED','UPDATE_CURRENT']), [
    'Диагностика отменена','Диагностика не завершена',
    'Диагностика завершена; это не подтверждение работы сервиса','Более новая версия не найдена']);
  assert.equal(actionHistoryLabels(['DIAGNOSTIC_COMPLETED private-target']), null);
});


test('Category filters retain original order and duplicates without mutating history', () => {
  const rows=actionHistoryRows(['UPDATE_CURRENT','DIAGNOSTIC_COMPLETED','CHECK_FAILED','DIAGNOSTIC_COMPLETED']);
  const original=structuredClone(rows);
  assert.deepEqual(filterActionHistory(rows,'updates').map(row=>row.label), [
    'Более новая версия не найдена','Проверка или загрузка не завершена: ошибка']);
  assert.equal(filterActionHistory(rows,'diagnostics').length,2);
  assert.deepEqual(filterActionHistory(rows,'all'),original);
  assert.deepEqual(rows,original);
});
test('Category parsing refuses any invalid journal and handles empty categories', () => {
  assert.equal(actionHistoryRows(['DIAGNOSTIC_CANCELLED','private-url']),null);
  assert.deepEqual(filterActionHistory(actionHistoryRows(['UPDATE_VERIFIED']),'diagnostics'),[]);
  assert.deepEqual(filterActionHistory(actionHistoryRows([]),'updates'),[]);
});
