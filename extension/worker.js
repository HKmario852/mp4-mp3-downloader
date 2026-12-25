const HOST = "com.omni.downloader";
function mediaKey(url) {
  const u = new URL(url);
  if (u.protocol !== 'https:' || !['www.youtube.com','m.youtube.com'].includes(u.hostname)) throw new Error('無效來源');
  const video = u.pathname === '/watch' ? u.searchParams.get('v') : u.pathname.startsWith('/shorts/') ? u.pathname.split('/')[2] : '';
  const list = u.searchParams.get('list') || '';
  if (!video && !(u.pathname === '/playlist' && list)) throw new Error('請在影片或播放清單頁面下載');
  return JSON.stringify([u.origin, video || '', list]);
}
// The channel address without its tab; the same rule as ChannelPage in the app.
function channelKey(url) {
  const u = new URL(url);
  const match = u.protocol === 'https:' && u.hostname === 'www.youtube.com' && u.pathname.match(/^\/(@[^/]+|channel\/UC[\w-]{22}|c\/[^/]+|user\/[^/]+)(?:\/|$)/);
  if (!match) throw new Error('請在 YouTube 頻道頁面使用');
  return match[1];
}
// The channel panel only talks to the local app. It never reads or sends cookies.
async function channelRequest(message, tab) {
  if (channelKey(message.url) !== channelKey(tab.url)) throw new Error('頁面已切換，請重新開啟頻道下載');
  const requestId = /^[\w-]{32,36}$/.test(message.requestId || '') ? message.requestId : crypto.randomUUID();
  let result;
  try { result = await chrome.runtime.sendNativeMessage(HOST, { requestId, url: message.url, mode: 'channel', channel: message.query }); }
  catch (e) { throw new Error('未能連接 Omni（' + e.message + '）。請開啟 Omni，在設定連接瀏覽器'); }
  if (!result?.ok) throw new Error(result?.requestId ? result.error : 'Omni 沒有接受要求。請確認 Omni 已開啟，並已更新至支援頻道下載的版本');
  if (result.requestId !== requestId || !result.channel) throw new Error('Omni 版本過舊，請先更新 Omni');
  return result;
}
chrome.runtime.onMessage.addListener((message, sender, reply) => {
  (async () => {
    if (sender.id !== chrome.runtime.id || !sender.tab || sender.frameId !== 0) throw new Error("無效來源");
    const page = new URL(sender.url);
    if (page.protocol !== "https:" || !["www.youtube.com", "m.youtube.com"].includes(page.hostname)) throw new Error("無效來源");
    if (message.type === "channel") return await channelRequest(message, await chrome.tabs.get(sender.tab.id));
    if (message.type !== "download" || !["mp3", "mp4"].includes(message.mode)) throw new Error("無效請求");
    const target = new URL(message.url);
    const key = mediaKey(target.href);
    async function verifyCurrentPage() {
      const tab = await chrome.tabs.get(sender.tab.id);
      if (target.origin !== page.origin || mediaKey(tab.url) !== key || (tab.pendingUrl && mediaKey(tab.pendingUrl) !== key)) throw new Error('頁面已切換，請重新點擊');
    }
    await verifyCurrentPage();
    const { forwardCookies = false } = await chrome.storage.local.get("forwardCookies");
    if (!forwardCookies) throw new Error("請先在擴充功能設定同意將 YouTube 登入憑證傳送至本機下載器");
    const stores = await chrome.cookies.getAllCookieStores();
    const store = stores.find(s => s.tabIds.includes(sender.tab.id));
    if (!store) throw new Error("無法識別目前瀏覽器登入工作階段");
    const all = await chrome.cookies.getAll({ domain: ".youtube.com", storeId: store.id });
    // Netscape has no partition-key representation: never merge partitioned cookies.
    const cookies = all.filter(c => !c.partitionKey && ["youtube.com", "www.youtube.com", "m.youtube.com"].includes(c.domain.replace(/^\./, "")))
      .map(({ name, value, domain, path, secure, httpOnly, hostOnly, expirationDate }) => ({ name, value, domain, path, secure, httpOnly, hostOnly, expirationDate }));
    if (!cookies.some(c => /^(SID|__Secure-[13]P[AS]ID|SAPISID|LOGIN_INFO)$/.test(c.name))) throw new Error("未找到登入憑證，請先登入 YouTube");
    const requestId = crypto.randomUUID();
    await verifyCurrentPage();
    const result = await chrome.runtime.sendNativeMessage(HOST, { requestId, url: target.href, mode: message.mode, cookies });
    if (!result?.ok || result.requestId !== requestId) throw new Error(result?.error || "主程式未確認接收");
    return result;
  })().then(reply).catch(e => reply({ ok: false, error: e.message }));
  return true;
});
