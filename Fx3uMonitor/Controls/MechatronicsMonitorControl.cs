using Fx3uMonitor.Communication;
using Fx3uMonitor.Models;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 「機電整合丙級第四題（分度盤／蓋印／鑽孔／材質感測）」專用監控與手動控制分頁。
/// </summary>
public sealed class MechatronicsMonitorControl : UserControl
{
    private readonly MechatronicsStateTracker _tracker = new();
    private readonly List<Button> _manualButtons = new();

    private Fx3uPlcClient? _plcClient;
    private Func<Task>? _refreshCallback;
    private Action<string>? _statusCallback;

    private Panel _emsBanner = null!;
    private Label _lblEmsText = null!;
    private Label _lblModeValue = null!;
    private Label _lblHomeValue = null!;
    private Label _lblPhaseValue = null!;
    private Label _lblMaterialValue = null!;

    private LedIndicator _ledRl = null!;
    private LedIndicator _ledYl = null!;
    private LedIndicator _ledGl = null!;

    private RotarySwitchControl _swCos1 = null!;
    private RotarySwitchControl _swCos2 = null!;
    private PushButtonIndicator _btnStRst = null!;
    private PushButtonIndicator _btnStop = null!;
    private PushButtonIndicator _btnEms = null!;

    private Label _lblStampStatus = null!;
    private Label _lblDrillStatus = null!;
    private Label _lblClampStatus = null!;
    private Label _lblTurntableStatus = null!;
    private Label _lblDrillMotorStatus = null!;
    private Label _lblFeedStatus = null!;
    private Label _lblDischargeStatus = null!;

    private Label _lblPlasticCount = null!;
    private Label _lblMetalCount = null!;
    private Label _lblTotalCount = null!;

    private bool _isConnected;
    private bool _isHardwareEms;
    private bool _softwareEmsLatched;

    public MechatronicsSnapshot? LatestSnapshot { get; private set; }

    public MechatronicsMonitorControl()
    {
        Dock = DockStyle.Fill;
        BuildLayout();
        ApplyDisconnectedState();
    }

    public void BindPlc(Fx3uPlcClient plcClient, Func<Task> refreshCallback, Action<string> statusCallback)
    {
        _plcClient = plcClient;
        _refreshCallback = refreshCallback;
        _statusCallback = statusCallback;
    }

    public void UpdateStates(bool isConnected, ReadOnlySpan<bool> xStates, ReadOnlySpan<bool> yStates)
    {
        _isConnected = isConnected;
        if (!isConnected)
        {
            ApplyDisconnectedState();
            return;
        }

        MechatronicsSnapshot s = _tracker.Update(xStates, yStates);
        LatestSnapshot = s;
        _isHardwareEms = s.IsEmsTriggered;
        bool effectiveEms = _isHardwareEms || _softwareEmsLatched;

        _emsBanner.BackColor = effectiveEms ? Color.Firebrick : Color.FromArgb(232, 245, 233);
        _lblEmsText.ForeColor = effectiveEms ? Color.White : Color.DarkGreen;
        _lblEmsText.Text = _isHardwareEms
            ? "⚠ 硬體急停中 (X17 EMS 斷開) — 手動單動控制已互鎖停用"
            : (_softwareEmsLatched
                ? "⚠ 軟體急停鎖定中（點擊右側 EMS 開關可解除）— 手動控制已停用"
                : "● 急停迴路正常 (X17 NC 閉合) — 允許安全操作");

        _lblModeValue.Text = s.ModeText;
        _lblHomeValue.Text = s.IsAtHome ? "已回原點" : "非原點";
        _lblHomeValue.ForeColor = s.IsAtHome ? Color.ForestGreen : Color.DarkOrange;
        _lblPhaseValue.Text = effectiveEms ? "急停觸發 (EMS)" : s.StepPhase;

        (_lblMaterialValue.Text, _lblMaterialValue.ForeColor) = s.Material switch
        {
            WorkpieceMaterial.Metal => ("金屬 (Metal / X7=ON)", Color.RoyalBlue),
            WorkpieceMaterial.Plastic => ("塑膠 (Plastic / X7=OFF)", Color.Teal),
            _ => ("無工件", Color.DimGray)
        };

        _ledRl.IsOn = s.RedLampOn;
        _ledYl.IsOn = s.YellowLampOn;
        _ledGl.IsOn = s.GreenLampOn;

        // 控制面板旋鈕與開關 (X12~X17)
        _swCos1.Position = s.Cos1WorkMode ? 1 : -1;
        _swCos2.Position = s.Cos2LeftOn ? -1 : (s.Cos2RightOn ? 1 : 0);

        _btnStRst.IsActive = s.StartResetButtonOn;
        _btnStRst.StateText = s.StartResetButtonOn ? "ON (按下)" : "OFF";

        _btnStop.IsActive = s.StopButtonOn;
        _btnStop.StateText = s.StopButtonOn ? "ON (停止)" : "OFF";

        _btnEms.IsActive = effectiveEms;
        _btnEms.StateText = _isHardwareEms ? "硬體急停" : (_softwareEmsLatched ? "軟體急停" : "正常 (NC)");

        _lblStampStatus.Text = s.StampCylinderStatus;
        _lblDrillStatus.Text = s.DrillCylinderStatus;
        _lblClampStatus.Text = s.ClampCylinderStatus;
        _lblTurntableStatus.Text = $"{(s.TurntableRunning ? "運轉中 (Y6)" : "停止")} / {(s.TurntablePositioned ? "定位 ON (X6)" : "定位 OFF")}";
        _lblDrillMotorStatus.Text = s.DrillMotorRunning ? "運轉中 (Y7)" : "停止";
        _lblFeedStatus.Text = s.FeedSensorOn ? "有工件 (X10=ON)" : "無工件 (X10=OFF)";
        _lblDischargeStatus.Text = s.DischargeSensorOn ? "有工件 (X11=ON)" : "無工件 (X11=OFF)";

        _lblPlasticCount.Text = s.PlasticCount.ToString();
        _lblMetalCount.Text = s.MetalCount.ToString();
        _lblTotalCount.Text = s.TotalCount.ToString();

        UpdateManualButtonsEnabled();
    }

    private void ApplyDisconnectedState()
    {
        LatestSnapshot = null;
        _isConnected = false;
        _isHardwareEms = false;
        _softwareEmsLatched = false;

        _emsBanner.BackColor = Color.FromArgb(240, 240, 240);
        _lblEmsText.ForeColor = Color.DimGray;
        _lblEmsText.Text = "● 尚未連線至 FX3U PLC";

        _lblModeValue.Text = "-";
        _lblHomeValue.Text = "-";
        _lblHomeValue.ForeColor = Color.DimGray;
        _lblPhaseValue.Text = "未連線";
        _lblMaterialValue.Text = "-";
        _lblMaterialValue.ForeColor = Color.DimGray;

        _ledRl.IsOn = false;
        _ledYl.IsOn = false;
        _ledGl.IsOn = false;

        _swCos1.Position = -1;
        _swCos2.Position = 0;
        _btnStRst.IsActive = false;
        _btnStRst.StateText = "-";
        _btnStop.IsActive = false;
        _btnStop.StateText = "-";
        _btnEms.IsActive = false;
        _btnEms.StateText = "-";

        _lblStampStatus.Text = "-";
        _lblDrillStatus.Text = "-";
        _lblClampStatus.Text = "-";
        _lblTurntableStatus.Text = "-";
        _lblDrillMotorStatus.Text = "-";
        _lblFeedStatus.Text = "-";
        _lblDischargeStatus.Text = "-";

        UpdateManualButtonsEnabled();
    }

    private void UpdateManualButtonsEnabled()
    {
        bool allowManual = _isConnected && !_isHardwareEms && !_softwareEmsLatched;
        foreach (Button btn in _manualButtons)
        {
            btn.Enabled = allowManual;
        }
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(8)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 118));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 45));

        // 1. 急停狀態橫幅
        _emsBanner = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 0, 10, 0)
        };
        _lblEmsText = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold)
        };
        _emsBanner.Controls.Add(_lblEmsText);

        // 2. 系統總覽（模式 / 階段 / 材質 / 三色燈）
        var grpOverview = new GroupBox
        {
            Text = "流程與模式總覽",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 4, 8, 4)
        };
        var overviewGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 2
        };
        overviewGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        overviewGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 14));
        overviewGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        overviewGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        overviewGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18));
        overviewGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        overviewGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        overviewGrid.Controls.Add(MakeHeaderLabel("操作模式"), 0, 0);
        overviewGrid.Controls.Add(MakeHeaderLabel("原點狀態"), 1, 0);
        overviewGrid.Controls.Add(MakeHeaderLabel("目前步進階段"), 2, 0);
        overviewGrid.Controls.Add(MakeHeaderLabel("工件材質"), 3, 0);
        overviewGrid.Controls.Add(MakeHeaderLabel("面板指示燈 (RL/YL/GL)"), 4, 0);

        _lblModeValue = MakeValueLabel();
        _lblHomeValue = MakeValueLabel();
        _lblPhaseValue = MakeValueLabel(Color.Navy);
        _lblMaterialValue = MakeValueLabel();

        var lampPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };
        _ledRl = new LedIndicator { LabelText = "RL", Size = new Size(42, 48) };
        _ledYl = new LedIndicator { LabelText = "YL", Size = new Size(42, 48) };
        _ledGl = new LedIndicator { LabelText = "GL", Size = new Size(42, 48) };
        lampPanel.Controls.AddRange(new Control[] { _ledRl, _ledYl, _ledGl });

        overviewGrid.Controls.Add(_lblModeValue, 0, 1);
        overviewGrid.Controls.Add(_lblHomeValue, 1, 1);
        overviewGrid.Controls.Add(_lblPhaseValue, 2, 1);
        overviewGrid.Controls.Add(_lblMaterialValue, 3, 1);
        overviewGrid.Controls.Add(lampPanel, 4, 1);
        grpOverview.Controls.Add(overviewGrid);

        // 3. 控制面板旋鈕與開關 (COS1 / COS2 / ST/RST / STOP / EMS)
        var grpSwitches = new GroupBox
        {
            Text = "控制面板旋鈕與開關 (X12~X17，點擊 EMS 可切換軟體急停互鎖)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 2, 8, 2)
        };
        var switchGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1
        };
        switchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22));
        switchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        switchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17));
        switchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17));
        switchGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 18));

        _swCos1 = new RotarySwitchControl
        {
            Dock = DockStyle.Fill,
            ThreePosition = false,
            Title = "COS1 (X13)",
            LeftLabel = "復歸",
            RightLabel = "工作",
            Position = -1
        };
        _swCos2 = new RotarySwitchControl
        {
            Dock = DockStyle.Fill,
            ThreePosition = true,
            Title = "COS2 (X14/X15)",
            LeftLabel = "指定",
            CenterLabel = "單一",
            RightLabel = "連續",
            Position = 0
        };
        _btnStRst = new PushButtonIndicator
        {
            Dock = DockStyle.Fill,
            Title = "ST/RST (X16)",
            ActiveColor = Color.LimeGreen,
            StateText = "-"
        };
        _btnStop = new PushButtonIndicator
        {
            Dock = DockStyle.Fill,
            Title = "STOP (X12)",
            ActiveColor = Color.DarkOrange,
            StateText = "-"
        };
        _btnEms = new PushButtonIndicator
        {
            Dock = DockStyle.Fill,
            Title = "EMS (X17)",
            IsEmergencyStyle = true,
            Cursor = Cursors.Hand,
            StateText = "-"
        };
        _btnEms.Click += async (_, _) => await ToggleSoftwareEmsAsync();

        switchGrid.Controls.Add(_swCos1, 0, 0);
        switchGrid.Controls.Add(_swCos2, 1, 0);
        switchGrid.Controls.Add(_btnStRst, 2, 0);
        switchGrid.Controls.Add(_btnStop, 3, 0);
        switchGrid.Controls.Add(_btnEms, 4, 0);
        grpSwitches.Controls.Add(switchGrid);

        // 4. 中段：左邊機構感測狀態 + 右邊產量計數
        var midSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        midSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        midSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));

        var grpActuators = new GroupBox
        {
            Text = "氣壓缸、馬達與感測器狀態",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 4, 8, 4)
        };
        var actGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 7
        };
        actGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165));
        actGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int r = 0; r < 7; r++) actGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 7f));

        _lblStampStatus = AddStatusRow(actGrid, 0, "蓋印缸 A (X1/X0, Y0):");
        _lblDrillStatus = AddStatusRow(actGrid, 1, "鑽孔缸 B (X3/X2, Y2/Y3):");
        _lblClampStatus = AddStatusRow(actGrid, 2, "夾料缸 C (X4/X5, Y4/Y5):");
        _lblTurntableStatus = AddStatusRow(actGrid, 3, "轉盤馬達 M1+ (X6, Y6):");
        _lblDrillMotorStatus = AddStatusRow(actGrid, 4, "鑽孔馬達 M2+ (Y7):");
        _lblFeedStatus = AddStatusRow(actGrid, 5, "進料點感測 p0 (X10):");
        _lblDischargeStatus = AddStatusRow(actGrid, 6, "出料點感測 p1 (X11):");
        grpActuators.Controls.Add(actGrid);

        var grpCounters = new GroupBox
        {
            Text = "分流與產量計數 (出料取出累計)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 4, 8, 4)
        };
        var cntGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 4
        };
        cntGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        cntGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        cntGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        cntGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        cntGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        cntGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));

        _lblPlasticCount = AddCounterRow(cntGrid, 0, "塑膠完成數:", Color.Teal);
        _lblMetalCount = AddCounterRow(cntGrid, 1, "金屬完成數:", Color.RoyalBlue);
        _lblTotalCount = AddCounterRow(cntGrid, 2, "總完成數:", Color.Black);

        var btnResetCount = new Button
        {
            Text = "計數歸零",
            Dock = DockStyle.Fill,
            Margin = new Padding(4)
        };
        btnResetCount.Click += (_, _) =>
        {
            _tracker.ResetCounters();
            _lblPlasticCount.Text = "0";
            _lblMetalCount.Text = "0";
            _lblTotalCount.Text = "0";
        };
        cntGrid.SetColumnSpan(btnResetCount, 2);
        cntGrid.Controls.Add(btnResetCount, 0, 3);
        grpCounters.Controls.Add(cntGrid);

        midSplit.Controls.Add(grpActuators, 0, 0);
        midSplit.Controls.Add(grpCounters, 1, 0);

        // 5. 手動單動控制區（含急停與互斥保護）
        var grpManual = new GroupBox
        {
            Text = "手動單動控制（具備急停互鎖與雙線圈互斥保護）",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 4, 8, 4)
        };
        var manualGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 6,
            RowCount = 2
        };
        for (int c = 0; c < 6; c++) manualGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 6f));
        manualGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        manualGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

        AddManualButton(manualGrid, 0, 0, "蓋印缸下降\n(Y0 ON)", () => ForceSingleAsync(0, true, "蓋印缸下降"));
        AddManualButton(manualGrid, 0, 1, "蓋印缸復歸\n(Y0 OFF)", () => ForceSingleAsync(0, false, "蓋印缸復歸"));

        AddManualButton(manualGrid, 1, 0, "鑽孔缸下降\n(Y2 ON)", () => ForceMutuallyExclusiveAsync(3, 2, "鑽孔缸下降"));
        AddManualButton(manualGrid, 1, 1, "鑽孔缸上升\n(Y3 ON)", () => ForceMutuallyExclusiveAsync(2, 3, "鑽孔缸上升"));

        AddManualButton(manualGrid, 2, 0, "夾料缸伸出\n(Y5 ON)", () => ForceMutuallyExclusiveAsync(4, 5, "夾料缸伸出夾緊"));
        AddManualButton(manualGrid, 2, 1, "夾料缸縮回\n(Y4 ON)", () => ForceMutuallyExclusiveAsync(5, 4, "夾料缸縮回鬆開"));

        AddManualButton(manualGrid, 3, 0, "轉盤 M1+ 啟動\n(Y6 ON)", () => ForceSingleAsync(6, true, "轉盤馬達啟動"));
        AddManualButton(manualGrid, 3, 1, "轉盤 M1+ 停止\n(Y6 OFF)", () => ForceSingleAsync(6, false, "轉盤馬達停止"));

        AddManualButton(manualGrid, 4, 0, "鑽孔 M2+ 啟動\n(Y7 ON)", () => ForceSingleAsync(7, true, "鑽孔馬達啟動"));
        AddManualButton(manualGrid, 4, 1, "鑽孔 M2+ 停止\n(Y7 OFF)", () => ForceSingleAsync(7, false, "鑽孔馬達停止"));

        var btnSafeOff = AddManualButton(manualGrid, 5, 0, "安全停止\n(關閉動作輸出)", SafeStopOutputsAsync);
        btnSafeOff.BackColor = Color.MistyRose;
        manualGrid.SetRowSpan(btnSafeOff, 2);

        grpManual.Controls.Add(manualGrid);

        root.Controls.Add(_emsBanner, 0, 0);
        root.Controls.Add(grpOverview, 0, 1);
        root.Controls.Add(grpSwitches, 0, 2);
        root.Controls.Add(midSplit, 0, 3);
        root.Controls.Add(grpManual, 0, 4);

        Controls.Add(root);
    }

    private async Task ToggleSoftwareEmsAsync()
    {
        if (!_isConnected)
        {
            return;
        }

        _softwareEmsLatched = !_softwareEmsLatched;
        if (_softwareEmsLatched)
        {
            try
            {
                await SafeStopOutputsAsync();
                if (_refreshCallback is not null)
                {
                    await _refreshCallback();
                }
            }
            catch (Exception ex)
            {
                _statusCallback?.Invoke($"軟體急停輸出關閉失敗：{ex.Message}");
            }
        }
        else if (_refreshCallback is not null)
        {
            await _refreshCallback();
        }
        UpdateManualButtonsEnabled();
    }

    private Button AddManualButton(TableLayoutPanel grid, int col, int row, string text, Func<Task> action)
    {
        var btn = new Button
        {
            Text = text,
            Dock = DockStyle.Fill,
            Margin = new Padding(4),
            Enabled = false
        };
        btn.Click += async (_, _) =>
        {
            if (!_isConnected || _isHardwareEms || _softwareEmsLatched || _plcClient is null)
            {
                return;
            }
            btn.Enabled = false;
            try
            {
                await action();
                if (_refreshCallback is not null)
                {
                    await _refreshCallback();
                }
            }
            catch (Exception ex)
            {
                _statusCallback?.Invoke($"手動操作失敗：{ex.Message}");
            }
            finally
            {
                UpdateManualButtonsEnabled();
            }
        };
        _manualButtons.Add(btn);
        grid.Controls.Add(btn, col, row);
        return btn;
    }

    private async Task ForceSingleAsync(int yIndex, bool turnOn, string label)
    {
        if (_plcClient is null) return;
        bool ack = await _plcClient.ForceYAsync(yIndex, turnOn);
        _statusCallback?.Invoke(ack ? $"{label} 成功" : $"{label} 未收到 ACK");
    }

    private async Task ForceMutuallyExclusiveAsync(int offIndex, int onIndex, string label)
    {
        if (_plcClient is null) return;
        await _plcClient.ForceYAsync(offIndex, false);
        bool ack = await _plcClient.ForceYAsync(onIndex, true);
        _statusCallback?.Invoke(ack ? $"{label} 成功" : $"{label} 未收到 ACK");
    }

    private async Task SafeStopOutputsAsync()
    {
        if (_plcClient is null) return;
        int[] activeOutputs = { 0, 2, 5, 6, 7 };
        foreach (int idx in activeOutputs)
        {
            await _plcClient.ForceYAsync(idx, false);
        }
        _statusCallback?.Invoke("已關閉所有動作輸出 (Y0/Y2/Y5/Y6/Y7)");
    }

    private static Label MakeHeaderLabel(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        ForeColor = Color.DimGray,
        Font = new Font(DefaultFont.FontFamily, 8.5F, FontStyle.Bold),
        TextAlign = ContentAlignment.BottomLeft
    };

    private static Label MakeValueLabel(Color? color = null) => new()
    {
        Text = "-",
        Dock = DockStyle.Fill,
        ForeColor = color ?? Color.Black,
        Font = new Font(DefaultFont.FontFamily, 10F, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleLeft
    };

    private static Label AddStatusRow(TableLayoutPanel grid, int row, string caption)
    {
        grid.Controls.Add(new Label
        {
            Text = caption,
            Dock = DockStyle.Fill,
            ForeColor = Color.DimGray,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, row);

        var val = new Label
        {
            Text = "-",
            Dock = DockStyle.Fill,
            Font = new Font(DefaultFont, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft
        };
        grid.Controls.Add(val, 1, row);
        return val;
    }

    private static Label AddCounterRow(TableLayoutPanel grid, int row, string caption, Color valueColor)
    {
        grid.Controls.Add(new Label
        {
            Text = caption,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, row);

        var val = new Label
        {
            Text = "0",
            Dock = DockStyle.Fill,
            ForeColor = valueColor,
            Font = new Font(DefaultFont.FontFamily, 12F, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleRight
        };
        grid.Controls.Add(val, 1, row);
        return val;
    }
}