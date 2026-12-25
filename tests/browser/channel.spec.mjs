import { test, expect } from '@playwright/test';
import fs from 'node:fs';
const script=fs.readFileSync('extension/channel.js','utf8');
// A stand-in for the worker and Omni: 300 videos that arrive in two parts, 2 Shorts, no live streams.
async function fixture(page,{fail='',batch=null}={}) {
  await page.route('https://i.ytimg.com/**',route=>route.fulfill({status:204}));
  await page.route('https://www.youtube.com/**',route=>route.fulfill({contentType:'text/html',body:'<!doctype html><style>body{background:#111;color:#fff;font:16px Arial}</style><ytd-app><yt-page-header-renderer><yt-flexible-actions-view-model style="display:flex;height:40px"><button>Subscribe</button></yt-flexible-actions-view-model></yt-page-header-renderer></ytd-app>'}));
  await page.goto('https://www.youtube.com/@Example/videos');
  await page.evaluate(({fail,batch})=>{
    const id=n=>'vid'+String(n).padStart(8,'0');
    const videos=Array.from({length:300},(_,i)=>({id:id(i+1),title:'影片 '+(i+1),tab:'videos',duration:61,block:i===4?'upcoming':null,mp4:i<2?'done':null,mp3:null}));
    const items=[...videos,{id:id(901),title:'短片 <b>一</b>',tab:'shorts',duration:null,block:null,mp4:null,mp3:null},{id:id(902),title:'短片二',tab:'shorts',duration:null,block:null,mp4:null,mp3:null}];
    window.sent=[];window.keys=[];window.batch=batch;window.fail=fail;document.addEventListener('keydown',e=>window.keys.push(e.key));
    window.chrome={storage:{local:{async get(){return {}},async set(){}}},runtime:{id:'fixture',getManifest:()=>({version:'9.8.7'}),async sendMessage(m){
      window.sent.push(m);const q=m.query;if(window.fail)return {ok:false,error:window.fail};
      const from=q.from<0?0:q.from||0,part=q.from<0?[]:items.slice(from,from+200),complete=from+200>=items.length||q.from<0;
      if(q.action==='start'){window.batch={total:q.ids.length,done:0,failed:0,paused:0,active:q.ids.length,stopped:null,current:null,mp4:{done:[],failed:[]},mp3:{done:[],failed:[]},failures:[]};}
      if(q.action==='resume')window.batch={...window.batch,paused:0,active:3,stopped:null};
      return {ok:true,channel:{appVersion:'1.2.3',listing:'L1',name:'Example',tabs:[['videos',complete?300:200],['shorts',complete?2:0],['streams',0]].map(([tab,count])=>({tab,count,done:complete,error:null})),items:part,next:q.from<0?0:from+part.length,mp4Directory:'C:\\Out\\Example',mp3Directory:'C:\\Music\\Example',batch:window.batch,added:q.ids?.length||0,skipped:0}};
    }}};
  },{fail,batch});
  await page.addScriptTag({content:script});
}
const open=async page=>{await page.getByRole('button',{name:'↓ 下載頻道'}).click();await expect(page.getByRole('dialog')).toBeVisible();};
const starts=page=>page.evaluate(()=>window.sent.filter(m=>m.query.action==='start').map(m=>m.query));

test('lists the whole channel, skips downloaded and upcoming videos, and sends one request',async({page})=>{
  await fixture(page);await open(page);await expect(page.getByRole('status')).toContainText('共 302 條');
  await expect(page.getByText('擴充功能 9.8.7 · Omni 1.2.3')).toBeVisible();await expect(page.getByRole('heading',{name:'Example'})).toBeVisible();
  await expect(page.getByRole('tab',{name:'影片 300'})).toBeVisible();await expect(page.getByRole('tab',{name:'Shorts 2'})).toBeVisible();
  await page.getByRole('button',{name:'全選（跳過已下載）'}).click();await expect(page.getByRole('button',{name:'下載 297 條'})).toBeEnabled();
  await page.screenshot({path:'artifacts/extension-channel.png'});
  await page.getByRole('tab',{name:'Shorts 2'}).click();await expect(page.getByRole('checkbox')).toHaveCount(2);await expect(page.getByText('1. 短片 <b>一</b>')).toBeVisible();
  await page.getByRole('checkbox').first().click();await page.getByRole('button',{name:'下載 298 條'}).click();
  await expect(page.getByRole('status')).toContainText('已加入 Omni：298 條');const [q,...more]=await starts(page);expect(more).toEqual([]);
  expect(q.ids.length).toBe(298);expect(q.format).toBe('mp4');expect(q.again).toEqual([]);expect(q.ids).not.toContain('vid00000001');expect(q.ids).not.toContain('vid00000005');
  await expect(page.getByRole('button',{name:'下載 0 條'})).toBeDisabled();
});
test('range, shift-click, select none and ticking a downloaded video by hand',async({page})=>{
  await fixture(page);await open(page);await expect(page.getByRole('status')).toContainText('共 302 條');
  await page.getByLabel('由第幾條').fill('1');await page.getByLabel('至第幾條').fill('10');await page.getByRole('button',{name:'選取這段'}).click();
  await expect(page.getByRole('button',{name:'下載 7 條'})).toBeVisible();await expect(page.getByRole('status')).toContainText('跳過 3 條');expect(await page.evaluate(()=>window.keys)).toEqual([]);
  await page.getByRole('button',{name:'全不選'}).click();await expect(page.getByRole('button',{name:'下載 0 條'})).toBeDisabled();
  await page.getByRole('checkbox',{name:'11. 影片 11',exact:true}).click();await page.getByRole('checkbox',{name:'14. 影片 14',exact:true}).click({modifiers:['Shift']});await expect(page.getByRole('button',{name:'下載 4 條'})).toBeVisible();
  await page.getByRole('button',{name:'全不選'}).click();const had=page.getByRole('checkbox',{name:'1. 影片 1',exact:true});await expect(had.getByText('已下載')).toBeVisible();await had.click();
  await page.getByRole('button',{name:'下載 1 條'}).click();await expect(page.getByRole('status')).toContainText('已加入');expect((await starts(page))[0]).toMatchObject({ids:['vid00000001'],again:['vid00000001']});
});
test('downloaded marks are per format and the folder follows the format',async({page})=>{
  await fixture(page);await open(page);await expect(page.getByRole('status')).toContainText('共 302 條');await expect(page.getByText('C:\\Out\\Example')).toBeVisible();
  await page.getByRole('button',{name:'MP3'}).click();await expect(page.getByText('C:\\Music\\Example')).toBeVisible();await page.getByRole('button',{name:'全選（跳過已下載）'}).click();await expect(page.getByRole('button',{name:'下載 299 條'})).toBeVisible();
  await page.getByRole('button',{name:'MP4'}).click();await expect(page.getByRole('button',{name:'下載 297 條'})).toBeVisible();
});
test('scrolling reaches every video of a long channel',async({page})=>{
  await fixture(page);await open(page);await expect(page.getByRole('status')).toContainText('共 302 條');
  const last=page.getByRole('checkbox',{name:'300. 影片 300',exact:true});await expect(async()=>{await page.locator('#omni-channel-panel .list').evaluate(n=>{n.scrollTop=n.scrollHeight;});await expect(last).toHaveCount(1,{timeout:200});}).toPass();
});
test('a failure keeps its reason on screen',async({page})=>{
  await fixture(page,{fail:'未能連接 Omni（host not found）'});await open(page);await expect(page.getByRole('status')).toContainText('host not found');await expect(page.getByRole('heading',{name:'未能讀取頻道'})).toBeVisible();
  await page.evaluate(()=>{window.fail='';});await page.getByRole('button',{name:'重新讀取'}).click();await expect(page.getByRole('status')).toContainText('共 302 條');
});
test('an interrupted batch shows why it stopped and continues',async({page})=>{
  await fixture(page,{batch:{total:5,done:1,failed:1,paused:3,active:0,stopped:'YouTube 暫時限制',current:null,mp4:{done:['vid00000010'],failed:['vid00000009']},mp3:{done:[],failed:[]},failures:[{id:'vid00000009',title:'影片 9',error:'會員限定影片'}]}});await open(page);
  await expect(page.getByText('YouTube 暫時限制')).toBeVisible();await expect(page.getByText('影片 9：會員限定影片')).toBeVisible();await page.getByRole('button',{name:'繼續餘下 3 條'}).click();await expect(page.getByText('下載中：完成 1／5')).toBeVisible();
  await expect(page.getByRole('checkbox',{name:'10. 影片 10',exact:true}).getByText('已下載')).toBeVisible();await expect(page.getByRole('checkbox',{name:'9. 影片 9',exact:true}).getByText('上次失敗')).toBeVisible();
});
test('one button per channel page; none elsewhere; Escape closes',async({page})=>{
  await fixture(page);await open(page);await page.keyboard.press('Escape');await expect(page.getByRole('dialog')).toHaveCount(0);
  const go=path=>page.evaluate(p=>{history.pushState({},'',p);window.dispatchEvent(new Event('yt-navigate-finish'));},path);
  await go('/@Example/shorts');await expect(page.locator('#omni-channel-control')).toHaveCount(1);await go('/@Other');await expect(page.locator('#omni-channel-control')).toHaveCount(1);
  await page.evaluate(()=>document.querySelector('#omni-channel-control').remove());await expect(page.locator('#omni-channel-control')).toHaveCount(1);
  await go('/watch?v=abc');await expect(page.locator('#omni-channel-control')).toHaveCount(0);
});
