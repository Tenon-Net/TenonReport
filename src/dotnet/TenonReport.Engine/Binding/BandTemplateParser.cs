using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;

namespace TenonReport.Engine.Binding;

internal enum BandTokenKind
{
    Literal,
    Field,
    GroupNumber,
    PageNumber,
    TotalPages,
    RowKey,
    RowNumber
}

internal enum TemplateRegionKind
{
    HeaderFooterBand,
    BodyText,
    TableContinuationPrefix
}

internal enum FieldScope { Default, Root, Parent }

internal sealed record BandTemplateToken(BandTokenKind Kind, string Value, FieldScope Scope = FieldScope.Default)
{
    // 静态字段目录与实际数据共用相同的索引，显式引用只在指定层查找。
    public IReadOnlyList<T> SelectScope<T>(IReadOnlyList<T> stack) => Scope switch
    {
        FieldScope.Root => [stack[^1]],
        FieldScope.Parent => [stack[1]],
        _ => stack
    };
}

/// <summary>
/// 通用模板文本词法解析器：一次性区分静态字面量、转义花括号（\{ 与 \}）、业务字段 {{fieldKey}} 及区域受控系统变量。
/// 业务字段在 DataBinder 阶段转为 Literal 后，分页阶段只替换系统页码节点，杜绝业务字段内容中的占位符被二次解析。
/// </summary>
internal static partial class BandTemplateParser
{
    public const string PageVar = "{page}";
    public const string TotalPagesVar = "{totalPages}";
    public const string RowKeyVar = "{rowKey}";
    public const string RowNumberVar = "{rowNumber}";

    [GeneratedRegex(@"^[A-Za-z0-9_.\-]+$", RegexOptions.Compiled)]
    private static partial Regex ValidFieldKeyRegex();

    /// <summary>疑似系统变量的单花括号标识符（以英文字母开头，仅含字母/数字/下划线），排除 JSON 示例、数学集合与中文说明。</summary>
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex SuspectedVariableIdentifierRegex();

    public static IReadOnlyList<(string ColumnId, string SideName, TextAlign Align, string? RawText)> EnumerateSegments(HeaderFooterBand band) =>
    [
        ("left", "左侧", TextAlign.Left, band.LeftText),
        ("center", "中间", TextAlign.Center, band.CenterText),
        ("right", "右侧", TextAlign.Right, band.RightText)
    ];

    public static bool TryParse(
        string? rawTemplate,
        string blockId,
        string? columnId,
        string regionLabel,
        List<RenderDiagnostic>? diagnostics,
        out List<BandTemplateToken> tokens,
        TemplateRegionKind region = TemplateRegionKind.HeaderFooterBand,
        bool allowGroupNumber = false,
        BindingMode mode = BindingMode.Compatible,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain = null)
    {
        var result = new List<BandTemplateToken>();
        tokens = result;
        if (string.IsNullOrEmpty(rawTemplate))
        {
            return true;
        }

        var literalBuffer = new StringBuilder();
        var index = 0;
        var length = rawTemplate.Length;
        var hasBlockingError = false;

        void FlushLiteral()
        {
            if (literalBuffer.Length > 0)
            {
                result.Add(new BandTemplateToken(BandTokenKind.Literal, literalBuffer.ToString()));
                literalBuffer.Clear();
            }
        }

        void ReportUnbalancedVariable(string expression, string correction)
        {
            var severity = mode == BindingMode.Strict ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning;
            hasBlockingError |= severity == DiagnosticSeverity.Error;
            diagnostics?.Add(CreateDiagnostic(severity, blockId, columnId, null, TruncateExpr(expression),
                correction, $"{regionLabel}中的 '{TruncateExpr(expression)}' 括号未配对，建议改成 '{correction}'。"));
        }

        while (index < length)
        {
            // 1. 字面花括号转义：\{ -> {，\} -> }，\\{ -> \ + 后续花括号解析，\\} -> \ + 后续右花括号解析
            if (rawTemplate[index] == '\\' && index + 1 < length)
            {
                var next = rawTemplate[index + 1];
                if (next is '{' or '}')
                {
                    literalBuffer.Append(next);
                    index += 2;
                    continue;
                }

                if (next == '\\' && index + 2 < length && rawTemplate[index + 2] is '{' or '}')
                {
                    literalBuffer.Append('\\');
                    index += 2;
                    continue;
                }
            }

            // 跳过完整的 JSON 示例，避免把嵌套对象末尾的 }} 或字符串中的变量当作模板语法。
            if (rawTemplate[index] == '{' && TryReadJsonObject(rawTemplate, index, out var objectLength))
            {
                literalBuffer.Append(rawTemplate, index, objectLength);
                index += objectLength;
                continue;
            }

            // 2. 双左花括号：业务字段或分组上下文
            if (index + 1 < length && rawTemplate[index] == '{' && rawTemplate[index + 1] == '{')
            {
                var closeIdx = FindUnescapedDoubleClose(rawTemplate, index + 2);
                if (closeIdx < 0)
                {
                    var snippet = TruncateExpr(rawTemplate[index..]);
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: null,
                        expression: snippet,
                        suggestion: null,
                        $"{regionLabel}包含未闭合的字段占位符 '{snippet}'。"));
                    return false;
                }

                var rawExpr = rawTemplate.Substring(index, closeIdx + 2 - index);
                if (closeIdx + 2 < length && rawTemplate[closeIdx + 2] == '}')
                {
                    ReportUnbalancedVariable(rawExpr + "}", rawExpr);
                }
                var innerSpan = rawTemplate.Substring(index + 2, closeIdx - (index + 2));
                if (innerSpan.Contains('{') || innerSpan.Contains('}') || innerSpan.Contains('\n') || innerSpan.Contains('\r'))
                {
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: null,
                        expression: TruncateExpr(rawExpr),
                        suggestion: null,
                        $"{regionLabel}中的字段占位符 '{TruncateExpr(rawExpr)}' 语法不合法，请检查花括号是否成对闭合。"));
                    return false;
                }

                var fieldKey = innerSpan.Trim();
                if (fieldKey.Length == 0)
                {
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: null,
                        expression: rawExpr,
                        suggestion: null,
                        $"{regionLabel}包含空的字段占位符 '{rawExpr}'。"));
                    return false;
                }

                var fieldScope = FieldScope.Default;
                if (region == TemplateRegionKind.BodyText && allowGroupNumber &&
                    fieldKey.StartsWith("@root.", StringComparison.Ordinal))
                {
                    fieldScope = FieldScope.Root;
                    fieldKey = fieldKey["@root.".Length..];
                }
                else if (region == TemplateRegionKind.BodyText && allowGroupNumber &&
                         fieldKey.StartsWith("@parent.", StringComparison.Ordinal))
                {
                    fieldScope = FieldScope.Parent;
                    fieldKey = fieldKey["@parent.".Length..];
                }
                else if (fieldKey.StartsWith('@'))
                {
                    if (region == TemplateRegionKind.BodyText &&
                        allowGroupNumber &&
                        string.Equals(fieldKey, "@groupNumber", StringComparison.Ordinal))
                    {
                        FlushLiteral();
                        result.Add(new BandTemplateToken(BandTokenKind.GroupNumber, fieldKey));
                        index = closeIdx + 2;
                        continue;
                    }

                    var msg = region == TemplateRegionKind.HeaderFooterBand
                        ? $"{regionLabel}仅支持绑定报表根级标量字段，不能使用行或分组上下文变量 '{rawExpr}'。"
                        : $"{regionLabel}不能使用上下文变量 '{rawExpr}'。分组文本支持 @groupNumber、@root.字段、@parent.字段，明细表序号列使用 @rowNumber。";
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: fieldKey,
                        expression: rawExpr,
                        suggestion: null,
                        msg));
                    return false;
                }

                if (region == TemplateRegionKind.TableContinuationPrefix)
                {
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: fieldKey,
                        expression: rawExpr,
                        suggestion: RowKeyVar,
                        $"{regionLabel}仅支持 '{RowKeyVar}' 与 '{RowNumberVar}' 续行变量，不支持业务字段占位符 '{rawExpr}'。"));
                    return false;
                }

                if (!ValidFieldKeyRegex().IsMatch(fieldKey) ||
                    fieldKey.StartsWith('.') ||
                    fieldKey.EndsWith('.') ||
                    fieldKey.Contains("..", StringComparison.Ordinal))
                {
                    diagnostics?.Add(CreateDiagnostic(
                        DiagnosticSeverity.Error,
                        blockId,
                        columnId,
                        fieldKey: fieldKey,
                        expression: rawExpr,
                        suggestion: null,
                        $"{regionLabel}中的字段占位符 '{rawExpr}' 标识符格式不合法。"));
                    return false;
                }

                FlushLiteral();
                result.Add(new BandTemplateToken(BandTokenKind.Field, fieldKey, fieldScope));
                index = closeIdx + 2;
                continue;
            }

            // 3. 未配对的双右花括号
            if (index + 1 < length && rawTemplate[index] == '}' && rawTemplate[index + 1] == '}')
            {
                diagnostics?.Add(CreateDiagnostic(
                    DiagnosticSeverity.Error,
                    blockId,
                    columnId,
                    fieldKey: null,
                    expression: "}}",
                    suggestion: @"\{\}",
                    $"{regionLabel}包含未配对的闭合占位符 '}}}}'（如需输出字面右花括号请使用 '\\}}' 转义）。"));
                return false;
            }

            // 4. 单左花括号：系统变量或疑似系统变量诊断（排除 JSON、数学集合与中文括注）
            if (rawTemplate[index] == '{')
            {
                var closeSingle = FindSingleBraceClose(rawTemplate, index + 1);
                if (closeSingle < 0 && UnclosedSystemVariable(rawTemplate.AsSpan(index)) is { } correction)
                {
                    ReportUnbalancedVariable(correction[..^1], correction);
                }
                if (closeSingle > index + 1)
                {
                    var expr = rawTemplate.Substring(index, closeSingle + 1 - index);
                    var inner = rawTemplate.Substring(index + 1, closeSingle - (index + 1));

                    if (region == TemplateRegionKind.HeaderFooterBand)
                    {
                        if (string.Equals(expr, PageVar, StringComparison.Ordinal))
                        {
                            FlushLiteral();
                            result.Add(new BandTemplateToken(BandTokenKind.PageNumber, PageVar));
                            index = closeSingle + 1;
                            continue;
                        }

                        if (string.Equals(expr, TotalPagesVar, StringComparison.Ordinal))
                        {
                            FlushLiteral();
                            result.Add(new BandTemplateToken(BandTokenKind.TotalPages, TotalPagesVar));
                            index = closeSingle + 1;
                            continue;
                        }
                    }
                    else if (region == TemplateRegionKind.TableContinuationPrefix)
                    {
                        if (string.Equals(expr, RowKeyVar, StringComparison.Ordinal))
                        {
                            FlushLiteral();
                            result.Add(new BandTemplateToken(BandTokenKind.RowKey, RowKeyVar));
                            index = closeSingle + 1;
                            continue;
                        }

                        if (string.Equals(expr, RowNumberVar, StringComparison.Ordinal))
                        {
                            FlushLiteral();
                            result.Add(new BandTemplateToken(BandTokenKind.RowNumber, RowNumberVar));
                            index = closeSingle + 1;
                            continue;
                        }
                    }

                    if (SuspectedVariableIdentifierRegex().IsMatch(inner))
                    {
                        var severity = mode == BindingMode.Strict
                            ? DiagnosticSeverity.Error
                            : DiagnosticSeverity.Warning;
                        var (suggestion, message) = BuildUnknownVariableMessage(regionLabel, inner, expr, region, scopeChain);
                        diagnostics?.Add(CreateDiagnostic(
                            severity,
                            blockId,
                            columnId,
                            fieldKey: null,
                            expression: expr,
                            suggestion: suggestion,
                            message));

                        if (severity == DiagnosticSeverity.Error)
                        {
                            hasBlockingError = true;
                        }

                        // 兼容模式下按原样字面文本保留，避免破坏历史模板
                        literalBuffer.Append(expr);
                        index = closeSingle + 1;
                        continue;
                    }
                }
            }

            literalBuffer.Append(rawTemplate[index]);
            index++;
        }

        if (hasBlockingError)
        {
            return false;
        }

        FlushLiteral();
        return true;
    }

    private static bool TryReadJsonObject(string text, int start, out int length)
    {
        length = 0;
        var tail = text.AsSpan(start + 1).TrimStart();
        if (tail.IsEmpty || tail[0] is not ('"' or '}'))
        {
            return false;
        }

        var utf8 = Encoding.UTF8.GetBytes(text[start..]);
        var reader = new Utf8JsonReader(utf8);
        try
        {
            reader.Read();
            reader.Skip();
            length = Encoding.UTF8.GetCharCount(utf8.AsSpan(0, (int)reader.BytesConsumed));
            return true;
        }
        catch (JsonException)
        {
            // 非 JSON 的普通文字继续按模板语法处理。
            return false;
        }
    }

    private static string? UnclosedSystemVariable(ReadOnlySpan<char> text)
    {
        var end = 1;
        while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
        {
            end++;
        }
        if (end < text.Length && text[end] == '}')
        {
            return null;
        }
        return text[1..end] switch
        {
            "page" => PageVar,
            "totalPages" => TotalPagesVar,
            "rowKey" => RowKeyVar,
            "rowNumber" => RowNumberVar,
            _ => null
        };
    }

    private static int FindUnescapedDoubleClose(string text, int startIndex)
    {
        for (var i = startIndex; i + 1 < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == '}' && text[i + 1] == '}')
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindSingleBraceClose(string text, int startIndex)
    {
        for (var i = startIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is '{' or '\r' or '\n')
            {
                return -1;
            }

            if (ch == '\\')
            {
                return -1;
            }

            if (ch == '}')
            {
                // 若紧跟第二个 '}'（例如 "{foo}}"），交由后续未配对 '}}' 检查报错
                if (i + 1 < text.Length && text[i + 1] == '}')
                {
                    return -1;
                }

                return i;
            }
        }

        return -1;
    }

    private static (string? Suggestion, string Message) BuildUnknownVariableMessage(
        string regionLabel,
        string identifier,
        string rawExpr,
        TemplateRegionKind region,
        IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain)
    {
        if (region == TemplateRegionKind.HeaderFooterBand)
        {
            var bandSuggestion = SuggestBandVariable(identifier);
            if (bandSuggestion is not null)
            {
                return (bandSuggestion, $"{regionLabel}：未知系统变量 {rawExpr}，您是否想使用 {bandSuggestion}？（如需输出普通花括号请使用 \\{{{identifier}\\}} 转义）");
            }

            if (ExistsInCatalogScopes(scopeChain, identifier))
            {
                var fieldExpr = $"{{{{{identifier}}}}}";
                return (fieldExpr, $"{regionLabel}：未知系统变量 {rawExpr}，绑定业务字段请使用双花括号 {fieldExpr}（如需输出普通花括号请使用 \\{{{identifier}\\}} 转义）。");
            }

            return (null, $"{regionLabel}：未知系统变量 {rawExpr}（页眉页脚仅支持 {PageVar}、{TotalPagesVar} 及双花括号业务字段；如需输出普通花括号请使用 \\{{{identifier}\\}} 转义）。");
        }

        if (region == TemplateRegionKind.TableContinuationPrefix)
        {
            var rowSuggestion = SuggestContinuationVariable(identifier);
            if (rowSuggestion is not null)
            {
                return (rowSuggestion, $"{regionLabel}：未知续行变量 {rawExpr}，您是否想使用 {rowSuggestion}？");
            }

            return (null, $"{regionLabel}：未知续行变量 {rawExpr}（仅支持 {RowKeyVar} 与 {RowNumberVar}）。");
        }

        // 正文区块（Title / Paragraph / Group / SignatureHeader / ImageCaption）
        if (string.Equals(identifier, "page", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(identifier, "totalPages", StringComparison.OrdinalIgnoreCase) ||
            SuggestBandVariable(identifier) is not null)
        {
            return (null, $"{regionLabel}：系统页码变量 {rawExpr} 仅允许在页眉或页脚中使用，正文区域不支持页码变量（如需输出普通花括号请使用 \\{{{identifier}\\}} 转义）。");
        }

        if (ExistsInCatalogScopes(scopeChain, identifier))
        {
            var fieldExpr = $"{{{{{identifier}}}}}";
            return (fieldExpr, $"{regionLabel}：未知单花括号变量 {rawExpr}，您是否想绑定业务字段 {fieldExpr}？（如需输出普通花括号请使用 \\{{{identifier}\\}} 转义）");
        }

        return (null, $"{regionLabel}：未知变量 {rawExpr}（绑定业务字段请使用双花括号 {{{{fieldKey}}}}，输出普通花括号请使用 \\{{{identifier}\\}} 转义）。");
    }

    private static string? SuggestBandVariable(string identifier)
    {
        var lower = identifier.ToLowerInvariant();
        if (lower is "totalpage" or "totalpages" or "total_pages" or "total_page" or "pages" or "pagecount" or "totalcount" ||
            LevenshteinDistance(lower, "totalpages") <= 2)
        {
            return TotalPagesVar;
        }

        if (lower is "page" or "pageno" or "pagenum" or "pagenumber" or "currentpage" or "pageindex" ||
            LevenshteinDistance(lower, "page") <= 1)
        {
            return PageVar;
        }

        return null;
    }

    private static string? SuggestContinuationVariable(string identifier)
    {
        var lower = identifier.ToLowerInvariant();
        if (lower is "rowkey" or "rowkeys" or "key" || LevenshteinDistance(lower, "rowkey") <= 2)
        {
            return RowKeyVar;
        }

        if (lower is "rownumber" or "rowno" or "rownum" or "rowindex" || LevenshteinDistance(lower, "rownumber") <= 2)
        {
            return RowNumberVar;
        }

        return null;
    }

    private static bool ExistsInCatalogScopes(IReadOnlyList<Dictionary<string, FieldDescriptor>>? scopeChain, string fieldKey)
    {
        if (scopeChain is null)
        {
            return false;
        }

        foreach (var scope in scopeChain)
        {
            if (scope.ContainsKey(fieldKey))
            {
                return true;
            }
        }

        return false;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        if (a == b)
        {
            return 0;
        }

        if (a.Length == 0)
        {
            return b.Length;
        }

        if (b.Length == 0)
        {
            return a.Length;
        }

        Span<int> prev = stackalloc int[b.Length + 1];
        Span<int> curr = stackalloc int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }

            curr.CopyTo(prev);
        }

        return prev[b.Length];
    }

    private static string TruncateExpr(string expr) =>
        expr.Length <= 32 ? expr : $"{expr[..32]}...";

    private static RenderDiagnostic CreateDiagnostic(
        DiagnosticSeverity severity,
        string blockId,
        string? columnId,
        string? fieldKey,
        string? expression,
        string? suggestion,
        string message) => new()
    {
        Severity = severity,
        Code = DiagnosticCode.INVALID_SCHEMA,
        Stage = RenderStage.Schema,
        BlockId = blockId,
        ColumnId = columnId,
        FieldKey = fieldKey,
        Expression = expression,
        Suggestion = suggestion,
        Message = message
    };
}
