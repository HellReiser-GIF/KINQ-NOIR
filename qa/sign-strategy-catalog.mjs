// Offline maintainer-only signing tool. Never stores or publishes the private key.
// Usage: node qa/sign-strategy-catalog.mjs INPUT_JSON PRIVATE_KEY_PEM OUTPUT_JSON
import { readFileSync, writeFileSync, statSync } from 'node:fs';
import { createHash, createPrivateKey, createPublicKey, sign, verify, constants, generateKeyPairSync } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
const platform='windows';
const engine=platform==='windows'?'2.0.0':'17.3.0';
const fields=(o,keys)=>assert(o!==null&&typeof o==='object'&&!Array.isArray(o)&&Object.keys(o).sort().join(',')===keys.slice().sort().join(','),'unexpected fields');
const semver=s=>typeof s==='string'&&/^(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})$/.test(s);
const compare=(a,b)=>{const x=a.split('.').map(Number),y=b.split('.').map(Number);return x[0]-y[0]||x[1]-y[1]||x[2]-y[2]};
const hashes=platform==='windows'?new Set([...readFileSync(fileURLToPath(new URL('../Services/KinqSplitVerifiedRelease.cs',import.meta.url)),'utf8').matchAll(/\["general[^"]*\.bat"\]\s*=\s*"([A-F0-9]{64})"/g)].map(x=>x[1].toLowerCase())):new Set();
function canonical(value){
 fields(value,['schema','sequence','platform','engine','minApp','maxApp','entries']);
 assert(value.schema===1&&Number.isInteger(value.sequence)&&value.sequence>0&&value.sequence<=999999999&&value.platform===platform&&value.engine===engine,'incompatible schema/platform/engine');
 assert(semver(value.minApp)&&semver(value.maxApp)&&compare(value.minApp,value.maxApp)<=0,'app compatibility interval');
 assert(Array.isArray(value.entries)&&value.entries.length>=1&&value.entries.length<=32,'entry count');
 const entries=value.entries.map(e=>{
   if(platform==='windows'){
     fields(e,['source','scope','transport']);
     assert(hashes.has(e.source)&&['youtube','discord'].includes(e.scope)&&['tcp','dual'].includes(e.transport),'unsafe Windows recipe');
     return {source:e.source,scope:e.scope,transport:e.transport};
   }
   fields(e,['family','position','anchor']);
   assert(['split','disorder','tls-record'].includes(e.family)&&Number.isInteger(e.position)&&e.position>=1&&e.position<=8&&['bytes','sni'].includes(e.anchor),'unsafe Android recipe');
   return {family:e.family,position:e.position,anchor:e.anchor};
 });
 assert(new Set(entries.map(e=>JSON.stringify(e))).size===entries.length,'duplicate recipe');
 return Buffer.from(JSON.stringify({schema:1,sequence:value.sequence,platform,engine,minApp:value.minApp,maxApp:value.maxApp,entries}));
}
function envelope(value,key){
 assert(key.asymmetricKeyType==='rsa'&&key.asymmetricKeyDetails.modulusLength>=3072&&key.asymmetricKeyDetails.modulusLength<=4096,'require distinct RSA 3072-4096 key');
 const payload=canonical(value),sha256=createHash('sha256').update(payload).digest('hex');
 const signature=sign('sha256',payload,{key,padding:constants.RSA_PKCS1_PADDING});
 assert(verify('sha256',payload,{key:createPublicKey(key),padding:constants.RSA_PKCS1_PADDING},signature));
 const env=Buffer.from(JSON.stringify({payload:payload.toString('base64'),sha256,signature:signature.toString('base64')})+'\n');
 assert(payload.length<=32768&&env.length<=65536,'oversized envelope');
 return env;
}
if(process.argv[2]==='--self-test'){
 const {privateKey}=generateKeyPairSync('rsa',{modulusLength:3072});
 const entry=platform==='windows'?{source:[...hashes][0],scope:'youtube',transport:'tcp'}:{family:'split',position:2,anchor:'bytes'};
 const value={schema:1,sequence:1,platform,engine,minApp:'1.3.3',maxApp:'1.3.9',entries:[entry]};
 assert.deepEqual(envelope(value,privateKey),envelope(value,privateKey));
 assert.throws(()=>envelope({...value,entries:[entry,entry]},privateKey));
 assert.throws(()=>envelope({...value,entries:[{...entry,raw:'unsafe'}]},privateKey));
 assert.throws(()=>envelope({...value,engine:'99.0.0'},privateKey));
 console.log('Offline signing self-test: deterministic signature + 3 unsafe inputs rejected');
}else{
 const [,,input,privateKeyFile,output]=process.argv;
 assert(input&&privateKeyFile&&output&&process.argv.length===5,'usage: INPUT_JSON PRIVATE_KEY_PEM OUTPUT_JSON');
 assert(statSync(input).size<=32768&&statSync(privateKeyFile).size<=16384,'input size');
 // Input normalized to canonical exact fields. The app rejects duplicate fields on received payload.
 const value=JSON.parse(readFileSync(input,'utf8'));
 const privateKey=createPrivateKey(readFileSync(privateKeyFile));
 const pinSource=readFileSync(fileURLToPath(new URL('../Services/KinqStrategyCatalog.cs',import.meta.url)),'utf8');
 const pinned=pinSource.match(/TrustedSpkiBase64\s*=\s*"([A-Za-z0-9+/=]*)"/)?.[1];
 assert(pinned&&createPublicKey(privateKey).export({type:'spki',format:'der'}).toString('base64')===pinned,'private signing key must match provisioned client trust anchor');
 const env=envelope(value,privateKey);
 // Fail if output exists. Never print the private key or overwrite a previous signed envelope.
 writeFileSync(output,env,{flag:'wx'});
 console.log('Signed catalogue file created. Verify on clients before publication.');
}
