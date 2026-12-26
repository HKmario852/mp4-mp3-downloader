# Omni 0.2.28 — MusicBrainz 繁忙都認到歌

- **修正認歌成日失敗**：MusicBrainz 太多人用嗰陣會拒絕一部分查詢。以前「音訊辨識」撞到一次就成個失敗，而家會等幾秒自動再試，每次查詢最多試 5 次。
- **揀版本、載入標籤同自動配對都一樣會重試**：Windows 同 Android 都修正咗。
- **錯誤訊息講返真正原因**（Windows）：如果真係一直都繁忙，會寫「伺服器繁忙，請稍後再試」，唔再叫你檢查連線。
- MusicBrainz 繁忙嗰陣，認一首歌可能會慢幾秒至十幾秒。
- 瀏覽器 extension 冇改動（仍然係 0.2.0），唔使更新。
- Android 版繼續用舊版相同金鑰簽署，可以直接蓋過 0.2.27 或更早版本安裝（0.2.21 除外）。

完整說明見 [CHANGELOG](https://github.com/HKmario852/mp4-mp3-downloader/blob/main/CHANGELOG.md)。
