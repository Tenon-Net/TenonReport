namespace TenonReport.Contracts;

/// <summary>宿主提供的字段目录定义，用于模板设计、绑定校验与类型兼容检查。</summary>
public sealed record DataCatalog
{
    /// <summary>字段目录稳定标识。</summary>
    public required string CatalogKey { get; init; }
    /// <summary>字段目录版本号，默认 <c>"1.0"</c>。</summary>
    public string Version { get; init; } = "1.0";
    /// <summary>根级字段描述符集合。</summary>
    public IReadOnlyList<FieldDescriptor> Fields { get; init; } = [];
}

/// <summary>字段目录中的单个字段或集合定义。</summary>
public sealed record FieldDescriptor
{
    /// <summary>稳定字段标识，模板绑定仅依赖此键，不依赖显示名。</summary>
    public required string FieldKey { get; init; }
    /// <summary>面向模板作者展示的字段中文名称。</summary>
    public required string Label { get; init; }
    /// <summary>字段运行时数据类型。</summary>
    public required FieldDataType DataType { get; init; }
    /// <summary>是否为必填字段；目录声明必填时模板不可将其降级为可选。</summary>
    public bool Required { get; init; }
    /// <summary>严格模式下是否允许显式 <c>null</c> 值，默认允许。</summary>
    public bool Nullable { get; init; } = true;
    /// <summary>可选度量单位文本（如元、kg）。</summary>
    public string? Unit { get; init; }
    /// <summary>数值字段默认显示小数位数。</summary>
    public int? Decimals { get; init; }
    /// <summary>设计器中展示的示例值。</summary>
    public string? SampleValue { get; init; }
    /// <summary>当 <see cref="DataType"/> 为 <see cref="FieldDataType.Collection"/> 时的子字段描述符集合。</summary>
    public IReadOnlyList<FieldDescriptor>? Children { get; init; }
}
