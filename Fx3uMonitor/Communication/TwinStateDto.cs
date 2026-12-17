using System.Text.Json.Serialization;
using Fx3uMonitor.Models;

namespace Fx3uMonitor.Communication;

/// <summary>
/// 產量計數 DTO（塑膠 / 金屬 / 總計）。
/// </summary>
public sealed record TwinCountsDto(
    [property: JsonPropertyName("plastic")] int Plastic,
    [property: JsonPropertyName("metal")] int Metal,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// 推送至 3D 數位孿生前端之 WebSocket 即時狀態封包。
/// </summary>
public sealed record TwinStateDto
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "state";

    /// <summary>X0~X7, X10~X17 共 16 點輸入狀態。</summary>
    [JsonPropertyName("x")]
    public bool[] X { get; init; } = new bool[16];

    /// <summary>Y0~Y7, Y10~Y17 共 16 點輸出狀態。</summary>
    [JsonPropertyName("y")]
    public bool[] Y { get; init; } = new bool[16];

    /// <summary>目前步進編號（對應 MechatronicsSnapshot.ActiveStepIndex）。</summary>
    [JsonPropertyName("step")]
    public int Step { get; init; }

    /// <summary>目前步進階段文字（對應 MechatronicsSnapshot.StepPhase）。</summary>
    [JsonPropertyName("stepPhase")]
    public string StepPhase { get; init; } = string.Empty;

    /// <summary>目前操作模式文字（對應 MechatronicsSnapshot.ModeText）。</summary>
    [JsonPropertyName("mode")]
    public string Mode { get; init; } = string.Empty;

    /// <summary>目前工件材質（None / Plastic / Metal）。</summary>
    [JsonPropertyName("material")]
    public string Material { get; init; } = "None";

    /// <summary>產量計數。</summary>
    [JsonPropertyName("counts")]
    public TwinCountsDto Counts { get; init; } = new(0, 0, 0);

    /// <summary>急停是否觸發（X17 == OFF）。</summary>
    [JsonPropertyName("isEmsTriggered")]
    public bool IsEmsTriggered { get; init; }

    /// <summary>機台是否位於原點。</summary>
    [JsonPropertyName("isAtHome")]
    public bool IsAtHome { get; init; }

    /// <summary>視覺辨識結果（Yellow / Silver / NULL）。</summary>
    [JsonPropertyName("visionClass")]
    public string VisionClass { get; init; } = "NULL";

    /// <summary>視覺辨識信心度（0.0 ~ 1.0）。</summary>
    [JsonPropertyName("visionConfidence")]
    public double VisionConfidence { get; init; }

    /// <summary>入料槽內待進料工件佇列（Yellow / Silver）。</summary>
    [JsonPropertyName("chuteWorkpieces")]
    public string[] ChuteWorkpieces { get; init; } = Array.Empty<string>();

    /// <summary>Unix Epoch 毫秒時間戳記。</summary>
    [JsonPropertyName("timestampMs")]
    public long TimestampMs { get; init; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 由 X/Y 陣列與 <see cref="MechatronicsSnapshot"/> 建立標準狀態封包。
    /// </summary>
    public static TwinStateDto FromSnapshot(
        ReadOnlySpan<bool> x,
        ReadOnlySpan<bool> y,
        MechatronicsSnapshot snapshot,
        long? timestampMs = null,
        string visionClass = "NULL",
        double visionConfidence = 0,
        IReadOnlyList<string>? chuteWorkpieces = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var xCopy = new bool[16];
        var yCopy = new bool[16];
        x[..Math.Min(16, x.Length)].CopyTo(xCopy);
        y[..Math.Min(16, y.Length)].CopyTo(yCopy);

        return new TwinStateDto
        {
            Type = "state",
            X = xCopy,
            Y = yCopy,
            Step = snapshot.ActiveStepIndex,
            StepPhase = snapshot.StepPhase,
            Mode = snapshot.ModeText,
            Material = snapshot.Material.ToString(),
            Counts = new TwinCountsDto(snapshot.PlasticCount, snapshot.MetalCount, snapshot.TotalCount),
            IsEmsTriggered = snapshot.IsEmsTriggered,
            IsAtHome = snapshot.IsAtHome,
            VisionClass = visionClass,
            VisionConfidence = visionConfidence,
            ChuteWorkpieces = chuteWorkpieces is null ? Array.Empty<string>() : chuteWorkpieces.ToArray(),
            TimestampMs = timestampMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }
}

/// <summary>
/// 前端傳回 C# 之強制 Y 接點請求封包。
/// </summary>
public sealed record ForceYRequestDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("on")] bool On);

/// <summary>
/// C# 回覆前端之強制 Y 接點結果封包。
/// </summary>
public sealed record ForceYResultDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("on")] bool On,
    [property: JsonPropertyName("accepted")] bool Accepted,
    [property: JsonPropertyName("reason")] string Reason);

/// <summary>
/// 前端視覺辨識傳回 C# 之辨識結果封包。
/// </summary>
public sealed record VisionResultRequestDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("confidence")] double Confidence,
    [property: JsonPropertyName("source")] string? Source);

/// <summary>
/// 前端入料槽操作封包（add / clear / consume）。
/// </summary>
public sealed record ChuteActionRequestDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("material")] string? Material);
