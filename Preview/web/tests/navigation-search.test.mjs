import test from 'node:test';
import assert from 'node:assert/strict';
import { searchNavigation } from './.compiled/navigation-search.js';

const entries = [
  { id: 'updates', label: 'Компоненты', keywords: 'обновление версия' },
  { id: 'diagnostics', label: 'Диагностика', keywords: 'отчёт Discord' },
  { id: 'settings', label: 'Настройки', keywords: 'тема обновление' },
];
const ids = result => result.map(entry => entry.id);

test('section search: empty and spaces preserve order', () => {
  assert.deepEqual(ids(searchNavigation(entries, '  ')), ['updates','diagnostics','settings']);
});
test('section search: case insensitive, Cyrillic ё and keywords', () => {
  assert.deepEqual(ids(searchNavigation(entries, 'ОТЧЕТ discord')), ['diagnostics']);
  assert.deepEqual(ids(searchNavigation(entries, 'ОБНОВЛ')), ['updates','settings']);
});
test('section search: all tokens match a single section', () => {
  assert.deepEqual(ids(searchNavigation(entries, 'версия тема')), []);
  assert.deepEqual(ids(searchNavigation(entries, 'версия ОБНОВЛЕНИЕ')), ['updates']);
});
test('section search: treats markup and regex as literal text', () => {
  assert.deepEqual(searchNavigation(entries, '<script>.*'), []);
});
