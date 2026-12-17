using Fx3uMonitor.Models;

namespace Fx3uMonitor.Controls;

/// <summary>
/// 顯示四種動作流程（復歸、單一、連續、指定）全部步驟、即時高亮目前步驟、SFC 啟動控制與動作 Log。
/// </summary>
public sealed class ProcessFlowControl : UserControl
{
    private static readonly string[] HomingSteps =
    {
        "1. 確認急停解除 (X17=ON) 且切至復歸 (COS1)",
        "2. 按下 ST/RST 啟動復歸 (X16)",
        "3. [23] YL 閃爍，鑽孔缸上升 B(-)",
        "4. [24~25] 夾料後退 C(-)，轉盤回定位 s0",
        "5. [26] 復歸完成，待機燈 GL 亮 (Y17)"
    };

    private static readonly string[] SingleSteps =
    {
        "1. [1] 待機原點，第0站放入料件 (X10=ON)",
        "2. [2] 按下 ST/RST，RL 亮、延遲 T0",
        "3. [3] 分度盤轉 90° (Y6/s0)",
        "4. [4~5] 第1站：蓋印缸下降 A 再上升 (Y0)",
        "5. [6/6''/4'~7'] 鋁料夾料鑽孔｜塑膠略過",
        "6. [7] 第3站：YL 亮，等候人工取出 (X11)",
        "7. [8] 取出完成，回到待機原點 (GL 亮)"
    };

    private static readonly string[] ContinuousSteps =
    {
        "1. [1] 切至連續循環 (COS2_R)，按下 ST/RST",
        "2. [2] 第0站進料並判別材質 (X10 / X7)",
        "3. [3~5] 第1站：蓋印作業 (Y0)",
        "4. [4'~7'] 第2站：金屬料夾料鑽孔",
        "5. [7] 第3站：出料等候人工取出 (X11 / Y16)",
        "6. [8->2] 取出後自動進料進入下一循環",
        "7. [M_stop] 按下 STOP (X12)，完成後回待機"
    };

    private static readonly string[] SkipSteps =
    {
        "1. [1] 切至指定功能 (COS2_L)，按下 ST/RST",
        "2. [2] 第0站進料並判別材質 (X10 / X7)",
        "3. [3~5] 塑膠蓋印｜鋁料 [3'] 跳過不蓋印",
        "4. [4'~7'] 第2站：鋁料夾料鑽孔｜塑膠略過",
        "5. [7] 第3站：YL 亮，等候人工取出 (X11)",
        "6. [8] 取出完成，回到待機原點 (GL 亮)"
    };

    private readonly Dictionary<ActiveFlowMode, (GroupBox Group, Label[] Labels, string[] Steps)> _flowColumns = new();

    private Button _btnStartSfc = null!;
    private Button _btnStopSfc = null!;
    private Button _btnSoftStart = null!;
    private Button _btnSoftStop = null!;
    private Label _lblSfcState = null!;

    private Label _lblCurrentMode = null!;
    private Label _lblCurrentStep = null!;
    private Label _lblCurrentMaterial = null!;
    private TextBox _txtActionLog = null!;

    private SfcRunner? _sfcRunner;
    private Func<Task>? _stopOutputsCallback;

    private bool _prevConnected;
    private bool _prevEms;
    private ActiveFlowMode _prevMode = ActiveFlowMode.None;
    private int _prevStep = -1;
    private WorkpieceMaterial _prevMaterial = WorkpieceMaterial.None;
    private int _prevTotalCount;

    public ProcessFlowControl()
    {
        Dock = DockStyle.Fill;
        BuildLayout();
        ApplyDisconnected();
    }

    public void BindSfcRunner(SfcRunner runner, Func<Task> stopOutputsCallback)
    {
        _sfcRunner = runner;
        _stopOutputsCallback = stopOutputsCallback;
        _sfcRunner.StepLog += msg =>
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(() => AppendActionLog($"[SFC] {msg}"));
            }
            else
            {
                AppendActionLog($"[SFC] {msg}");
            }
        };
    }

    public void UpdateFromSnapshot(bool isConnected, MechatronicsSnapshot? s)
    {
        bool sfcRunning = _sfcRunner?.IsRunning ?? false;
        _btnStartSfc.Enabled = isConnected && !sfcRunning;
        _btnStopSfc.Enabled = isConnected && sfcRunning;
        _btnSoftStart.Enabled = isConnected && sfcRunning;
        _btnSoftStop.Enabled = isConnected && sfcRunning;

        if (!isConnected || s is null)
        {
            if (_prevConnected)
            {
                AppendActionLog("PLC 已斷線");
            }
            ApplyDisconnected();
            return;
        }

        if (!_prevConnected)
        {
            AppendActionLog("PLC 已連線，開始追蹤動作流程");
            _prevConnected = true;
            _prevTotalCount = s.TotalCount;
        }

        _lblSfcState.Text = sfcRunning && _sfcRunner is not null
            ? $"SFC 執行中：{SfcRunner.FormatStepName(_sfcRunner.CurrentStep)}"
            : "SFC 未啟動（僅監控）";
        _lblSfcState.ForeColor = sfcRunning ? Color.ForestGreen : Color.DimGray;

        _lblCurrentMode.Text = s.ModeText;
        _lblCurrentMaterial.Text = s.Material switch
        {
            WorkpieceMaterial.Metal => "金屬 (X7=ON)",
            WorkpieceMaterial.Plastic => "塑膠 (X7=OFF)",
            _ => "無工件"
        };

        string currentStepText = sfcRunning && _sfcRunner is not null
            ? SfcRunner.FormatStepName(_sfcRunner.CurrentStep)
            : GetStepText(s.FlowMode, s.ActiveStepIndex, s.IsEmsTriggered);

        _lblCurrentStep.Text = currentStepText;
        _lblCurrentStep.ForeColor = s.IsEmsTriggered ? Color.Firebrick : Color.Navy;

        HighlightActiveFlow(s.IsEmsTriggered ? ActiveFlowMode.None : s.FlowMode, s.ActiveStepIndex);

        if (s.IsEmsTriggered != _prevEms)
        {
            AppendActionLog(s.IsEmsTriggered ? "⚠ 緊急停止觸發 (EMS)" : "● 緊急停止已解除");
            _prevEms = s.IsEmsTriggered;
        }

        if (s.FlowMode != _prevMode)
        {
            AppendActionLog($"切換模式 -> {s.ModeText}");
            _prevMode = s.FlowMode;
            _prevStep = -1;
        }

        if (!sfcRunning && !s.IsEmsTriggered && s.ActiveStepIndex != _prevStep && s.ActiveStepIndex >= 0)
        {
            AppendActionLog($"[{s.ModeText}] {currentStepText}");
            _prevStep = s.ActiveStepIndex;
        }

        if (s.Material != _prevMaterial && s.Material != WorkpieceMaterial.None)
        {
            string matText = s.Material == WorkpieceMaterial.Metal ? "金屬" : "塑膠";
            AppendActionLog($"材質判別：{matText}");
        }
        _prevMaterial = s.Material;

        if (s.TotalCount > _prevTotalCount)
        {
            AppendActionLog($"完成一個循環（累計：塑膠 {s.PlasticCount} / 金屬 {s.MetalCount} / 總計 {s.TotalCount}）");
        }
        _prevTotalCount = s.TotalCount;
    }

    private void ApplyDisconnected()
    {
        _prevConnected = false;
        _prevEms = false;
        _prevMode = ActiveFlowMode.None;
        _prevStep = -1;
        _prevMaterial = WorkpieceMaterial.None;

        _btnStartSfc.Enabled = false;
        _btnStopSfc.Enabled = false;
        _btnSoftStart.Enabled = false;
        _btnSoftStop.Enabled = false;
        _lblSfcState.Text = "SFC 未啟動";
        _lblSfcState.ForeColor = Color.DimGray;

        _lblCurrentMode.Text = "-";
        _lblCurrentStep.Text = "未連線";
        _lblCurrentStep.ForeColor = Color.DimGray;
        _lblCurrentMaterial.Text = "-";

        HighlightActiveFlow(ActiveFlowMode.None, -1);
    }

    private void HighlightActiveFlow(ActiveFlowMode activeMode, int activeStepIndex)
    {
        foreach (var (mode, entry) in _flowColumns)
        {
            bool isModeActive = mode == activeMode;
            entry.Group.ForeColor = isModeActive ? Color.RoyalBlue : Color.DimGray;

            for (int i = 0; i < entry.Labels.Length; i++)
            {
                bool isStepActive = isModeActive && i == activeStepIndex;
                Label lbl = entry.Labels[i];
                lbl.Text = (isStepActive ? "▶ " : "   ") + entry.Steps[i];
                lbl.BackColor = isStepActive ? Color.FromArgb(219, 234, 254) : Color.Transparent;
                lbl.ForeColor = isStepActive ? Color.Navy : (isModeActive ? Color.Black : Color.DimGray);
                lbl.Font = isStepActive
                    ? new Font(Font, FontStyle.Bold)
                    : new Font(Font, FontStyle.Regular);
            }
        }
    }

    private string GetStepText(ActiveFlowMode mode, int stepIndex, bool isEms)
    {
        if (isEms) return "⚠ 急停中斷 (EMS)";
        if (mode != ActiveFlowMode.None &&
            _flowColumns.TryGetValue(mode, out var entry) &&
            stepIndex >= 0 && stepIndex < entry.Steps.Length)
        {
            return entry.Steps[stepIndex];
        }
        return "待機中";
    }

    private void AppendActionLog(string message)
    {
        if (_txtActionLog.Lines.Length > 300)
        {
            _txtActionLog.Clear();
        }
        _txtActionLog.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(8)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 38));

        // 0. SFC 流程圖控制列
        var sfcBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false
        };

        _btnStartSfc = new Button
        {
            Text = "▶ 啟動流程圖 (PC主控)",
            Width = 155,
            Height = 30,
            BackColor = Color.FromArgb(220, 252, 231),
            Enabled = false,
            Margin = new Padding(0, 2, 6, 0)
        };
        _btnStartSfc.Click += (_, _) =>
        {
            _sfcRunner?.Start();
            _btnStartSfc.Enabled = false;
            _btnStopSfc.Enabled = true;
            _btnSoftStart.Enabled = true;
            _btnSoftStop.Enabled = true;
        };

        _btnStopSfc = new Button
        {
            Text = "■ 停止流程圖",
            Width = 105,
            Height = 30,
            BackColor = Color.MistyRose,
            Enabled = false,
            Margin = new Padding(0, 2, 10, 0)
        };
        _btnStopSfc.Click += async (_, _) =>
        {
            _sfcRunner?.Stop();
            if (_stopOutputsCallback is not null)
            {
                await _stopOutputsCallback();
            }
        };

        _btnSoftStart = new Button
        {
            Text = "PC 觸發 ST/RST",
            Width = 115,
            Height = 30,
            Enabled = false,
            Margin = new Padding(0, 2, 6, 0)
        };
        _btnSoftStart.Click += (_, _) => _sfcRunner?.TriggerSoftwareStart();

        _btnSoftStop = new Button
        {
            Text = "PC 觸發 STOP",
            Width = 105,
            Height = 30,
            Enabled = false,
            Margin = new Padding(0, 2, 12, 0)
        };
        _btnSoftStop.Click += (_, _) => _sfcRunner?.TriggerSoftwareStop();

        _lblSfcState = new Label
        {
            Text = "SFC 未啟動",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 8, 0, 0)
        };

        sfcBar.Controls.AddRange(new Control[]
        {
            _btnStartSfc, _btnStopSfc, _btnSoftStart, _btnSoftStop, _lblSfcState
        });

        // 1. 頂部目前步驟指示列
        var statusBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 2,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.Single
        };
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        statusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        statusBar.RowStyles.Add(new RowStyle(SizeType.Absolute, 20));
        statusBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        statusBar.Controls.Add(MakeCaption("目前模式"), 0, 0);
        statusBar.Controls.Add(MakeCaption("目前執行步驟"), 1, 0);
        statusBar.Controls.Add(MakeCaption("工件材質"), 2, 0);

        _lblCurrentMode = MakeStatusValue();
        _lblCurrentStep = MakeStatusValue();
        _lblCurrentMaterial = MakeStatusValue();

        statusBar.Controls.Add(_lblCurrentMode, 0, 1);
        statusBar.Controls.Add(_lblCurrentStep, 1, 1);
        statusBar.Controls.Add(_lblCurrentMaterial, 2, 1);

        // 2. 四種流程同頁並排
        var flowsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1
        };
        for (int c = 0; c < 4; c++)
        {
            flowsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        flowsGrid.Controls.Add(CreateFlowColumn(ActiveFlowMode.Homing, "復歸模式 (COS1)", HomingSteps), 0, 0);
        flowsGrid.Controls.Add(CreateFlowColumn(ActiveFlowMode.Single, "單一循環 (COS2 中)", SingleSteps), 1, 0);
        flowsGrid.Controls.Add(CreateFlowColumn(ActiveFlowMode.Continuous, "連續循環 (COS2_R)", ContinuousSteps), 2, 0);
        flowsGrid.Controls.Add(CreateFlowColumn(ActiveFlowMode.Skip, "指定功能 / 跳躍 (COS2_L)", SkipSteps), 3, 0);

        // 3. 動作 Log 區
        var grpLog = new GroupBox
        {
            Text = "動作 Log（模式切換、步驟推進、SFC 執行與急停紀錄）",
            Dock = DockStyle.Fill,
            Padding = new Padding(6)
        };
        var logLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        logLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var logTools = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight
        };
        var btnClear = new Button
        {
            Text = "清除動作 Log",
            Width = 105,
            Height = 24,
            Margin = new Padding(0, 1, 0, 0)
        };
        btnClear.Click += (_, _) => _txtActionLog.Clear();
        logTools.Controls.Add(btnClear);

        _txtActionLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9.5F),
            BackColor = Color.FromArgb(24, 24, 24),
            ForeColor = Color.LightGreen
        };

        logLayout.Controls.Add(logTools, 0, 0);
        logLayout.Controls.Add(_txtActionLog, 0, 1);
        grpLog.Controls.Add(logLayout);

        root.Controls.Add(sfcBar, 0, 0);
        root.Controls.Add(statusBar, 0, 1);
        root.Controls.Add(flowsGrid, 0, 2);
        root.Controls.Add(grpLog, 0, 3);

        Controls.Add(root);
    }

    private GroupBox CreateFlowColumn(ActiveFlowMode mode, string title, string[] steps)
    {
        var grp = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
            Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold)
        };

        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = steps.Length
        };

        var labels = new Label[steps.Length];
        for (int i = 0; i < steps.Length; i++)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / steps.Length));
            var lbl = new Label
            {
                Text = "   " + steps[i],
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 8.75F, FontStyle.Regular),
                Padding = new Padding(4, 0, 4, 0)
            };
            labels[i] = lbl;
            panel.Controls.Add(lbl, 0, i);
        }

        grp.Controls.Add(panel);
        _flowColumns[mode] = (grp, labels, steps);
        return grp;
    }

    private static Label MakeCaption(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        ForeColor = Color.DimGray,
        Font = new Font(DefaultFont.FontFamily, 8.5F, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 0, 0)
    };

    private static Label MakeStatusValue() => new()
    {
        Text = "-",
        Dock = DockStyle.Fill,
        Font = new Font(DefaultFont.FontFamily, 10F, FontStyle.Bold),
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 0, 0)
    };
}