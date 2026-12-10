# 三菱 PLC FX3U 機台監控介面實作紀錄 (Walkthrough)

## 完成項目摘要

依據 [Step1.機丙機台監控_FX3U.txt](file:///c:/Users/User/Desktop/wang/FX3U-4/4/需求/Step1.機丙機台監控_FX3U.txt) 與核准之實作計畫，已建立完整的 C# WinForms 專案、獨立 FX3U 通訊類別與單元測試：

### 1. 方案與專案架構
- [Fx3uMonitor.sln](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.sln)：Visual Studio 方案檔，包含主應用程式與測試專案。
- [Fx3uMonitor.csproj](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Fx3uMonitor.csproj)：WinForms 專案（`net10.0-windows`，參考 `System.IO.Ports` 8.0.0）。
- [Fx3uMonitor.Tests.csproj](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.Tests/Fx3uMonitor.Tests.csproj)：xUnit 單元測試專案（`net10.0-windows`）。

### 2. 獨立 PLC 通訊類別
- [Fx3uPlcClient.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Communication/Fx3uPlcClient.cs)
  - 封裝 `SerialPort` 連線設定：`9600` bps、Data Bits `7`、`Parity.Even`、`StopBits.One`。
  - 透過 `SemaphoreSlim` 互斥鎖確保 200ms 自動輪詢與手動點擊強制輸出不會同時搶佔序列埠。
  - 實作 `ReadYAsync()`、`ReadXAsync()`、`ForceYAsync(int yIndex, bool turnOn)`。
  - 提供靜態協定方法 `BuildForceYCommand`、`ParseIoResponse`、`CalculateChecksumAscii`、`FormatPointName`。

### 3. WinForms 監控介面
- [LedIndicator.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Controls/LedIndicator.cs)：雙緩衝圓形指示燈（ON 亮綠燈 `LimeGreen`、OFF 熄滅）。
- [MainForm.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/MainForm.cs)、[MainForm.Designer.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/MainForm.Designer.cs)、[Program.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Program.cs)
  - 頂部連線列：支援動態重新整理 COM Port、連線／斷線切換與連線狀態顯示。
  - `X0~X7`、`X10~X17` 共 16 顆輸入狀態燈號。
  - `Y0~Y7`、`Y10~Y17` 共 16 顆輸出狀態燈號與 16 顆控制按鈕；點擊按鈕時依目前讀取到的 `_yStates[i]` 狀態決定送出強制 ON 或強制 OFF 指令，並立即刷新狀態。
  - 200ms `Timer` 自動輪詢更新，並附有可選開啟的通訊封包（TX/RX Hex）紀錄區。

### 4. 單元測試與文件留存
- [Fx3uProtocolTests.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.Tests/Fx3uProtocolTests.cs)：涵蓋讀取指令常數比對、全部 32 組強制 Y ON/OFF 指令比對、8-byte 回應 nibble 解碼與八進位接點名稱轉換測試。
- 過程與產生之 Markdown 文件已同步存放在 `c:\Users\User\Desktop\wang\FX3U-4\4\MD\`：
  - [implementation_plan.md](file:///c:/Users/User/Desktop/wang/FX3U-4/4/MD/implementation_plan.md)
  - [walkthrough.md](file:///c:/Users/User/Desktop/wang/FX3U-4/4/MD/walkthrough.md)

---

## 驗證結果

### 自動化測試 (`dotnet test`)
因本機安裝之執行環境為 .NET 10 / .NET 11（無 .NET 8 Runtime），已將目標框架調整為 `net10.0-windows` 並修正 `MainForm.Designer.cs` 的 `#nullable enable` 警告後執行：
```powershell
dotnet test c:\Users\User\Desktop\wang\FX3U-4\4\Fx3uMonitor.sln
```
- 建置結果：`Fx3uMonitor` 與 `Fx3uMonitor.Tests` 皆無錯誤與警告編譯通過。
- 測試結果：**失敗 0、通過 35、略過 0、總計 35**（`Fx3uMonitor.Tests.dll (net10.0)`，耗時 389 ms）。

### 實機手動驗證建議
1. 使用 Visual Studio 2026 開啟 [Fx3uMonitor.sln](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.sln) 並按 `F5` 執行。
2. 選擇連接三菱 PLC FX3U 的 COM Port 後點擊「連線」。
3. 確認 `X0~X17`、`Y0~Y17` 燈號與 `Y0~Y17` 強制 ON/OFF 按鈕運作正常。