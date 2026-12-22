using TenonReport.Contracts;

namespace TenonReport.Engine;

/// <summary>引擎内部统一的结构化诊断构造工厂。</summary>
internal static class EngineDiagnostics
{
    internal static RenderDiagnostic SchemaError(string? blockId, string message, string? columnId = null, string? fieldKey = null) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.INVALID_SCHEMA,
        Stage = RenderStage.Schema,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        Message = message
    };

    internal static RenderDiagnostic MissingRequired(
        string blockId,
        string? columnId,
        string fieldKey,
        string? recordKey,
        string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.MISSING_REQUIRED_FIELD,
        Stage = RenderStage.Binding,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        RecordKey = recordKey,
        Message = message
    };

    internal static RenderDiagnostic UndefinedField(
        string blockId,
        string? columnId,
        string fieldKey,
        string? recordKey,
        string message) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.UNDEFINED_FIELD,
        Stage = RenderStage.Binding,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        RecordKey = recordKey,
        Message = message
    };

    internal static RenderDiagnostic TypeMismatch(
        string blockId,
        string? columnId,
        string fieldKey,
        string? recordKey,
        string message,
        string? suggestion = null) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.FIELD_TYPE_MISMATCH,
        Stage = RenderStage.Binding,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        RecordKey = recordKey,
        Suggestion = suggestion,
        Message = message
    };

    internal static RenderDiagnostic Overflow(
        string? blockId,
        int pageNumber,
        string message,
        string? columnId = null,
        string? recordKey = null) => new()
    {
        Severity = DiagnosticSeverity.Error,
        Code = DiagnosticCode.BLOCK_OVERFLOW_PAGE,
        Stage = RenderStage.Pagination,
        BlockId = blockId,
        ColumnId = columnId,
        RecordKey = recordKey,
        PageNumber = pageNumber,
        Message = message
    };
}
