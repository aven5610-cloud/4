namespace Fx3uMonitor.Communication;

/// <summary>
/// 離線測試與展示用之 FX3U PLC 模擬用戶端，模擬 X0~X17 與 Y0~Y17 接點及機構極限回饋。
/// </summary>
public sealed class MockFx3uClient
{
    private readonly object _lock = new();
    private readonly bool[] _x = new bool[16];
    private readonly bool[] _y = new bool[16];
    private int _demoStep;
    private bool _demoMetalTurn = true;

    public bool IsOpen { get; private set; }

    public event Action<string>? LogMessage;

    public MockFx3uClient(bool autoConnect = true)
    {
        ResetToHome();
        if (autoConnect)
        {
            Connect();
        }
    }

    public void Connect()
    {
        lock (_lock)
        {
            IsOpen = true;
        }
        LogMessage?.Invoke("MockFx3uClient 已連線（離線模擬模式）");
    }

    public void Disconnect()
    {
        lock (_lock)
        {
            IsOpen = false;
        }
        LogMessage?.Invoke("MockFx3uClient 已斷線");
    }

    /// <summary>重置為原點待機狀態（X1, X3, X4, X6, X17, Y17 = ON）。</summary>
    public void ResetToHome()
    {
        lock (_lock)
        {
            Array.Clear(_x);
            Array.Clear(_y);

            _x[1] = true;  // X1 a0 蓋印缸上端點
            _x[3] = true;  // X3 b0 鑽孔缸上端點
            _x[4] = true;  // X4 c0 夾料缸後端點
            _x[6] = true;  // X6 s0 分度盤定位
            _x[11] = true; // X13 COS1 工作模式
            _x[15] = true; // X17 EMS NC 正常

            _y[15] = true; // Y17 綠燈 GL
            _demoStep = 0;
        }
    }

    public Task<bool[]> ReadXAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            EnsureOpen();
            return Task.FromResult((bool[])_x.Clone());
        }
    }

    public Task<bool[]> ReadYAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            EnsureOpen();
            return Task.FromResult((bool[])_y.Clone());
        }
    }

    /// <summary>
    /// 強制設定 Y 接點（0~15 對應 Y0~Y7, Y10~Y17），並模擬對應汽缸/分度盤極限感測器回饋。
    /// 若急停觸發（X17 == OFF）則拒絕並回傳 false。
    /// </summary>
    public Task<bool> ForceYAsync(int yIndex, bool turnOn, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (yIndex < 0 || yIndex > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(yIndex), "Y index must be between 0 and 15.");
        }

        lock (_lock)
        {
            EnsureOpen();

            // 急停互鎖：X17 (index 15) 為 OFF 時拒絕強制輸出
            if (!_x[15])
            {
                LogMessage?.Invoke($"[Mock] 急停中，拒絕 ForceY(Y{yIndex}, {turnOn})");
                return Task.FromResult(false);
            }

            _y[yIndex] = turnOn;
            ApplyActuatorFeedback(yIndex, turnOn);
            LogMessage?.Invoke($"[Mock] ForceY index={yIndex} -> {(turnOn ? "ON" : "OFF")}");
            return Task.FromResult(true);
        }
    }

    /// <summary>設定急停狀態（triggered=true 時 X17=OFF 並清除動作輸出、點亮紅燈 Y15）。</summary>
    public void SetEmsTriggered(bool triggered)
    {
        lock (_lock)
        {
            _x[15] = !triggered;
            if (triggered)
            {
                for (int i = 0; i <= 7; i++)
                {
                    _y[i] = false;
                }
                _y[13] = true;  // Y15 紅燈
                _y[15] = false; // Y17 綠燈
            }
            else
            {
                _y[13] = false;
                _y[15] = true;
            }
        }
    }

    /// <summary>手動設定指定 X 輸入點（0~15）。</summary>
    public void SetInput(int xIndex, bool value)
    {
        if (xIndex < 0 || xIndex > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(xIndex), "X index must be between 0 and 15.");
        }

        lock (_lock)
        {
            _x[xIndex] = value;
        }
    }

    /// <summary>推進一個離線展示循環步進，供無實體 PLC 時展示 3D 數位孿生動作。</summary>
    public void StepDemoCycle()
    {
        lock (_lock)
        {
            if (!IsOpen || !_x[15])
            {
                return;
            }

            switch (_demoStep)
            {
                case 0: // 進料感測
                    _x[8] = true;            // p0 進料
                    _x[7] = _demoMetalTurn;  // s1 材質感測
                    _y[14] = true;           // YL 運轉黃燈
                    break;
                case 1: // 蓋印下降 (Y0 ON)
                    _x[8] = false;
                    _y[0] = true;
                    ApplyActuatorFeedback(0, true);
                    break;
                case 2: // 蓋印復歸 (Y0 OFF)
                    _y[0] = false;
                    ApplyActuatorFeedback(0, false);
                    break;
                case 3: // 分度盤旋轉 (Y6 ON)
                    _y[6] = true;
                    ApplyActuatorFeedback(6, true);
                    break;
                case 4: // 分度盤定位 (Y6 OFF)
                    _y[6] = false;
                    ApplyActuatorFeedback(6, false);
                    break;
                case 5: // 若為金屬件：夾持 + 鑽孔下降
                    if (_demoMetalTurn)
                    {
                        _y[5] = true;  // 夾料
                        ApplyActuatorFeedback(5, true);
                        _y[7] = true;  // 鑽孔馬達
                        _y[2] = true;  // 鑽孔下
                        ApplyActuatorFeedback(2, true);
                    }
                    break;
                case 6: // 鑽孔上升 + 退回夾爪
                    if (_demoMetalTurn)
                    {
                        _y[2] = false;
                        _y[3] = true;
                        ApplyActuatorFeedback(3, true);
                        _y[7] = false;
                        _y[5] = false;
                        _y[4] = true;
                        ApplyActuatorFeedback(4, true);
                    }
                    break;
                case 7: // 出料感測 ON
                    _y[3] = false;
                    _y[4] = false;
                    _x[7] = false;
                    _x[9] = true; // p1 出料
                    break;
                case 8: // 出料完成 (p1 OFF -> 觸發計數)
                    _x[9] = false;
                    _y[14] = false;
                    _demoMetalTurn = !_demoMetalTurn;
                    break;
            }

            _demoStep = (_demoStep + 1) % 9;
        }
    }

    private void ApplyActuatorFeedback(int yIndex, bool turnOn)
    {
        switch (yIndex)
        {
            case 0: // Y0 蓋印缸
                _x[0] = turnOn;   // a1 下端點
                _x[1] = !turnOn;  // a0 上端點
                break;
            case 2: // Y2 鑽孔缸下
                if (turnOn)
                {
                    _y[3] = false;
                    _x[2] = true;  // b1
                    _x[3] = false; // b0
                }
                else if (!_y[3])
                {
                    _x[2] = false;
                    _x[3] = true;
                }
                break;
            case 3: // Y3 鑽孔缸上
                if (turnOn)
                {
                    _y[2] = false;
                    _x[2] = false;
                    _x[3] = true;
                }
                break;
            case 4: // Y4 夾料缸退回
                if (turnOn)
                {
                    _y[5] = false;
                    _x[4] = true;  // c0
                    _x[5] = false; // c1
                }
                break;
            case 5: // Y5 夾料缸夾持
                if (turnOn)
                {
                    _y[4] = false;
                    _x[4] = false; // c0
                    _x[5] = true;  // c1
                }
                else if (!_y[4])
                {
                    _x[4] = true;
                    _x[5] = false;
                }
                break;
            case 6: // Y6 分度盤
                _x[6] = !turnOn; // s0 定位感測
                break;
        }
    }

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("MockFx3uClient is not connected.");
        }
    }
}
