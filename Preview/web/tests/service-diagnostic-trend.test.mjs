import test from 'node:test';
import assert from 'node:assert/strict';
import {diagnosticStatus, trendSummary, latencyText, filterDiagnosticRows, shortDiagnosticReport} from './.compiled/service-diagnostic-trend.js';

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

test('Display filters preserve the report and distinguish HTTP replies with errors from success',()=>{
  const rows = Object.freeze(['ok','ws-ok','http-error','ws-rejected','timeout','restricted','dns-error','unrecognized'].map((status,id)=>Object.freeze({status,id})));
  assert.deepEqual(filterDiagnosticRows(rows,'all'),rows);
  assert.deepEqual(filterDiagnosticRows(rows,'successful').map(r=>r.id),[0,1]);
  assert.deepEqual(filterDiagnosticRows(rows,'attention').map(r=>r.id),[2,3,4,6,7]);
  assert.deepEqual(filterDiagnosticRows(rows,'skipped').map(r=>r.id),[5]);
  assert.deepEqual(filterDiagnosticRows([],'attention'),[]);
  assert.equal(rows.length,8);
});

test('Short report uses full selected-slot checks only; raw data never copied',()=>{
  const rows = [{status:'ok',httpStatus:200,endpoint:'https://private.example/token',detail:'SECRET'},
    {status:'http-error',httpStatus:403},{status:'ws-rejected',httpStatus:400},{status:'timeout'},
    {status:'restricted',httpStatus:null}];
  const a = {slot:'A',isRetry:false,context:{profileLabel:'PRIVATE'},report:{service:'youtube',checkedAt:'2026-01-01',rows}};
  const report=shortDiagnosticReport([a,{...a,slot:'B'},{...a,isRetry:true}], 'A');
  assert.match(report,/YouTube: целей 5; ответов 3; успешных проверок 1; без ответа 1; не проверено 1/);
  assert.match(report,/Discord: полного замера нет/);
  assert.match(report,/Вход, видео и голос не проверялись/);
  assert.doesNotMatch(report,/SECRET|PRIVATE|private\.example|2026-01-01|token/);
  assert.equal(shortDiagnosticReport([{...a,isRetry:true}], 'A'),null);
  assert.equal(shortDiagnosticReport([a], 'B'),null);
});
