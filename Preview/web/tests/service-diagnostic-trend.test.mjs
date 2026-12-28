import test from 'node:test';
import assert from 'node:assert/strict';
import {diagnosticStatus, trendSummary, latencyText} from './.compiled/service-diagnostic-trend.js';

const point = (changes={}) => ({service:'youtube',slot:'A',checkedAt:'2026-01-01T00:00:00Z',
  targets:15,responded:13,noResponse:1,skipped:1,httpErrors:1,webSocketRejected:0,timedResponses:13,medianResponseMs:80,...changes});

test('DNS, timeouts, TLS errors are not skipped; restricted is not a failure',()=>{
  for (const status of ['timeout','dns-error','tls-error','network-error']) assert.equal(diagnosticStatus(status).category,'no-response');
  assert.equal(diagnosticStatus('restricted').category,'skipped');
  assert.equal(diagnosticStatus('http-error').category,'response');
  assert.equal(diagnosticStatus('ws-rejected').category,'response');
  assert.equal(diagnosticStatus('unrecognized').category,'unknown');
});
test('Response percentage excludes skipped targets and aggregates observed attempts',()=>{
  const data=trendSummary([point(),point({responded:10,noResponse:3,skipped:2})]);
  assert.deepEqual(data,{targets:30,responded:23,noResponse:4,skipped:3,attempted:27,percentage:85});
});
test('All skipped is unknown, all attempted without a reply is zero',()=>{
  assert.equal(trendSummary([point({responded:0,noResponse:0,skipped:15})]).percentage,null);
  assert.equal(trendSummary([]).percentage,null);
  assert.equal(trendSummary([point({responded:0,noResponse:15,skipped:0})]).percentage,0);
});
test('No timing is not displayed as 0 ms; genuine measured zero remains visible',()=>{
  assert.equal(latencyText(point({timedResponses:0,medianResponseMs:null})),'Нет измерений');
  assert.match(latencyText(point({medianResponseMs:0,timedResponses:1})),/^0 мс/);
});
