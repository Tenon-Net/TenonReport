using System.Text.Json;
using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

public sealed record PageWatermarkOptions
{
    public required string Text { get; init; }
    public float FontSizePt { get; init; } = 42f;
    public float AngleDegrees { get; init; } = -35f;
    public float Opacity { get; init; } = 0.14f;
    public string ColorHex { get; init; } = "#6B7280";
    public bool RepeatTile { get; init; }
}

public sealed record BindingOptions
{
    public BindingMode Mode { get; init; } = BindingMode.Compatible;
}

public sealed record RenderRequest
{
    public required ReportTemplate Template { get; init; }
    public required JsonElement Data { get; init; }
    public DataCatalog? Catalog { get; init; }
    public string? FontKey { get; init; }
    /// <summary>宿主预先鉴权并注入的受控资源表（键 -> 图像字节），引擎严禁自行访问外部 URL 或磁盘路径。</summary>
    public IReadOnlyDictionary<string, byte[]>? Resources { get; init; }
    /// <summary>可选逐页文字水印配置；开启或关闭水印不影响正文分页与页数。</summary>
    public PageWatermarkOptions? Watermark { get; init; }
    /// <summary>宿主控制的数据绑定与模板校验策略；默认 Compatible 保持既有兼容行为，正式出件推荐启用 Strict。</summary>
    public BindingOptions? Binding { get; init; }
}

public sealed record RenderDiagnostic
{
    public required DiagnosticSeverity Severity { get; init; }
    public required DiagnosticCode Code { get; init; }
    public required RenderStage Stage { get; init; }
    public string? BlockId { get; init; }
    public string? ColumnId { get; init; }
    public string? FieldKey { get; init; }
    public string? RecordKey { get; init; }
    public int? PageNumber { get; init; }
    public string? Expression { get; init; }
    public string? Suggestion { get; init; }
    public required string Message { get; init; }
}

public sealed record RenderResult
{
    public required bool Success { get; init; }
    public byte[]? PdfBytes { get; init; }
    public int PageCount { get; init; }
    public string? PdfSha256 { get; init; }
    public IReadOnlyList<RenderDiagnostic> Diagnostics { get; init; } = [];
}

public static class TenonJson
{
    public static JsonSerializerOptions DefaultOptions { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            AllowOutOfOrderMetadataProperties = true,
            WriteIndented = false
        };
    }

    public static string SerializeTemplate(ReportTemplate template) =>
        JsonSerializer.Serialize(template, DefaultOptions);

    public static ReportTemplate DeserializeTemplate(string json) =>
        JsonSerializer.Deserialize<ReportTemplate>(json, DefaultOptions)
        ?? throw new JsonException("无法反序列化 ReportTemplate：结果为空。");
}
