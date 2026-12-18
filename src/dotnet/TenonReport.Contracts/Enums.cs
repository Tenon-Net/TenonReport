using System.Text.Json;
using System.Text.Json.Serialization;

namespace TenonReport.Contracts;

/// <summary>枚举按 camelCase 字符串序列化（如 "portrait"、"required"）。</summary>
public sealed class CamelCaseEnumConverter : JsonStringEnumConverter
{
    public CamelCaseEnumConverter() : base(JsonNamingPolicy.CamelCase)
    {
    }
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum PageOrientation
{
    Portrait,
    Landscape
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum TextAlign
{
    Left,
    Center,
    Right
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum KeepTogetherMode
{
    Auto,
    Required
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum DiagnosticSeverity
{
    Warning,
    Error
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum RenderStage
{
    Schema,
    Binding,
    Shaping,
    Pagination,
    Rendering
}

/// <summary>诊断码按原样（UPPER_SNAKE）序列化。</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticCode
{
    INVALID_SCHEMA,
    MISSING_REQUIRED_FIELD,
    FIELD_TYPE_MISMATCH,
    MISSING_FONT_GLYPH,
    BLOCK_OVERFLOW_PAGE,
    RESOURCE_NOT_AUTHORIZED,
    FONT_NOT_REGISTERED,
    UNDEFINED_FIELD
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum BindingMode
{
    Compatible,
    Strict
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum FieldDataType
{
    String,
    Number,
    Date,
    Boolean,
    Collection
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum SignatureLayoutMode
{
    Grid,
    SplitColumns
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum SignatureSlotPlacement
{
    Auto,
    Top,
    Left,
    Right
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum BarcodeSymbology
{
    Code128,
    QrCode
}

[JsonConverter(typeof(CamelCaseEnumConverter))]
public enum QrErrorCorrectionLevel
{
    L,
    M,
    Q,
    H
}
