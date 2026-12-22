using System.Text.Json;
using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

/// <summary>枚举按 camelCase 字符串序列化（如 <c>"portrait"</c>、<c>"required"</c>）。</summary>
public sealed class CamelCaseEnumConverter : JsonStringEnumConverter
{
    /// <summary>初始化 camelCase 枚举字符串转换器。</summary>
    public CamelCaseEnumConverter() : base(JsonNamingPolicy.CamelCase)
    {
    }
}

/// <summary>纸张排布方向。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum PageOrientation
{
    /// <summary>纵向（默认宽高）。</summary>
    Portrait,
    /// <summary>横向（交换宽高排布）。</summary>
    Landscape
}

/// <summary>文本水平对齐方式。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum TextAlign
{
    /// <summary>左对齐。</summary>
    Left,
    /// <summary>居中对齐。</summary>
    Center,
    /// <summary>右对齐。</summary>
    Right
}

/// <summary>区块跨页保持完整性策略。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum KeepTogetherMode
{
    /// <summary>允许按子区域或内容拆分跨页。</summary>
    Auto,
    /// <summary>必须整块保持在同一页；单页仍放不下时报错阻断。</summary>
    Required
}

/// <summary>渲染诊断级别。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum DiagnosticSeverity
{
    /// <summary>提示性警告，不阻断 PDF 输出。</summary>
    Warning,
    /// <summary>阻断性错误，存在任意错误时不会输出 PDF。</summary>
    Error
}

/// <summary>渲染流水线阶段。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum RenderStage
{
    /// <summary>模板结构与参数静态校验阶段。</summary>
    Schema,
    /// <summary>数据字段绑定与类型校验阶段。</summary>
    Binding,
    /// <summary>文字塑形与字形覆盖检查阶段。</summary>
    Shaping,
    /// <summary>流式测量与分页阶段。</summary>
    Pagination,
    /// <summary>矢量 PDF 绘制写出阶段。</summary>
    Rendering
}

/// <summary>诊断码按原样（UPPER_SNAKE）序列化。</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticCode
{
    /// <summary>模板结构、参数范围或资源格式无效。</summary>
    INVALID_SCHEMA,
    /// <summary>必填字段缺失、为 null 或仅含空白字符。</summary>
    MISSING_REQUIRED_FIELD,
    /// <summary>运行时字段值类型或格式与契约不兼容。</summary>
    FIELD_TYPE_MISMATCH,
    /// <summary>当前字体及回退链缺少字符字形。</summary>
    MISSING_FONT_GLYPH,
    /// <summary>区块或内容尺寸超出单页有效内容区。</summary>
    BLOCK_OVERFLOW_PAGE,
    /// <summary>引用的图片资源未在宿主授权资源表中提供。</summary>
    RESOURCE_NOT_AUTHORIZED,
    /// <summary>请求的逻辑字体键未在字体注册表中注册。</summary>
    FONT_NOT_REGISTERED,
    /// <summary>严格模式下引用了未定义字段或未知系统变量。</summary>
    UNDEFINED_FIELD
}

/// <summary>宿主受控的数据绑定校验策略。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum BindingMode
{
    /// <summary>兼容模式：适合设计态草稿预览，未知变量给警告。</summary>
    Compatible,
    /// <summary>严格模式：推荐正式出件使用，严格检查未定义字段、非空约束与未知系统变量。</summary>
    Strict
}

/// <summary>字段目录声明的运行时数据类型。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum FieldDataType
{
    /// <summary>字符串类型。</summary>
    String,
    /// <summary>十进制数值类型。</summary>
    Number,
    /// <summary>日期或 ISO-8601 时间戳类型。</summary>
    Date,
    /// <summary>布尔类型。</summary>
    Boolean,
    /// <summary>对象数组集合类型。</summary>
    Collection
}

/// <summary>签字复核区布局模式。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum SignatureLayoutMode
{
    /// <summary>统一多列网格布局。</summary>
    Grid,
    /// <summary>顶部通栏与左右分栏组合布局。</summary>
    SplitColumns
}

/// <summary>签字格在组合布局模式下的所属区域。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum SignatureSlotPlacement
{
    /// <summary>自动排布（在分栏模式下默认归入左栏）。</summary>
    Auto,
    /// <summary>顶部通栏区域。</summary>
    Top,
    /// <summary>左侧分栏区域。</summary>
    Left,
    /// <summary>右侧分栏区域。</summary>
    Right
}

/// <summary>受控矢量条码制式。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum BarcodeSymbology
{
    /// <summary>Code 128 一维条码（仅支持 ASCII 可打印字符）。</summary>
    Code128,
    /// <summary>QR 二维码（支持 UTF-8 多语种内容）。</summary>
    QrCode
}

/// <summary>QR 二维码容错等级。</summary>
[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum QrErrorCorrectionLevel
{
    /// <summary>低容错（约 7%）。</summary>
    L,
    /// <summary>中容错（约 15%，默认）。</summary>
    M,
    /// <summary>较高容错（约 25%）。</summary>
    Q,
    /// <summary>高容错（约 30%）。</summary>
    H
}
