import assert from 'node:assert/strict';
import { test } from 'node:test';
import { defaultLayout, layoutStorageKey, optionalPages, optionalCards, requiredPages, sanitizeLayout,
  readLayout, persistLayout, isPageVisible, isCardVisible, setPageVisibility, setCardVisibility } from './.compiled/interface-layout.js';

test('safe default for missing, corrupt, unsupported or malformed preferences', () => {
  for (const invalid of [null, undefined, [], 17, '', {}, { schema: 2, mode: 'advanced', pages: [], cards: [] },
    { schema: 1, mode: 'future', pages: [], cards: [] }, {schema: 1, mode:'advanced',pages:null,cards:[]}]) {
    assert.deepEqual(sanitizeLayout(invalid), defaultLayout());
  }
  for (const raw of [null,'','invalid','{',' '.repeat(4097)]) {
    assert.deepEqual(readLayout({ getItem: () => raw }), { layout: defaultLayout(), available: true });
  }
});
test('sanitizer stores only fixed IDs, removes duplicates and unknown/required/sensitive fields', () => {
  const raw={schema:1,mode:'custom',pages:['diagnostics','overview','unknown','split','split',{},'__proto__'],
    cards:['recentActivity','technicalMetrics','recentActivity','password',null], route:'bad', secrets:'ignored'};
  assert.deepEqual(sanitizeLayout(raw),{schema:1,mode:'custom',pages:['split','diagnostics'],cards:['technicalMetrics','recentActivity']});
});
test('all 4096 custom page-card subsets preserve mandatory routes and conditionally expose critical diagnostics', () => {
  const all=[...optionalPages,...optionalCards];
  for (let mask=0;mask<2**all.length;mask++) {
    const layout={schema:1,mode:'custom',pages:optionalPages.filter((_,i)=>mask&(1<<i)),
      cards:optionalCards.filter((_,i)=>mask&(1<<(i+optionalPages.length)))};
    for (const critical of [false,true]) {
      for (const page of requiredPages) assert.equal(isPageVisible(layout,page,critical),true);
      for (const page of optionalPages) assert.equal(isPageVisible(layout,page,critical),layout.pages.includes(page)||(critical&&page==='diagnostics'));
      for (const card of optionalCards) assert.equal(isCardVisible(layout,card),layout.cards.includes(card));
    }
  }
});
test('simple and advanced ignore retained custom choices, custom remains available after mode changes',()=>{
  const custom={...defaultLayout(),mode:'custom',pages:['split'],cards:['services']};
  for(const mode of ['simple','advanced']) {
    const layout={...custom,mode};
    for(const page of optionalPages) assert.equal(isPageVisible(layout,page),mode==='advanced');
    for(const card of optionalCards) assert.equal(isCardVisible(layout,card),mode==='advanced');
    assert.equal(isPageVisible(layout,'diagnostics',true),true);
    assert.deepEqual(sanitizeLayout({...layout,mode:'custom'}),custom);
  }
});
test('persist only dedicated visual key, preserve unrelated storage, reset only visual data',()=>{
  const map=new Map([['unrelated','unchanged'],['hidden','unchanged'],['strategy','unchanged']]);
  const writes=[];
  const storage={getItem:k=>map.get(k)??null,setItem:(k,v)=>{writes.push(k);map.set(k,v)}};
  const original=defaultLayout();
  let layout={...original,mode:'custom'};
  layout=setPageVisibility(layout,'split',true);
  layout=setCardVisibility(layout,'services',true);
  assert.deepEqual(original,defaultLayout());
  assert.equal(persistLayout(storage,layout),true);
  assert.deepEqual(readLayout(storage),{layout,available:true});
  assert.equal(persistLayout(storage,defaultLayout()),true);
  assert.deepEqual(readLayout(storage),{layout:defaultLayout(),available:true});
  assert.deepEqual(writes,[layoutStorageKey,layoutStorageKey]);
  assert.equal(map.get('unrelated'),'unchanged');assert.equal(map.get('hidden'),'unchanged');assert.equal(map.get('strategy'),'unchanged');
});
test('write error and read error are explicit instead of falsely confirming persistence',()=>{
  const fail=()=>{throw new Error('Storage disabled')};
  assert.equal(persistLayout({setItem:fail},defaultLayout()),false);
  assert.deepEqual(readLayout({getItem:fail}),{layout:defaultLayout(),available:false});
});
test('custom toggles do not duplicate or mutate original and can remove a card/page',()=>{
  const before={...defaultLayout(),mode:'custom',pages:['split'],cards:['shortcuts']};
  assert.deepEqual(setPageVisibility(before,'split',true),before);
  assert.deepEqual(setCardVisibility(before,'shortcuts',true),before);
  assert.deepEqual(setPageVisibility(before,'split',false).pages,[]);
  assert.deepEqual(setCardVisibility(before,'shortcuts',false).cards,[]);
  assert.deepEqual(before.pages,['split']); assert.deepEqual(before.cards,['shortcuts']);
});
