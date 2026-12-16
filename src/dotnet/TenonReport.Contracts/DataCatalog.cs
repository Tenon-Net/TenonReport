namespace TenonReport.Contracts;

public sealed record DataCatalog
{
    public required string CatalogKey { get; init; }
    public string Version { get; init; } = "1.0";
    public IReadOnlyList<FieldDescriptor> Fields { get; init; } = [];
}

public sealed record FieldDescriptor
{
    public required string FieldKey { get; init; }
    public required string Label { get; init; }
    public required FieldDataType DataType { get; init; }
    public bool Required { get; init; }
    public bool Nullable { get; init; } = true;
    public string? Unit { get; init; }
    public int? Decimals { get; init; }
    public string? SampleValue { get; init; }
    public IReadOnlyList<FieldDescriptor>? Children { get; init; }
}
