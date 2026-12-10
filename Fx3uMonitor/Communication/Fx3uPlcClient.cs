using System.IO.Ports;

namespace Fx3uMonitor.Communication;

/// <summary>
/// 封裝三菱 PLC FX3U Serial Port 通訊協定（9600, 7, Even, 1）。
/// </summary>
public sealed class Fx3uPlcClient : IDisposable
{
    public const byte Stx = 0x02;
    public const byte Etx = 0x03;
    public const byte Ack = 0x06;
    public const byte Nak = 0x15;

    public const int BaudRate = 9600;
    public const int DataBits = 7;
    public const Parity PortParity = Parity.Even;
    public const StopBits PortStopBits = StopBits.One;

    /// <summary>讀取 Y0~Y17 指令：02 30 30 30 41 30 30 32 03 36 36</summary>
    public static ReadOnlySpan<byte> ReadYCommand => new byte[]
    {
        0x02, 0x30, 0x30, 0x30, 0x41, 0x30, 0x30, 0x32, 0x03, 0x36, 0x36
    };

    /// <summary>讀取 X0~X17 指令：02 30 30 30 38 30 30 32 03 35 44</summary>
    public static ReadOnlySpan<byte> ReadXCommand => new byte[]
    {
        0x02, 0x30, 0x30, 0x30, 0x38, 0x30, 0x30, 0x32, 0x03, 0x35, 0x44
    };

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private SerialPort? _serialPort;
    private bool _disposed;

    /// <summary>是否驗證讀取回應的 Checksum（預設開啟）。</summary>
    public bool ValidateResponseChecksum { get; set; } = true;

    /// <summary>通訊紀錄回呼（TX / RX Hex）。</summary>
    public event Action<string>? LogMessage;

    public bool IsOpen => _serialPort?.IsOpen ?? false;

    public string? PortName => _serialPort?.PortName;

    /// <summary>取得目前系統可用的 COM Port 名稱清單。</summary>
    public static string[] GetAvailablePorts() =>
        SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>開啟並連線至指定的 COM Port。</summary>
    public void Connect(string portName, int readTimeoutMs = 1000, int writeTimeoutMs = 1000)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);

        Disconnect();

        var port = new SerialPort(portName, BaudRate, PortParity, DataBits, PortStopBits)
        {
            ReadTimeout = readTimeoutMs,
            WriteTimeout = writeTimeoutMs,
            DtrEnable = true,
            RtsEnable = true
        };
        port.Open();
        _serialPort = port;
        LogMessage?.Invoke($"已連線 {portName} ({BaudRate}, {DataBits}, E, 1, DTR/RTS=ON)");
    }

    /// <summary>中斷 Serial Port 連線。</summary>
    public void Disconnect()
    {
        if (_serialPort is null)
        {
            return;
        }

        string? name = _serialPort.PortName;
        try
        {
            if (_serialPort.IsOpen)
            {
                _serialPort.Close();
            }
        }
        finally
        {
            _serialPort.Dispose();
            _serialPort = null;
            LogMessage?.Invoke($"已斷線 {name}");
        }
    }

    /// <summary>讀取 Y0~Y7 與 Y10~Y17（共 16 點）目前狀態。</summary>
    public Task<bool[]> ReadYAsync(CancellationToken ct = default) =>
        ReadIoPointsAsync(ReadYCommand.ToArray(), ct);

    /// <summary>讀取 X0~X7 與 X10~X17（共 16 點）目前狀態。</summary>
    public Task<bool[]> ReadXAsync(CancellationToken ct = default) =>
        ReadIoPointsAsync(ReadXCommand.ToArray(), ct);

    /// <summary>強制設定指定 Y 接點（0~15 對應 Y0~Y7, Y10~Y17）為 ON 或 OFF。</summary>
    public async Task<bool> ForceYAsync(int yIndex, bool turnOn, CancellationToken ct = default)
    {
        byte[] cmd = BuildForceYCommand(yIndex, turnOn);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SerialPort port = EnsureOpenPort();
            port.DiscardInBuffer();

            LogMessage?.Invoke($"TX: {BitConverter.ToString(cmd).Replace('-', ' ')}");
            port.Write(cmd, 0, cmd.Length);

            int resp = await ReadByteAsync(port, ct).ConfigureAwait(false);
            LogMessage?.Invoke($"RX: {resp:X2}");

            return resp == Ack;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<bool[]> ReadIoPointsAsync(byte[] command, CancellationToken ct)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SerialPort port = EnsureOpenPort();
            port.DiscardInBuffer();

            LogMessage?.Invoke($"TX: {BitConverter.ToString(command).Replace('-', ' ')}");
            port.Write(command, 0, command.Length);

            byte[] frame = await ReadExactBytesAsync(port, 8, ct).ConfigureAwait(false);
            LogMessage?.Invoke($"RX: {BitConverter.ToString(frame).Replace('-', ' ')}");

            return ParseIoResponse(frame, ValidateResponseChecksum);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private SerialPort EnsureOpenPort()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_serialPort is null || !_serialPort.IsOpen)
        {
            throw new InvalidOperationException("PLC 尚未連線。");
        }
        return _serialPort;
    }

    private static async Task<int> ReadByteAsync(SerialPort port, CancellationToken ct)
    {
        byte[] buf = await ReadExactBytesAsync(port, 1, ct).ConfigureAwait(false);
        return buf[0];
    }

    private static async Task<byte[]> ReadExactBytesAsync(SerialPort port, int count, CancellationToken ct)
    {
        byte[] buffer = new byte[count];
        int offset = 0;
        var deadline = Environment.TickCount64 + port.ReadTimeout;

        while (offset < count)
        {
            ct.ThrowIfCancellationRequested();

            if (port.BytesToRead > 0)
            {
                int read = port.Read(buffer, offset, count - offset);
                offset += read;
                continue;
            }

            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException($"Serial Port 讀取逾時，預期 {count} bytes，僅收到 {offset} bytes。");
            }

            await Task.Delay(5, ct).ConfigureAwait(false);
        }

        return buffer;
    }

    /// <summary>
    /// 產生強制 Y 接點 ON/OFF 指令（9 bytes）。
    /// 格式：02 &lt;7|8&gt; 30 &lt;0..F ASCII&gt; 30 35 03 &lt;CS_HI&gt; &lt;CS_LO&gt;
    /// </summary>
    public static byte[] BuildForceYCommand(int yIndex, bool turnOn)
    {
        if (yIndex is < 0 or > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(yIndex), "yIndex 必須介於 0 到 15（Y0~Y7, Y10~Y17）。");
        }

        byte cmdByte = turnOn ? (byte)0x37 : (byte)0x38;
        byte indexAscii = ToUpperHexAscii(yIndex);

        byte[] frame = new byte[9];
        frame[0] = Stx;
        frame[1] = cmdByte;
        frame[2] = 0x30;
        frame[3] = indexAscii;
        frame[4] = 0x30;
        frame[5] = 0x35;
        frame[6] = Etx;

        (byte csHi, byte csLo) = CalculateChecksumAscii(frame.AsSpan(1, 6));
        frame[7] = csHi;
        frame[8] = csLo;
        return frame;
    }

    /// <summary>
    /// 解析 8 bytes 的 X/Y 讀取回應：02 &lt;d0&gt; &lt;d1&gt; &lt;d2&gt; &lt;d3&gt; 03 &lt;CS_HI&gt; &lt;CS_LO&gt;
    /// 對應關係：d0=4..7, d1=0..3, d2=14..17(idx 12..15), d3=10..13(idx 8..11)
    /// </summary>
    public static bool[] ParseIoResponse(ReadOnlySpan<byte> frame, bool validateChecksum = true)
    {
        if (frame.Length != 8)
        {
            throw new FormatException($"預期回應長度為 8 bytes，實際為 {frame.Length} bytes。");
        }
        if (frame[0] != Stx || frame[5] != Etx)
        {
            throw new FormatException("回應封包格式錯誤（缺少 STX 或 ETX）。");
        }

        if (validateChecksum)
        {
            (byte csHi, byte csLo) = CalculateChecksumAscii(frame.Slice(1, 5));
            if (frame[6] != csHi || frame[7] != csLo)
            {
                throw new FormatException(
                    $"Checksum 驗證失敗：預期 {(char)csHi}{(char)csLo}，實際 {(char)frame[6]}{(char)frame[7]}。");
            }
        }

        int d0 = ParseHexNibble(frame[1]); // bits 4..7
        int d1 = ParseHexNibble(frame[2]); // bits 0..3
        int d2 = ParseHexNibble(frame[3]); // bits 12..15 (Y14..Y17 / X14..X17)
        int d3 = ParseHexNibble(frame[4]); // bits 8..11  (Y10..Y13 / X10..X13)

        bool[] states = new bool[16];
        for (int bit = 0; bit < 4; bit++)
        {
            states[0 + bit] = (d1 & (1 << bit)) != 0;
            states[4 + bit] = (d0 & (1 << bit)) != 0;
            states[8 + bit] = (d3 & (1 << bit)) != 0;
            states[12 + bit] = (d2 & (1 << bit)) != 0;
        }
        return states;
    }

    /// <summary>計算 FX3U 協定 Sum-Check（將 payload 位元組總和取低位元組轉 2 碼大寫 ASCII Hex）。</summary>
    public static (byte Hi, byte Lo) CalculateChecksumAscii(ReadOnlySpan<byte> payloadWithoutStx)
    {
        int sum = 0;
        foreach (byte b in payloadWithoutStx)
        {
            sum += b;
        }
        byte lowByte = (byte)(sum & 0xFF);
        return (ToUpperHexAscii((lowByte >> 4) & 0x0F), ToUpperHexAscii(lowByte & 0x0F));
    }

    /// <summary>將 0~15 索引轉換為 PLC 八進位接點名稱（例如 Y0~Y7, Y10~Y17）。</summary>
    public static string FormatPointName(string prefix, int index)
    {
        if (index is < 0 or > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        return index < 8 ? $"{prefix}{index}" : $"{prefix}1{index - 8}";
    }

    private static byte ToUpperHexAscii(int nibble) =>
        (byte)(nibble < 10 ? ('0' + nibble) : ('A' + (nibble - 10)));

    private static int ParseHexNibble(byte asciiByte) => asciiByte switch
    {
        >= (byte)'0' and <= (byte)'9' => asciiByte - '0',
        >= (byte)'A' and <= (byte)'F' => asciiByte - 'A' + 10,
        >= (byte)'a' and <= (byte)'f' => asciiByte - 'a' + 10,
        _ => throw new FormatException($"無效的 ASCII Hex 字元：0x{asciiByte:X2}")
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Disconnect();
        _ioLock.Dispose();
    }
}