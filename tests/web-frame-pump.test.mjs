import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
const source=await readFile(new URL('../web/protocol.js',import.meta.url),'utf8');
const {pumpFrames}=await import('data:text/javascript;base64,'+Buffer.from(source).toString('base64'));
const tick=()=>new Promise(r=>setImmediate(r));
let reads=0,closed=0,cancelled=0,sends=0,active=0,maxActive=0,release;
const reader={async read(){return reads<3?{value:{id:reads++,close(){closed++;}}}:{done:true};},async cancel(){cancelled++;}};
const order=[];
const running=pumpFrames(reader,frame=>({id:frame.id}),async payload=>{
  active++;maxActive=Math.max(maxActive,active);order.push(payload.id);sends++;
  if(payload.id===0)await new Promise(r=>{release=r;});active--;
});
await tick();assert.equal(reads,2,'Conversion must overlap upload with only one look-ahead frame');
assert.equal(closed,2,'VideoFrames must be released promptly');assert.equal(sends,1);
release();await running;assert.deepEqual(order,[0,1,2]);assert.equal(maxActive,1);assert.equal(cancelled,1);
let released=0,cleanup=0;
await assert.rejects(pumpFrames({async read(){return {value:{close(){released++;}}};},async cancel(){cleanup++;}},()=>{throw Error('encode failed');},async()=>{}),/encode failed/);
assert.equal(released,1);assert.equal(cleanup,1);
let count=0;
await assert.rejects(pumpFrames({async read(){return {value:{close(){count++;}}};},async cancel(){}},()=>({}),async()=>{throw Error('receiver failed');}),/receiver failed/);
assert(count<=2,'Failure must not accumulate frames');
const timestamps=[0,0,1000,1000,2000], delivered=[];
let duplicatesClosed=0;
await pumpFrames({
  async read(){return timestamps.length?{value:{timestamp:timestamps.shift(),close(){duplicatesClosed++;}}}:{done:true};},
  async cancel(){}
},frame=>frame.timestamp,async time=>delivered.push(time));
assert.deepEqual(delivered,[0,1000,2000]);
assert.equal(duplicatesClosed,5);
let cancelRead;
await assert.rejects(pumpFrames({
  read(){return new Promise(resolve=>{cancelRead=resolve;});},
  async cancel(){cancelRead({done:true});}
},()=>{throw Error('No frame expected');},async()=>{},()=>false,20),/stopped producing frames/);
console.log('PASS bounded frame pipeline, overlapping conversion/upload, ordering, prompt frame release and error cleanup');
