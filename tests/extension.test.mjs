import { test } from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import fs from 'node:fs';
const source=fs.readFileSync(new URL('../extension/worker.js',import.meta.url),'utf8');
function harness({consent=true,ack=true,current=url,after=current}={}) {
  let listener, sent, reads=0;
  const chrome={tabs:{async get(){return {url:reads++===0?current:after}}},runtime:{id:'a'.repeat(32),onMessage:{addListener(fn){listener=fn}},async sendNativeMessage(host,request){sent=request;return {ok:ack,requestId:request.requestId,state:'PendingChoice'}}},storage:{local:{async get(){return {forwardCookies:consent}}}},cookies:{async getAllCookieStores(){return [{id:'profile-a',tabIds:[3]}]},async getAll(arg){assert.equal(arg.storeId,'profile-a');return [{name:'SID',value:'test-only',domain:'.youtube.com',path:'/',secure:true,httpOnly:true,hostOnly:false},{name:'SID',value:'partitioned',domain:'.youtube.com',partitionKey:{topLevelSite:'https://example.org'}}]}}};
  vm.runInNewContext(source,{chrome,URL,crypto:{randomUUID:()=> 'b282baff-e026-4fb0-8c0e-2dd53eb65055'},Error});
  return {send(message,sender){return new Promise(resolve=>listener(message,sender,resolve))},get sent(){return sent}};
}
const url='https://www.youtube.com/watch?v=test&list=playlist';
const sender={id:'a'.repeat(32),tab:{id:3},frameId:0,url};
test('consented payload stays in native messaging and filters partitioned cookies',async()=>{const h=harness();const r=await h.send({type:'download',mode:'mp3',url},sender);assert.equal(r.ok,true);assert.equal(h.sent.cookies.length,1);assert.equal(h.sent.url,url)});
test('does not send credentials without local consent',async()=>{const h=harness({consent:false});const r=await h.send({type:'download',mode:'mp3',url},sender);assert.equal(r.ok,false);assert.equal(h.sent,undefined)});
test('rejects stale SPA target and subframes',async()=>{for(const s of [{...sender,url:url+'x'},{...sender,frameId:1}]){const h=harness({current:s.url});assert.equal((await h.send({type:'download',mode:'mp3',url},s)).ok,false);assert.equal(h.sent,undefined)}});
test('a native rejection never becomes success',async()=>{const h=harness({ack:false});assert.equal((await h.send({type:'download',mode:'mp3',url},sender)).ok,false)});

test('SPA stale sender and changing tracking/index parameters are accepted for same media',async()=>{const h=harness({current:url+'&index=20&t=3'});const r=await h.send({type:'download',mode:'mp3',url:url+'&index=10'},{...sender,url:'https://www.youtube.com/'});assert.equal(r.ok,true);assert.equal(h.sent.cookies.length,1)});
test('private playlist page forwards profile cookies',async()=>{const u='https://www.youtube.com/playlist?list=WL';const h=harness({current:u});assert.equal((await h.send({type:'download',mode:'mp3',url:u},sender)).ok,true);assert.equal(h.sent.url,u)});
test('navigation during cookie lookup cannot send credentials',async()=>{const h=harness({after:'https://www.youtube.com/watch?v=different'});assert.equal((await h.send({type:'download',mode:'mp3',url},sender)).ok,false);assert.equal(h.sent,undefined)});

const channelUrl='https://www.youtube.com/@Example/videos';
function channelHarness({current=channelUrl,answer=r=>({ok:true,requestId:r.requestId,channel:{}})}={}) {
  let listener,sent;
  const chrome={tabs:{async get(){return {url:current}}},runtime:{id:'a'.repeat(32),onMessage:{addListener(fn){listener=fn}},async sendNativeMessage(host,request){sent=request;return answer(request)}},storage:{local:{async get(){throw new Error('consent is not needed')}}},cookies:{async getAllCookieStores(){throw new Error('cookies must not be read')}}};
  vm.runInNewContext(source,{chrome,URL,crypto:{randomUUID:()=>'b282baff-e026-4fb0-8c0e-2dd53eb65055'},Error});
  return {send(message,from={id:'a'.repeat(32),tab:{id:3},frameId:0,url:channelUrl}){return new Promise(resolve=>listener(message,from,resolve))},get sent(){return sent}};
}
test('channel requests go to the app without cookies or consent',async()=>{const h=channelHarness();const query={action:'list',from:0};const r=await h.send({type:'channel',url:channelUrl,query});assert.equal(r.ok,true);assert.equal(h.sent.mode,'channel');assert.deepEqual(h.sent.channel,query);assert.equal('cookies' in h.sent,false)});
test('channel requests work on every tab of the same channel only',async()=>{for(const [current,ok] of [['https://www.youtube.com/@Example/shorts',true],['https://www.youtube.com/@Other',false],['https://www.youtube.com/watch?v=x',false]]){const h=channelHarness({current});assert.equal((await h.send({type:'channel',url:channelUrl,query:{}})).ok,ok,current)}});
test('channel failures say why',async()=>{
  assert.match((await channelHarness({answer(){throw new Error('Specified native messaging host not found.')}}).send({type:'channel',url:channelUrl,query:{}})).error,/未能連接 Omni.*not found/);
  assert.match((await channelHarness({answer:()=>({ok:false,requestId:'',error:'x'})}).send({type:'channel',url:channelUrl,query:{}})).error,/更新/);
  assert.equal((await channelHarness({answer:r=>({ok:false,requestId:r.requestId,error:'影片清單已過期'})}).send({type:'channel',url:channelUrl,query:{}})).error,'影片清單已過期');
  assert.match((await channelHarness({answer:r=>({ok:true,requestId:r.requestId})}).send({type:'channel',url:channelUrl,query:{}})).error,/版本過舊/);
});
