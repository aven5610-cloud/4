using Fx3uMonitor.Communication;
using Fx3uMonitor.Controls;
using Fx3uMonitor.Models;

namespace Fx3uMonitor;

public partial class MainForm : Form
{
    private readonly Fx3uPlcClient _plcClient = new();
    private readonly SfcRunner _sfcRunner = new();
    private readonly TwinWebSocketServer _twinServer = new();
    private readonly VisionStateManager _visionManager = new();
    private readonly System.Windows.Forms.Timer _pollTimer = new();

    private readonly LedIndicator[] _xLeds = new LedIndicator[16];
    private readonly LedIndicator[] _yLeds = new LedIndicator[16];
    private readonly Button[] _yButtons = new Button[16];
    private readonly bool[] _xStates = new bool[16];
    private readonly bool[] _yStates = new bool[16];

    private ComboBox _cmbPorts = null!;
    private Button _btnRefreshPorts = null!;
    private Button _btnConnect = null!;
    private Label _lblConnStatus = null!;
    private Label _lblStatusMessage = null!;
    private CheckBox _chkLogEnabled = null!;
    private TextBox _txtLog = null!;
    private MechatronicsMonitorControl _mechatronicsControl = null!;
    private ProcessFlowControl _processFlowControl = null!;
    private DigitalTwin3DControl _digitalTwinControl = null!;
    private VisionControl _visionControl = null!;

    private bool _isPolling;

    public MainForm()
    {
        InitializeComponent();
        BuildMonitorLayout();

        _plcClient.LogMessage += OnPlcLogMessage;
        _pollTimer.Interval = 100;
        _pollTimer.Tick += PollTimer_Tick;

        _mechatronicsControl.BindPlc(
            _plcClient,
            RefreshIoStatesAsync,
            msg => _lblStatusMessage.Text = msg);

        _processFlowControl.BindSfcRunner(_sfcRunner, StopAllActiveOutputsAsync);

        InitializeTwinServer();

        RefreshAvailablePorts();
        UpdateConnectionUi(false);
    }

    private void BuildMonitorLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 130));

        // 1. 頂部連線列
        var connPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 4, 0, 0)
        };

        var lblPort = new Label
        {
            Text = "COM Port:",
            AutoSize = true,
            Margin = new Padding(0, 7, 4, 0)
        };

        _cmbPorts = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Margin = new Padding(0, 3, 6, 0)
        };

        _btnRefreshPorts = new Button
        {
            Text = "重新整理",
            Width = 80,
            Height = 28,
            Margin = new Padding(0, 2, 10, 0)
        };
        _btnRefreshPorts.Click += (_, _) => RefreshAvailablePorts();

        _btnConnect = new Button
        {
            Text = "連線",
            Width = 86,
            Height = 28,
            Margin = new Padding(0, 2, 12, 0)
        };
        _btnConnect.Click += BtnConnect_Click;

        _lblConnStatus = new Label
        {
            Text = "● 未連線",
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.Firebrick,
            Margin = new Padding(0, 7, 14, 0)
        };

        var lblSerialInfo = new Label
        {
            Text = "通訊參數: 9600, 7, Even, 1",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 7, 0, 0)
        };

        connPanel.Controls.AddRange(new Control[]
        {
            lblPort, _cmbPorts, _btnRefreshPorts, _btnConnect, _lblConnStatus, lblSerialInfo
        });

        // 2. 中間分頁區 (TabControl)
        var tabControl = new TabControl
        {
            Dock = DockStyle.Fill
        };

        var tabIo = new TabPage("I/O 監控")
        {
            Padding = new Padding(6)
        };
        tabIo.Controls.Add(BuildIoMonitorPage());

        var tabMechatronics = new TabPage("機丙第四題監控")
        {
            Padding = new Padding(4)
        };
        _mechatronicsControl = new MechatronicsMonitorControl();
        tabMechatronics.Controls.Add(_mechatronicsControl);

        var tabProcessFlow = new TabPage("動作流程與Log")
        {
            Padding = new Padding(4)
        };
        _processFlowControl = new ProcessFlowControl();
        tabProcessFlow.Controls.Add(_processFlowControl);

        var tabDigitalTwin = new TabPage("3D 數位孿生")
        {
            Padding = new Padding(4)
        };
        _digitalTwinControl = new DigitalTwin3DControl(TwinWebSocketServer.DefaultPrefix);
        tabDigitalTwin.Controls.Add(_digitalTwinControl);

        var tabVision = new TabPage("視覺辨識 (Teachable Machine)")
        {
            Padding = new Padding(4)
        };
        _visionControl = new VisionControl(TwinWebSocketServer.DefaultPrefix);
        tabVision.Controls.Add(_visionControl);

        tabControl.TabPages.Add(tabIo);
        tabControl.TabPages.Add(tabMechatronics);
        tabControl.TabPages.Add(tabProcessFlow);
        tabControl.TabPages.Add(tabDigitalTwin);
        tabControl.TabPages.Add(tabVision);

        // 3. 底部狀態與通訊紀錄區
        var logPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        logPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        logPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var logToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight
        };

        _chkLogEnabled = new CheckBox
        {
            Text = "顯示通訊封包紀錄",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 4, 12, 0)
        };

        var btnClearLog = new Button
        {
            Text = "清除紀錄",
            Width = 75,
            Height = 24,
            Margin = new Padding(0, 1, 12, 0)
        };
        btnClearLog.Click += (_, _) => _txtLog.Clear();

        _lblStatusMessage = new Label
        {
            Text = "就緒",
            AutoSize = true,
            ForeColor = Color.DimGray,
            Margin = new Padding(0, 5, 0, 0)
        };

        logToolbar.Controls.AddRange(new Control[] { _chkLogEnabled, btnClearLog, _lblStatusMessage });

        _txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 9F),
            BackColor = Color.FromArgb(24, 24, 24),
            ForeColor = Color.LightGray
        };

        logPanel.Controls.Add(logToolbar, 0, 0);
        logPanel.Controls.Add(_txtLog, 0, 1);

        root.Controls.Add(connPanel, 0, 0);
        root.Controls.Add(tabControl, 0, 1);
        root.Controls.Add(logPanel, 0, 2);

        Controls.Add(root);
    }

    private Control BuildIoMonitorPage()
    {
        var ioLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        ioLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        ioLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));

        var grpX = new GroupBox
        {
            Text = "輸入狀態監控 (X0~X7, X10~X17)",
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8)
        };
        var xGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 8,
            RowCount = 2
        };
        for (int c = 0; c < 8; c++) xGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        for (int r = 0; r < 2; r++) xGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < 16; i++)
        {
            var led = new LedIndicator
            {
                LabelText = Fx3uPlcClient.FormatPointName("X", i),
                Dock = DockStyle.Fill
            };
            _xLeds[i] = led;
            xGrid.Controls.Add(led, i % 8, i / 8);
        }
        grpX.Controls.Add(xGrid);

        var grpY = new GroupBox
        {
            Text = "輸出狀態與強制控制 (Y0~Y7, Y10~Y17)",
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8)
        };
        var yGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 8,
            RowCount = 4
        };
        for (int c = 0; c < 8; c++) yGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5f));
        yGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 28f));
        yGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 22f));
        yGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 28f));
        yGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 22f));

        for (int i = 0; i < 16; i++)
        {
            string name = Fx3uPlcClient.FormatPointName("Y", i);
            int col = i % 8;
            int groupRow = (i / 8) * 2;

            var led = new LedIndicator
            {
                LabelText = name,
                Dock = DockStyle.Fill
            };
            _yLeds[i] = led;
            yGrid.Controls.Add(led, col, groupRow);

            int capturedIndex = i;
            var btn = new Button
            {
                Text = name,
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 2, 6, 6),
                Enabled = false
            };
            btn.Click += async (_, _) => await ToggleYAsync(capturedIndex);
            _yButtons[i] = btn;
            yGrid.Controls.Add(btn, col, groupRow + 1);
        }
        grpY.Controls.Add(yGrid);

        ioLayout.Controls.Add(grpX, 0, 0);
        ioLayout.Controls.Add(grpY, 0, 1);
        return ioLayout;
    }

    private void RefreshAvailablePorts()
    {
        string? selected = _cmbPorts.SelectedItem as string;
        _cmbPorts.Items.Clear();
        string[] ports = Fx3uPlcClient.GetAvailablePorts();
        _cmbPorts.Items.AddRange(ports);

        if (selected is not null && _cmbPorts.Items.Contains(selected))
        {
            _cmbPorts.SelectedItem = selected;
        }
        else if (_cmbPorts.Items.Count > 0)
        {
            _cmbPorts.SelectedIndex = 0;
        }
    }

    private void BtnConnect_Click(object? sender, EventArgs e)
    {
        if (_plcClient.IsOpen)
        {
            _pollTimer.Stop();
            _plcClient.Disconnect();
            UpdateConnectionUi(false);
            _lblStatusMessage.Text = "已中斷連線";
            return;
        }

        if (_cmbPorts.SelectedItem is not string portName || string.IsNullOrWhiteSpace(portName))
        {
            MessageBox.Show(this, "請選擇可用的 COM Port。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            _plcClient.Connect(portName);
            UpdateConnectionUi(true);
            _lblStatusMessage.Text = $"已連線至 {portName}，輪詢中 (100ms)";
            _pollTimer.Start();
        }
        catch (Exception ex)
        {
            UpdateConnectionUi(false);
            MessageBox.Show(this, $"連線失敗：{ex.Message}", "錯誤", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async void PollTimer_Tick(object? sender, EventArgs e)
    {
        if (_isPolling || !_plcClient.IsOpen)
        {
            return;
        }

        _isPolling = true;
        try
        {
            await RefreshIoStatesAsync();
        }
        catch (Exception ex)
        {
            _lblStatusMessage.Text = $"讀取錯誤：{ex.Message}";
        }
        finally
        {
            _isPolling = false;
        }
    }

    private async Task RefreshIoStatesAsync()
    {
        bool[] yStates = await _plcClient.ReadYAsync();
        bool[] xStates = await _plcClient.ReadXAsync();

        bool[]? desiredY = _sfcRunner.Update(xStates, yStates);
        if (desiredY is not null)
        {
            bool changed = false;
            // 先關閉需要關閉的接點（確保雙線圈互斥安全）
            for (int i = 0; i < 16; i++)
            {
                if (yStates[i] && !desiredY[i])
                {
                    await _plcClient.ForceYAsync(i, false);
                    changed = true;
                }
            }
            // 再開啟需要開啟的接點
            for (int i = 0; i < 16; i++)
            {
                if (!yStates[i] && desiredY[i])
                {
                    await _plcClient.ForceYAsync(i, true);
                    changed = true;
                }
            }
            if (changed)
            {
                yStates = await _plcClient.ReadYAsync();
            }
        }

        Array.Copy(xStates, _xStates, 16);
        Array.Copy(yStates, _yStates, 16);

        for (int i = 0; i < 16; i++)
        {
            _yLeds[i].IsOn = yStates[i];
            _xLeds[i].IsOn = xStates[i];
        }

        _mechatronicsControl.UpdateStates(_plcClient.IsOpen, xStates, yStates);
        _processFlowControl.UpdateFromSnapshot(_plcClient.IsOpen, _mechatronicsControl.LatestSnapshot);

        string? consumed = _visionManager.OnFeedSensorUpdated(xStates[8]);
        if (consumed is not null)
        {
            _lblStatusMessage.Text = $"進料感測 X10 觸發，入料槽已進料：{consumed}";
        }
        _visionControl.UpdateVisionStatus(
            _visionManager.CurrentClass,
            _visionManager.CurrentConfidence,
            _visionManager.GetChuteWorkpieces().Count);

        await BroadcastTwinStateAsync(xStates, yStates);
        _lblStatusMessage.Text = $"通訊正常 ({DateTime.Now:HH:mm:ss})";
    }

    private async Task ToggleYAsync(int yIndex)
    {
        if (!_plcClient.IsOpen)
        {
            return;
        }

        bool targetOn = !_yStates[yIndex];
        string pointName = Fx3uPlcClient.FormatPointName("Y", yIndex);

        _yButtons[yIndex].Enabled = false;
        try
        {
            bool ack = await _plcClient.ForceYAsync(yIndex, targetOn);
            if (!ack)
            {
                _lblStatusMessage.Text = $"{pointName} 強制 {(targetOn ? "ON" : "OFF")} 未收到 ACK";
            }
            else
            {
                _lblStatusMessage.Text = $"{pointName} 已發送強制 {(targetOn ? "ON" : "OFF")}";
                await RefreshIoStatesAsync();
            }
        }
        catch (Exception ex)
        {
            _lblStatusMessage.Text = $"{pointName} 控制失敗：{ex.Message}";
        }
        finally
        {
            _yButtons[yIndex].Enabled = _plcClient.IsOpen;
        }
    }

    private void UpdateConnectionUi(bool connected)
    {
        _cmbPorts.Enabled = !connected;
        _btnRefreshPorts.Enabled = !connected;
        _btnConnect.Text = connected ? "斷線" : "連線";
        _lblConnStatus.Text = connected ? $"● 已連線 ({_plcClient.PortName})" : "● 未連線";
        _lblConnStatus.ForeColor = connected ? Color.ForestGreen : Color.Firebrick;

        foreach (Button btn in _yButtons)
        {
            btn.Enabled = connected;
        }

        if (!connected)
        {
            _sfcRunner.Stop();
            Array.Clear(_xStates, 0, _xStates.Length);
            Array.Clear(_yStates, 0, _yStates.Length);
            for (int i = 0; i < 16; i++)
            {
                _xLeds[i].IsOn = false;
                _yLeds[i].IsOn = false;
            }
            _mechatronicsControl.UpdateStates(false, ReadOnlySpan<bool>.Empty, ReadOnlySpan<bool>.Empty);
            _processFlowControl.UpdateFromSnapshot(false, null);
            _ = BroadcastDisconnectedTwinStateAsync();
        }
    }

    private async Task StopAllActiveOutputsAsync()
    {
        if (!_plcClient.IsOpen)
        {
            return;
        }
        int[] activeOutputs = { 0, 2, 3, 4, 5, 6, 7, 13, 14 };
        foreach (int idx in activeOutputs)
        {
            await _plcClient.ForceYAsync(idx, false);
        }
    }

    private void OnPlcLogMessage(string message)
    {
        if (!_chkLogEnabled.Checked || IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => OnPlcLogMessage(message));
            return;
        }

        if (_txtLog.Lines.Length > 200)
        {
            _txtLog.Clear();
        }
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
    }

    private void InitializeTwinServer()
    {
        _twinServer.OnForceYRequested = HandleTwinForceYRequestedAsync;
        _twinServer.OnVisionResultReceived = HandleVisionResultReceivedAsync;
        _twinServer.OnChuteActionRequested = HandleChuteActionRequestedAsync;
        _twinServer.ClientCountChanged += count =>
            _digitalTwinControl.UpdateServerStatus(_twinServer.IsRunning, count);
        _twinServer.LogMessage += OnPlcLogMessage;

        try
        {
            _twinServer.Start();
            _digitalTwinControl.UpdateServerStatus(_twinServer.IsRunning, _twinServer.ClientCount);
        }
        catch (Exception ex)
        {
            _digitalTwinControl.UpdateServerStatus(false, 0, ex.Message);
            _lblStatusMessage.Text = $"3D WebSocket 伺服器啟動失敗：{ex.Message}";
        }
    }

    private async Task<bool> HandleTwinForceYRequestedAsync(int index, bool on)
    {
        if (InvokeRequired)
        {
            return await Invoke(async () => await HandleTwinForceYRequestedAsync(index, on));
        }

        if (!_plcClient.IsOpen || index < 0 || index >= 16)
        {
            return false;
        }

        // EMS 互鎖：X17 == OFF（硬體急停）或軟體急停鎖定時拒絕強制輸出
        bool hardwareEmsTriggered = !_xStates[15];
        bool softwareEmsTriggered = _mechatronicsControl.LatestSnapshot?.IsEmsTriggered ?? false;
        if (hardwareEmsTriggered || softwareEmsTriggered)
        {
            _lblStatusMessage.Text = $"[3D 互鎖拒絕] 急停中，禁止強制 Y{Fx3uPlcClient.FormatPointName("Y", index)[1..]}";
            return false;
        }

        bool ack = await _plcClient.ForceYAsync(index, on);
        if (ack)
        {
            await RefreshIoStatesAsync();
        }
        return ack;
    }

    private async Task HandleVisionResultReceivedAsync(string label, double confidence, string? source)
    {
        if (InvokeRequired)
        {
            await Invoke(async () => await HandleVisionResultReceivedAsync(label, confidence, source));
            return;
        }

        VisionUpdateResult result = _visionManager.UpdateVision(
            label,
            confidence,
            source,
            _visionControl.AutoAddToChuteEnabled);

        IReadOnlyList<string> chute = _visionManager.GetChuteWorkpieces();
        _visionControl.UpdateVisionStatus(result.RecognizedClass, result.Confidence, chute.Count);

        if (result.AddedChuteWorkpiece is not null)
        {
            _lblStatusMessage.Text = $"視覺辨識 {result.AddedChuteWorkpiece}，已自動加入入料槽（共 {chute.Count} 件）";
        }

        bool refreshed = false;
        if (_visionControl.SyncPlcLampsEnabled && _plcClient.IsOpen)
        {
            bool hardwareEms = !_xStates[15];
            bool softwareEms = _mechatronicsControl.LatestSnapshot?.IsEmsTriggered ?? false;
            if (!hardwareEms && !softwareEms)
            {
                bool changed = false;
                if (_yStates[13] != result.LampTarget.RedLampOn)
                {
                    await _plcClient.ForceYAsync(13, result.LampTarget.RedLampOn);
                    changed = true;
                }
                if (_yStates[14] != result.LampTarget.YellowLampOn)
                {
                    await _plcClient.ForceYAsync(14, result.LampTarget.YellowLampOn);
                    changed = true;
                }

                if (changed)
                {
                    await RefreshIoStatesAsync();
                    refreshed = true;
                }
            }
        }

        if (!refreshed)
        {
            if (_plcClient.IsOpen)
            {
                await BroadcastTwinStateAsync(_xStates, _yStates);
            }
            else
            {
                await BroadcastDisconnectedTwinStateAsync();
            }
        }
    }

    private async Task HandleChuteActionRequestedAsync(string action, string? material)
    {
        if (InvokeRequired)
        {
            await Invoke(async () => await HandleChuteActionRequestedAsync(action, material));
            return;
        }

        if (string.Equals(action, "add", StringComparison.OrdinalIgnoreCase))
        {
            if (_visionManager.AddWorkpieceToChute(material))
            {
                _lblStatusMessage.Text = $"入料槽已增加 {material} 工件";
            }
        }
        else if (string.Equals(action, "clear", StringComparison.OrdinalIgnoreCase))
        {
            _visionManager.ClearChute();
            _lblStatusMessage.Text = "入料槽已清空";
        }
        else if (string.Equals(action, "consume", StringComparison.OrdinalIgnoreCase))
        {
            _visionManager.ConsumeFrontWorkpiece();
        }

        _visionControl.UpdateVisionStatus(
            _visionManager.CurrentClass,
            _visionManager.CurrentConfidence,
            _visionManager.GetChuteWorkpieces().Count);

        if (_plcClient.IsOpen)
        {
            await BroadcastTwinStateAsync(_xStates, _yStates);
        }
        else
        {
            await BroadcastDisconnectedTwinStateAsync();
        }
    }

    private async Task BroadcastTwinStateAsync(bool[] xStates, bool[] yStates)
    {
        if (!_twinServer.IsRunning || _mechatronicsControl.LatestSnapshot is not { } snapshot)
        {
            return;
        }

        TwinStateDto dto = TwinStateDto.FromSnapshot(
            xStates,
            yStates,
            snapshot,
            visionClass: VisionStateManager.FormatClassName(_visionManager.CurrentClass),
            visionConfidence: _visionManager.CurrentConfidence,
            chuteWorkpieces: _visionManager.GetChuteWorkpieces());
        await _twinServer.BroadcastStateAsync(dto);
    }

    private async Task BroadcastDisconnectedTwinStateAsync()
    {
        if (!_twinServer.IsRunning)
        {
            return;
        }

        var virtualY = new bool[16];
        if (_visionControl is not null && _visionControl.SyncPlcLampsEnabled)
        {
            VisionLampTarget target = VisionStateManager.GetLampTarget(_visionManager.CurrentClass);
            virtualY[13] = target.RedLampOn;
            virtualY[14] = target.YellowLampOn;
        }

        var dto = new TwinStateDto
        {
            X = new bool[16],
            Y = virtualY,
            Step = 0,
            StepPhase = "未連線 (虛擬預覽)",
            Mode = "未連線",
            Material = "None",
            Counts = new TwinCountsDto(0, 0, 0),
            IsEmsTriggered = false,
            IsAtHome = false,
            VisionClass = VisionStateManager.FormatClassName(_visionManager.CurrentClass),
            VisionConfidence = _visionManager.CurrentConfidence,
            ChuteWorkpieces = _visionManager.GetChuteWorkpieces().ToArray(),
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        await _twinServer.BroadcastStateAsync(dto);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _pollTimer.Stop();
        _twinServer.Dispose();
        base.OnFormClosing(e);
    }
}