using Fx3uMonitor.Communication;
using Fx3uMonitor.Controls;

namespace Fx3uMonitor;

public partial class MainForm : Form
{
    private readonly Fx3uPlcClient _plcClient = new();
    private readonly System.Windows.Forms.Timer _pollTimer = new();

    private readonly LedIndicator[] _xLeds = new LedIndicator[16];
    private readonly LedIndicator[] _yLeds = new LedIndicator[16];
    private readonly Button[] _yButtons = new Button[16];
    private readonly bool[] _yStates = new bool[16];

    private ComboBox _cmbPorts = null!;
    private Button _btnRefreshPorts = null!;
    private Button _btnConnect = null!;
    private Label _lblConnStatus = null!;
    private Label _lblStatusMessage = null!;
    private CheckBox _chkLogEnabled = null!;
    private TextBox _txtLog = null!;
    private MechatronicsMonitorControl _mechatronicsControl = null!;

    private bool _isPolling;

    public MainForm()
    {
        InitializeComponent();
        BuildMonitorLayout();

        _plcClient.LogMessage += OnPlcLogMessage;
        _pollTimer.Interval = 200;
        _pollTimer.Tick += PollTimer_Tick;

        _mechatronicsControl.BindPlc(
            _plcClient,
            RefreshIoStatesAsync,
            msg => _lblStatusMessage.Text = msg);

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

        tabControl.TabPages.Add(tabIo);
        tabControl.TabPages.Add(tabMechatronics);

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
            _lblStatusMessage.Text = $"已連線至 {portName}，輪詢中 (200ms)";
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

        Array.Copy(yStates, _yStates, 16);

        for (int i = 0; i < 16; i++)
        {
            _yLeds[i].IsOn = yStates[i];
            _xLeds[i].IsOn = xStates[i];
        }

        _mechatronicsControl.UpdateStates(_plcClient.IsOpen, xStates, yStates);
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
            Array.Clear(_yStates, 0, _yStates.Length);
            for (int i = 0; i < 16; i++)
            {
                _xLeds[i].IsOn = false;
                _yLeds[i].IsOn = false;
            }
            _mechatronicsControl.UpdateStates(false, ReadOnlySpan<bool>.Empty, ReadOnlySpan<bool>.Empty);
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
}