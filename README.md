# 動態島

螢幕上方的一顆小膠囊，Windows 用。平常顯示時間和電腦狀態，有通知會跳出來，滑鼠移上去就展開。

![動態島展示](docs/demo.gif)

[看清楚一點的影片](docs/demo.mp4)（36 秒）　·　[完整使用說明](說明.md)

## 能做什麼

| | |
|---|---|
| ![系統](docs/system.png) | **電腦狀態**<br>CPU、GPU、記憶體、溫度、Ping 和網速，還有程式排行和斷線紀錄 |
| ![控制](docs/control.png) | **快速控制**<br>音量、亮度、藍牙電量、情境模式、自訂按鈕，還能分開調每個程式的音量 |
| ![今天](docs/today.png) | **今天**<br>待辦、提醒、天氣、筆記、番茄鐘。打「明天下午三點 交作業」就會提醒 |
| ![檔案](docs/shelf.png) | **檔案**<br>暫存區、手機傳檔、剪貼簿，還能壓縮圖片、合併 PDF |
| ![搜尋](docs/search.png) | **搜尋**<br>程式、檔案、算數、單位換算都打在同一格 |

其他還有：截圖標註、長截圖、把圖片釘在螢幕上、錄影、抓畫面上的文字、遊戲計時和 FPS、音樂控制和選歌（本機或網頁）、整份設定備份、自訂提醒和提醒聲音，以及在自己電腦上跑的 AI。

### 樣子可以自己換

| 霓虹 | 粉彩 | 夕陽 |
|---|---|---|
| ![霓虹](docs/style-4.png) | ![粉彩](docs/style-5.png) | ![夕陽](docs/style-7.png) |

共有九種現成風格，顏色、字型、圓角、底圖和動畫都能再調，也能匯出給朋友。

## 開始用

需要 Windows 10（2004 以後）或 Windows 11，64 位元。沒有 NVIDIA 顯示卡、Steam 或 Ollama 也能用，只是少掉對應的功能。

1. **[下載 DynamicIsland.zip](https://github.com/johnnywtf-bro/DynamicIsland/releases/latest/download/DynamicIsland.zip)**（約 70 MB，不用另外裝 .NET）。
2. 解壓縮，再打開裡面的 `DynamicIsland.exe`。

程式沒有數位簽章，第一次開啟時 Windows 可能會擋，要按「其他資訊 › 仍要執行」。

## 怎麼做的

- C# + WPF，沒有用 Electron。只用一個外部套件（System.Management）。
- 介面用 CPU 畫，不占顯示卡；程式排行這類比較花力氣的，打開那一頁才會量。
- 資料都留在自己的電腦。會連到網路的部分（Ping、天氣、線上 AI）列在[說明](說明.md#會連到網路的部分)裡。
- 展示短片是程式自己拍的：真的介面配上假資料，做法在 `IslandWindow.Film.cs` 和 `tools/make_film.py`。

想自己編譯的話，裝好 [.NET 9 SDK](https://dotnet.microsoft.com/download)，執行 `打包給別人.bat`，成品在 `給別人` 資料夾。改程式和測試的方法在[說明](說明.md#改程式)。
