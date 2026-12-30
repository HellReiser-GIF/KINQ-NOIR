// Test-only, closed byte-exact checks for the isolated manager fixture.
// A navigation/filter read must not mutate bytes. The separately triggered
// update check must append exactly one truthful event before the prior codes.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
export const journalFixture = Buffer.from('CHECK_FAILED\nDIAGNOSTIC_COMPLETED\nUPDATE_CURRENT\nCHECK_FAILED', 'ascii');
export function assertJournalUnchanged(actual, expected, phase) {
  assert(Buffer.isBuffer(actual) && Buffer.isBuffer(expected) && actual.equals(expected),
    'Unexpected action journal bytes during ' + phase);
}
export function verifyUpdateEvent(actual, outcome) {
  const permitted = outcome === 'checked-no-update' ? ['UPDATE_CURRENT'] :
    outcome === 'unavailable' ? ['CHECK_FAILED','CHECK_CANCELLED'] : [];
  const selected = permitted.find(code => actual.equals(Buffer.concat([Buffer.from(code+'\n','ascii'), journalFixture])));
  assert(selected, 'Explicit updater must prepend exactly one allowed result; outcome=' + outcome);
  return selected;
}
export function journalHash(bytes) { return createHash('sha256').update(bytes).digest('hex'); }
