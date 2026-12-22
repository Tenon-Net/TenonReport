using System.Text.Json;
using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

/// <summary>逐页文字水印选项；启用或关闭水印均不影响正文分页结果。</summary>
public sealed record PageWatermarkOptions
{
    /// <summary>水印文本内容，支持多行换行。</summary>
    public required string Text { get; init; }
    /// <summary>水印字号（pt），默认 42 pt。</summary>
    public float FontSizePt { get; init; } = 42f;
    /// <summary>旋转角度（度），默认 -35°。</summary>
    public float AngleDegrees { get; init; } = -35f;
    /// <summary>不透明度，合法范围为 <c>(0, 1]</c>，默认 0.14。</summary>
    public float Opacity { get; init; } = 0.14f;
    /// <summary>十六进制颜色字符串，默认 <c>"#6B7280"</c>。</summary>
    public string ColorHex { get; init; } = "#6B7280";
    /// <summary>是否按纵向三段平铺重复绘制水印。</summary>
    public bool RepeatTile { get; init; }
}

/// <summary>宿主控制的数据绑定校验配置。</summary>
public sealed record BindingOptions
{
    /// <summary>绑定校验模式，默认 <see cref="BindingMode.Compatible"/>。</summary>
    public BindingMode Mode { get; init; } = BindingMode.Compatible;
}

/// <summary>单次报表渲染请求契约。</summary>
public sealed record RenderRequest
{
    /// <summary>待渲染的报表模板。</summary>
    public required ReportTemplate Template { get; init; }
    /// <summary>已授权的根级业务数据 JSON 对象。</summary>
    public required JsonElement Data { get; init; }
    /// <summary>可选字段目录，提供类型、非空与必填约束。</summary>
    public DataCatalog? Catalog { get; init; }
    /// <summary>可选逻辑字体键；未指定时回退使用模板 <see cref="PageSettings.FontKey"/>。</summary>
    public string? FontKey { get; init; }
    /// <summary>宿主预先鉴权并注入的受控资源表（键 -> 图像字节），引擎严禁自行访问外部 URL 或磁盘路径。</summary>
    public IReadOnlyDictionary<string, byte[]>? Resources { get; init; }
    /// <summary>可选逐页文字水印配置；开启或关闭水印不影响正文分页与页数。</summary>
    public PageWatermarkOptions? Watermark { get; init; }
    /// <summary>宿主控制的数据绑定与模板校验策略；默认 Compatible 保持既有兼容行为，正式出件推荐启用 Strict。</summary>
    public BindingOptions? Binding { get; init; }
}

/// <summary>结构化渲染诊断条目，用于定位模板、绑定、字形或排版问题。</summary>
public sealed record RenderDiagnostic
{
    /// <summary>诊断严重级别。</summary>
    public required DiagnosticSeverity Severity { get; init; }
    /// <summary>稳定诊断错误码。</summary>
    public required DiagnosticCode Code { get; init; }
    /// <summary>产生诊断的渲染阶段。</summary>
    public required RenderStage Stage { get; init; }
    /// <summary>关联的区块标识（或页眉/页脚区域标识）。</summary>
    public string? BlockId { get; init; }
    /// <summary>关联的列标识、明细项标识、槽位标识或子区域标识。</summary>
    public string? ColumnId { get; init; }
    /// <summary>关联的字段键或数据集键。</summary>
    public string? FieldKey { get; init; }
    /// <summary>关联的记录键或行/组序号。</summary>
    public string? RecordKey { get; init; }
    /// <summary>关联的页码（从 1 开始）。</summary>
    public int? PageNumber { get; init; }
    /// <summary>触发问题的原始占位符或变量表达式。</summary>
    public string? Expression { get; init; }
    /// <summary>建议修正值（例如拼写建议或建议切换的条码制式）。</summary>
    public string? Suggestion { get; init; }
    /// <summary>面向用户的中文诊断说明。</summary>
    public required string Message { get; init; }
}

/// <summary>单次报表渲染输出结果；若存在任意 Error 级诊断则 <see cref="Success"/> 为 <c>false</c> 且 <see cref="PdfBytes"/> 为 <c>null</c>。</summary>
public sealed record RenderResult
{
    /// <summary>是否渲染成功。</summary>
    public required bool Success { get; init; }
    /// <summary>生成的矢量 PDF 原始字节流；失败时为 <c>null</c>。</summary>
    public byte[]? PdfBytes { get; init; }
    /// <summary>生成 PDF 的总页数。</summary>
    public int PageCount { get; init; }
    /// <summary>生成 PDF 的 SHA-256 小写十六进制指纹。</summary>
    public string? PdfSha256 { get; init; }
    /// <summary>本次渲染产生的全部警告与错误诊断。</summary>
    public IReadOnlyList<RenderDiagnostic> Diagnostics { get; init; } = [];
}

/// <summary>TenonReport 统一 JSON 序列化辅助类。</summary>
public static class TenonJson
{
    /// <summary>公共默认 JSON 序列化配置（camelCase、忽略 null 属性、允许元数据属性乱序）。</summary>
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

    /// <summary>将报表模板序列化为 JSON 字符串。</summary>
    public static string SerializeTemplate(ReportTemplate template) =>
        JsonSerializer.Serialize(template, DefaultOptions);

    /// <summary>从 JSON 字符串反序列化报表模板。</summary>
    public static ReportTemplate DeserializeTemplate(string json) =>
        JsonSerializer.Deserialize<ReportTemplate>(json, DefaultOptions)
        ?? throw new JsonException("无法反序列化 ReportTemplate：结果为空。");
}
