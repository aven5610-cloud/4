# 三菱 PLC FX3U 機台監控介面實作紀錄 (Walkthrough)

## 階段一：FX3U Serial 通訊與基礎 I/O 監控
- [Fx3uMonitor.sln](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.sln)：Visual Studio 方案檔（`net10.0-windows`）。
- [Fx3uPlcClient.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Communication/Fx3uPlcClient.cs)：封裝 `SerialPort`（`9600, 7, Even, 1`）、`ReadYAsync`、`ReadXAsync`、`ForceYAsync`、Checksum 計算與 `SemaphoreSlim` 互斥鎖。
- [LedIndicator.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Controls/LedIndicator.cs)：雙緩衝圓形指示燈。
- [Fx3uProtocolTests.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.Tests/Fx3uProtocolTests.cs)：35 項通訊協定與編解碼單元測試。

---

## 階段二：機電整合丙級第四題監控分頁擴充
依據 [Step2.機丙_第四題_動作流程.txt](file:///c:/Users/User/Desktop/wang/FX3U-4/4/需求/Step2.機丙_第四題_動作流程.txt) 與訪談確認結果完成擴充：

### 1. 狀態機與產量計數模型
- [MechatronicsStateTracker.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Models/MechatronicsStateTracker.cs)
  - 依 `X0~X17` 與 `Y0~Y17` 推算：急停狀態（`X17` NC 斷開即觸發）、原點狀態、操作模式（`COS1` / `COS2_L` / `COS2_R`）、步進階段與各氣壓缸／馬達狀態。
  - 依 `X7`（`ON = 金屬`、`OFF = 塑膠`）栓鎖工件材質，並於出料感測 `X11` 完成取出（`ON -> OFF`）時累計塑膠／金屬／總完成數。

### 2. 機丙第四題監控分頁與主視窗整合
- [MechatronicsMonitorControl.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/Controls/MechatronicsMonitorControl.cs)
  - 頂部急停警報橫幅與模式／原點／階段／材質／三色燈（`RL/YL/GL`）總覽。
  - 蓋印缸 A、鑽孔缸 B、夾料缸 C、轉盤馬達 M1+、鑽孔馬達 M2+ 與進／出料感測狀態顯示。
  - 塑膠／金屬／總計數顯示與「計數歸零」按鈕。
  - 手動單動控制按鈕（含 `X17` 急停互鎖與雙線圈互斥保護）。
- [MainForm.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor/MainForm.cs)
  - 改用 `TabControl` 整合「I/O 監控」與「機丙第四題監控」兩大頁面，並共用頂部 COM Port 連線列與底部通訊封包紀錄區。

### 3. 單元測試擴充
- [MechatronicsStateTrackerTests.cs](file:///c:/Users/User/Desktop/wang/FX3U-4/4/Fx3uMonitor.Tests/MechatronicsStateTrackerTests.cs)：新增 4 項測試（急停偵測、原點待機、塑膠流程計數、金屬流程計數與歸零）。

---

## 驗證結果

執行 `dotnet test c:\Users\User\Desktop\wang\FX3U-4\4\Fx3uMonitor.sln`：
- 建置結果：`Fx3uMonitor` 與 `Fx3uMonitor.Tests` 無錯誤與警告編譯通過。
- 測試結果：**失敗 0、通過 39、略過 0、總計 39**（`Fx3uMonitor.Tests.dll (net10.0)`，耗時 105 ms）。