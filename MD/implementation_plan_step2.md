# 機電整合丙級第四題監控分頁擴充計畫

## Goal Description
在現有 `Fx3uMonitor` WinForms 專案中，保留原有「I/O 監控」功能並透過 `TabControl` 新增第二個「**機丙第四題監控**」分頁。依據 [Step2.機丙_第四題_動作流程.txt](file:///c:/Users/User/Desktop/wang/FX3U-4/4/需求/Step2.機丙_第四題_動作流程.txt) 及訪談確認結果，實現：
1. **即時機台狀態監控**：顯示操作模式（復歸／單一循環／連續循環／跳躍功能）、工件材質（金屬／塑膠）、各氣壓缸（蓋印 A、鑽孔 B、夾料 C）與馬達（轉盤 M1+、鑽孔 M2+）位置／運轉狀態、面板三色燈（RL/YL/GL）與原點狀態。
2. **步進階段與計數統計**：依 `X0~X17` 與 `Y0~Y17` 即時狀態推算當前步進階段，並於出料完成時自動累計**塑膠件數**、**金屬件數**與**總循環數**（附歸零按鈕）。
3. **急停互鎖與手動單動控制**：監控 `X17 (EMS, NC)`，當 `X17 == OFF` 時立即觸發急停警報並鎖定所有手動輸出按鈕；正常時可透過互斥安全的單動按鈕操作各氣壓缸與馬達。

---

## I/O 點位對照（依訪談確認）

| 類別 | 位址 | 索引 | 符號 | 說明與邏輯 |
| :--- | :--- | :---: | :--- | :--- |
| 輸入 | `X0` / `X1` | 0 / 1 | `a1` / `a0` | 蓋印缸下端點 / 上端點 |
| 輸入 | `X2` / `X3` | 2 / 3 | `b1` / `b0` | 鑽孔缸下端點 / 上端點 |
| 輸入 | `X4` / `X5` | 4 / 5 | `c0` / `c1` | 夾料缸後端點（鬆開）/ 前端點（夾緊） |
| 輸入 | `X6` | 6 | `s0` | 分度盤定位感測 |
| 輸入 | `X7` | 7 | `s1` | 材質感測器（**`ON = 金屬`**，**`OFF = 塑膠`**） |
| 輸入 | `X10` / `X11` | 8 / 9 | `p0` / `p1` | 進料點感測器 / 出料點感測器 |
| 輸入 | `X12` | 10 | `STOP` | 停止鈕 |
| 輸入 | `X13` | 11 | `COS1` | 復歸模式 / 工作模式 |
| 輸入 | `X14` / `X15` | 12 / 13 | `COS2_L` / `COS2_R` | 單一循環 / 指定（跳躍）/ 連續循環 |
| 輸入 | `X16` | 14 | `ST/RST` | 啟動鈕 / 復歸鈕 |
| 輸入 | `X17` | 15 | `EMS` | 緊急停止（NC：**`ON = 正常`**，**`OFF = 急停觸發`**） |
| 輸出 | `Y0` | 0 | `A` | 蓋印缸下降（單動電磁閥） |
| 輸出 | `Y2` / `Y3` | 2 / 3 | `B(+)` / `B(-)` | 鑽孔缸下降 / 上升（雙線圈互斥） |
| 輸出 | `Y4` / `Y5` | 4 / 5 | `C-` / `C+` | 夾料缸縮回 / 伸出（雙線圈互斥） |
| 輸出 | `Y6` / `Y7` | 6 / 7 | `R1` / `R2` | 轉盤馬達 `M1+` / 鑽孔馬達 `M2+` |
| 輸出 | `Y15`~`Y17` | 13~15 | `RL/YL/GL` | 紅燈（運轉）/ 黃燈（復歸・出料）/ 綠燈（待機） |

---

## Architecture

```mermaid
flowchart TD
    Main["MainForm (共用連線列 + TabControl + 通訊紀錄)"] --> Tab1["Tab 1: I/O 監控\n(現有 32 LED + 16 Y 按鈕)"]
    Main --> Tab2["Tab 2: MechatronicsMonitorControl\n(機丙第四題監控)"]
    Tab2 --> Tracker["MechatronicsStateTracker\n(步進推算 / 材質栓鎖 / 計數器 / EMS 檢查)"]
    Tab2 -->|"ForceYAsync (互斥控制)"| Client["Fx3uPlcClient"]
```

---

## Proposed Changes

### 1. 機台狀態推算與計數模型 (`Fx3uMonitor\Models\`)

#### [NEW] `Fx3uMonitor\Models\MechatronicsStateTracker.cs`
獨立於 UI 的純邏輯狀態追蹤類別（便於單元測試）：
- `Update(ReadOnlySpan<bool> xStates, ReadOnlySpan<bool> yStates)`：每次 200ms 輪詢後更新內部狀態與輸出 `MechatronicsSnapshot`：
  - `IsEmsTriggered`：`!xStates[15]`（`X17 == OFF`）
  - `IsAtHome`：`X1 && !X0 && X3 && !X2 && X4 && !X5 && X6 && !Y6 && !Y7`
  - `ModeText`：依 `X13`、`X14`、`X15` 判斷「復歸模式 / 單一循環 / 連續循環 / 跳躍功能」
  - `Material`：於進料或感測期間依 `X7` 栓鎖目前工件材質（`金屬` / `塑膠` / `無工件`）
  - `StepPhase`：推算「急停中 / 原點復歸中 / 待機中 / 進料與材質判別 / 第1站：蓋印中 / 第2站：夾料鑽孔中 / 第3站：出料等候取出 / 分度盤傳送中」
  - **計數邏輯**：當 `X11 (p1)` 由 `true` 轉為 `false`（代表工件已由第 3 站取出完成一個循環）且非急停狀態下，依栓鎖的材質遞增 `MetalCount` 或 `PlasticCount`，並更新 `TotalCount`。
- `ResetCounters()`：將塑膠／金屬／總計數歸零。

---

### 2. 機丙第四題監控分頁控制項 (`Fx3uMonitor\Controls\`)

#### [NEW] `Fx3uMonitor\Controls\MechatronicsMonitorControl.cs`
封裝新分頁的完整 UI 與控制邏輯，透過事件或委派呼叫 `Fx3uPlcClient`：
1. **頂部急停與模式橫幅**：
   - 急停觸發（`X17 == OFF`）時顯示高對比紅色警報橫幅，並即時鎖定所有手動控制按鈕。
   - 顯示目前 `操作模式`、`原點狀態 (是/否)`、`目前步進階段`、`目前工件材質（金屬/塑膠）` 與面板三色燈（`RL` 紅、`YL` 黃、`GL` 綠）。
2. **機構狀態儀表區**：
   - 蓋印缸 A（上位 `X1` / 下位 `X0` / 輸出 `Y0`）
   - 鑽孔缸 B（上位 `X3` / 下位 `X2` / 輸出 `Y2, Y3`）
   - 夾料缸 C（後位 `X4` / 前位 `X5` / 輸出 `Y4, Y5`）
   - 轉盤馬達 M1+（定位 `X6` / 運轉 `Y6`）與鑽孔馬達 M2+（運轉 `Y7`）
   - 進料感測 `X10(p0)`、出料感測 `X11(p1)`
3. **產量統計區**：
   - 顯示 **塑膠件數**、**金屬件數**、**總完成數** 與「計數歸零」按鈕。
4. **手動單動控制區（含急停與雙線圈互斥保護）**：
   - 蓋印缸：`下降 (Y0 ON)` / `復歸 (Y0 OFF)`
   - 鑽孔缸：`下降 (Y3 OFF → Y2 ON)` / `上升 (Y2 OFF → Y3 ON)`
   - 夾料缸：`伸出夾緊 (Y4 OFF → Y5 ON)` / `縮回鬆開 (Y5 OFF → Y4 ON)`
   - 馬達：`轉盤 M1+ 啟動/停止 (Y6)`、`鑽孔 M2+ 啟動/停止 (Y7)`
   - `安全停止 (關閉 Y0/Y2/Y5/Y6/Y7)`

---

### 3. 主視窗整合 (`Fx3uMonitor\MainForm.cs`)

#### [MODIFY] `Fx3uMonitor\MainForm.cs`
- 將現有 `grpX` 與 `grpY` 放入 `TabControl` 的第一頁（`I/O 監控`）。
- 新增第二頁（`機丙第四題監控`），放入 `MechatronicsMonitorControl`。
- `RefreshIoStatesAsync()` 取得 `xStates` 與 `yStates` 後同步更新兩個分頁；當 `X17 == OFF`（急停觸發）或未連線時，同步更新互鎖狀態。

---

### 4. 單元測試擴充 (`Fx3uMonitor.Tests\`)

#### [NEW] `Fx3uMonitor.Tests\MechatronicsStateTrackerTests.cs`
使用 xUnit 驗證：
- `X17 == OFF` 時正確觸發 `IsEmsTriggered` 並進入急停階段。
- 符合原點條件時正確回報 `IsAtHome == true` 與待機階段。
- 塑膠料流程（`X7 == OFF` → 蓋印 `Y0` → 出料 `X11` 取出）正確遞增 `PlasticCount`。
- 金屬料流程（`X7 == ON` → 蓋印 → 夾料鑽孔 → 出料 `X11` 取出）正確遞增 `MetalCount`。
- `ResetCounters()` 正確歸零。

---

### 5. Markdown 文件留存 (`MD\`)
#### [NEW] `MD\implementation_plan_step2.md` & 更新 `MD\walkthrough.md`

---

## Verification Plan

### Automated Tests
```powershell
dotnet test c:\Users\User\Desktop\wang\FX3U-4\4\Fx3uMonitor.sln
```
確認原有 35 項協定測試與新增的 `MechatronicsStateTrackerTests` 全數通過、無警告或錯誤。

### Manual Verification
1. 啟動 `Fx3uMonitor`，連線至 FX3U PLC，切換至「機丙第四題監控」分頁。
2. 按下實體急停開關 (`X17` 斷開)，確認畫面顯示紅色急停警報且所有手動按鈕立即鎖定。
3. 解除急停並切換模式開關 (`COS1` / `COS2`)，確認模式、步進階段、材質與出料計數正確更新。
