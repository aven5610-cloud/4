namespace Fx3uMonitor.Models;

/// <summary>
/// Teachable Machine 視覺辨識分類結果。
/// </summary>
public enum VisionClass
{
    Null,
    Yellow,
    Silver
}

/// <summary>
/// 視覺辨識燈號輸出目標（對應 Y15 紅燈與 Y16 黃燈）。
/// </summary>
public readonly record struct VisionLampTarget(bool RedLampOn, bool YellowLampOn);

/// <summary>
/// 視覺辨識更新結果，描述燈號目標與是否新增工件至入料槽。
/// </summary>
public sealed record VisionUpdateResult(
    VisionClass RecognizedClass,
    double Confidence,
    bool ClassChanged,
    VisionLampTarget LampTarget,
    string? AddedChuteWorkpiece);

/// <summary>
/// 管理 Google Teachable Machine 視覺辨識狀態、燈號對應（Yellow→黃燈、Silver→紅燈、NULL→不亮燈）
/// 以及 3D/實體同步的入料槽工件佇列。
/// </summary>
public sealed class VisionStateManager
{
    public const string DefaultModelUrl = "https://teachablemachine.withgoogle.com/models/f3veYD1HJ/";
    public const int DefaultMaxChuteCapacity = 6;

    private readonly object _lock = new();
    private readonly List<string> _chuteWorkpieces = new();
    private readonly int _maxChuteCapacity;
    private bool _prevFeedSensorOn;

    public VisionStateManager(int maxChuteCapacity = DefaultMaxChuteCapacity)
    {
        if (maxChuteCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChuteCapacity), "入料槽最大容量必須大於 0。");
        }

        _maxChuteCapacity = maxChuteCapacity;
    }

    public VisionClass CurrentClass { get; private set; } = VisionClass.Null;
    public double CurrentConfidence { get; private set; }
    public string LastSource { get; private set; } = "none";

    public IReadOnlyList<string> GetChuteWorkpieces()
    {
        lock (_lock)
        {
            return _chuteWorkpieces.ToArray();
        }
    }

    /// <summary>
    /// 將模型輸出的類別名稱正規化為 <see cref="VisionClass"/>。
    /// </summary>
    public static VisionClass ParseClass(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return VisionClass.Null;
        }

        string trimmed = label.Trim();
        if (string.Equals(trimmed, "Yellow", StringComparison.OrdinalIgnoreCase))
        {
            return VisionClass.Yellow;
        }

        if (string.Equals(trimmed, "Silver", StringComparison.OrdinalIgnoreCase))
        {
            return VisionClass.Silver;
        }

        return VisionClass.Null;
    }

    /// <summary>
    /// 取得序列化顯示名稱（"Yellow" / "Silver" / "NULL"）。
    /// </summary>
    public static string FormatClassName(VisionClass visionClass) => visionClass switch
    {
        VisionClass.Yellow => "Yellow",
        VisionClass.Silver => "Silver",
        _ => "NULL"
    };

    /// <summary>
    /// 依視覺分類取得目標燈號：Yellow→亮黃燈(Y16)，Silver→亮紅燈(Y15)，NULL→不亮燈。
    /// </summary>
    public static VisionLampTarget GetLampTarget(VisionClass visionClass) => visionClass switch
    {
        VisionClass.Yellow => new VisionLampTarget(RedLampOn: false, YellowLampOn: true),
        VisionClass.Silver => new VisionLampTarget(RedLampOn: true, YellowLampOn: false),
        _ => new VisionLampTarget(RedLampOn: false, YellowLampOn: false)
    };

    /// <summary>
    /// 處理新的視覺辨識結果；當類別由 NULL 切換或變更為 Yellow/Silver 且啟用自動入料時，自動加入一個工件至入料槽。
    /// </summary>
    public VisionUpdateResult UpdateVision(
        string? rawLabel,
        double confidence,
        string? source = null,
        bool autoAddToChute = false)
    {
        VisionClass nextClass = ParseClass(rawLabel);
        double clampedConfidence = Math.Clamp(confidence, 0.0, 1.0);
        string? addedWorkpiece = null;
        bool classChanged;

        lock (_lock)
        {
            classChanged = CurrentClass != nextClass;
            CurrentClass = nextClass;
            CurrentConfidence = clampedConfidence;
            if (!string.IsNullOrWhiteSpace(source))
            {
                LastSource = source.Trim();
            }

            if (autoAddToChute && classChanged && nextClass is VisionClass.Yellow or VisionClass.Silver)
            {
                string wpName = FormatClassName(nextClass);
                if (TryAddWorkpieceInternal(wpName))
                {
                    addedWorkpiece = wpName;
                }
            }
        }

        return new VisionUpdateResult(
            nextClass,
            clampedConfidence,
            classChanged,
            GetLampTarget(nextClass),
            addedWorkpiece);
    }

    /// <summary>
    /// 手動或由指令新增工件至入料槽（僅接受 Yellow 或 Silver）。
    /// </summary>
    public bool AddWorkpieceToChute(string? material)
    {
        VisionClass parsed = ParseClass(material);
        if (parsed is not (VisionClass.Yellow or VisionClass.Silver))
        {
            return false;
        }

        lock (_lock)
        {
            return TryAddWorkpieceInternal(FormatClassName(parsed));
        }
    }

    /// <summary>
    /// 從入料槽前端取出一個工件（例如進料感測器 X10 p0 觸發時）。
    /// </summary>
    public string? ConsumeFrontWorkpiece()
    {
        lock (_lock)
        {
            if (_chuteWorkpieces.Count == 0)
            {
                return null;
            }

            string first = _chuteWorkpieces[0];
            _chuteWorkpieces.RemoveAt(0);
            return first;
        }
    }

    /// <summary>
    /// 當 X10 (p0) 由 OFF 轉 ON 時，自動從入料槽前端消耗一個工件以維持虛實同動。
    /// </summary>
    public string? OnFeedSensorUpdated(bool feedSensorOn)
    {
        lock (_lock)
        {
            bool risingEdge = !_prevFeedSensorOn && feedSensorOn;
            _prevFeedSensorOn = feedSensorOn;
            if (!risingEdge || _chuteWorkpieces.Count == 0)
            {
                return null;
            }

            string first = _chuteWorkpieces[0];
            _chuteWorkpieces.RemoveAt(0);
            return first;
        }
    }

    public void ClearChute()
    {
        lock (_lock)
        {
            _chuteWorkpieces.Clear();
        }
    }

    private bool TryAddWorkpieceInternal(string wpName)
    {
        if (_chuteWorkpieces.Count >= _maxChuteCapacity)
        {
            return false;
        }

        _chuteWorkpieces.Add(wpName);
        return true;
    }
}
