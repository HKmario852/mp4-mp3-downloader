# Omni 0.2.26 — Cookie 檔案唔見咗都可以照下載

- **修正「Cookie 檔案不存在」令 YouTube 下載全部失敗**：以前電腦版只記住你揀嘅 cookies.txt 位置，原檔一刪或者搬走（例如清理「下載」資料夾），所有 YouTube 下載都會失敗。
- **Omni 會保留自己一份 Cookie**：喺「設定 › 網絡」揀 Cookie 檔再儲存，Omni 會複製一份去自己嘅資料夾，之後刪除或者搬走原檔都唔影響。停用 Cookie 時會一併刪走呢份副本。
- **搵唔到 Cookie 檔就照常下載**：唔再報錯，只係唔登入下載（一般影片冇影響；年齡限制內容就需要登入）。設定頁會提示你重新匯入。
- 如果你之前揀嘅 Cookie 檔已經刪咗：去「設定 › 網絡」撳「瀏覽」重新揀一個新匯出嘅 cookies.txt 再儲存；唔需要登入下載嘅話，撳「×」清除都得。
- Android 版繼續用舊版相同金鑰簽署，可以直接蓋過 0.2.25 或更早版本安裝（0.2.21 除外）。

完整說明見 [CHANGELOG](https://github.com/HKmario852/mp4-mp3-downloader/blob/main/CHANGELOG.md)。
