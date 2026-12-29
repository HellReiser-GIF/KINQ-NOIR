import { test } from 'node:test';
import assert from 'node:assert/strict';
import { actionHistoryLabels } from './.compiled/action-journal.js';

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
