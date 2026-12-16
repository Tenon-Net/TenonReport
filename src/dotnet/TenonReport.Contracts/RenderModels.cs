using System.Text.Json;
using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

public sealed record RenderRequest
{
    public required ReportTemplate Template { get; init; }
    public required JsonElement Data { get; init; }
    public DataCatalog? Catalog { get; init; }
    public string? FontKey { get; init; }
    /// <summary>宿主预先鉴权并注入的受控资源表（键 -> 图像字节），引擎严禁自行访问外部 URL 或磁盘路径。</summary>
    public IReadOnlyDictionary<string, byte[]>? Resources { get; init; }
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
