import { test } from 'node:test';
import assert from 'node:assert/strict';
import { journalFixture,assertJournalUnchanged,verifyUpdateEvent,journalHash } from './windows-journal-check.mjs';
function append(code) { return Buffer.concat([Buffer.from(code+'\n','ascii'),journalFixture]); }
test('exact fixture stays byte-identical across navigation and filtering', () => {
 assertJournalUnchanged(Buffer.from(journalFixture),journalFixture,'filter');
 assert.throws(()=>assertJournalUnchanged(append('UPDATE_CURRENT'),journalFixture,'filter'),/Unexpected action journal bytes/);
 assert.throws(()=>assertJournalUnchanged(Buffer.from(journalFixture.toString().replaceAll('\n','\r\n')),journalFixture,'filter'));
});
test('successful catalog check must prepend exactly one current-version code', () => {
 assert.equal(verifyUpdateEvent(append('UPDATE_CURRENT'),'checked-no-update'),'UPDATE_CURRENT');
 for(const bad of [journalFixture,append('CHECK_FAILED'),append('UPDATE_VERIFIED'),Buffer.concat([Buffer.from('UPDATE_CURRENT\n'),append('UPDATE_CURRENT')]),Buffer.from('UPDATE_CURRENT\nCHECK_FAILED')])
  assert.throws(()=>verifyUpdateEvent(bad,'checked-no-update'),/exactly one/);
});
test('unavailable catalog must prepend exactly one failure or cancellation, not success', () => {
 for(const code of ['CHECK_FAILED','CHECK_CANCELLED'])assert.equal(verifyUpdateEvent(append(code),'unavailable'),code);
 assert.throws(()=>verifyUpdateEvent(append('UPDATE_CURRENT'),'unavailable'));
 assert.throws(()=>verifyUpdateEvent(append('CHECK_FAILED'),'unexpected'));
});
test('after-updater bytes retained exactly across soak', () => {
 const after=append('UPDATE_CURRENT');
 assertJournalUnchanged(Buffer.from(after),after,'soak');
 assert.throws(()=>assertJournalUnchanged(journalFixture,after,'soak'));
 assert.throws(()=>assertJournalUnchanged(Buffer.concat([after,Buffer.from('\nCHECK_FAILED')]),after,'soak'));
 assert.notEqual(journalHash(journalFixture),journalHash(after));
});
