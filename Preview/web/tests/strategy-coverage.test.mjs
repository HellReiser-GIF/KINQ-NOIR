import test from 'node:test';
import assert from 'node:assert/strict';
import { targetsMatch, standardSummary, standardValue } from './.compiled/probe.js';
test('Coverage target plans must match without duplicates',()=>{
 assert.equal(targetsMatch(['a','b'],['b','a']),true);
 assert.equal(targetsMatch(['a','a'],['a','b']),false);
 assert.equal(targetsMatch(['a','b'],['a','b','c']),false);
});
test('HTTP error code remains a response, not a functional success',()=>{
 assert.equal(standardValue({status:'ERROR',httpCode:403},'http'),'ERROR · HTTP 403');
 assert.equal(standardValue({status:'TIMEOUT'},'http'),'TIMEOUT');
});
test('Expanded diagnostic response counts are distinct from profile score',()=>{
 const metrics={passed:8,total:9,latency:80,respondedTargets:35,checkedTargets:38};
 assert.deepEqual(standardSummary({status:'partial',metrics}),metrics);
});
