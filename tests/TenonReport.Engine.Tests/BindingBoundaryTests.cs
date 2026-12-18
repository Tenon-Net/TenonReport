using System.Text.Json;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;

namespace TenonReport.Engine.Tests;

public sealed class BindingBoundaryTests : IDisposable
{
    private readonly ReportFontRegistry _fonts = new();
    private readonly ReportRenderer _renderer;

    public BindingBoundaryTests()
    {
        _fonts.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        _renderer = new ReportRenderer(_fonts);
    }

    public void Dispose() => _fonts.Dispose();

    private static readonly FieldDescriptor Key = new()
    {
        FieldKey = "key", Label = "编号", DataType = FieldDataType.String, Required = true
    };

    private static FieldDescriptor Rows(params FieldDescriptor[] children) =>
        new() { FieldKey = "rows", Label = "明细", DataType = FieldDataType.Collection, Children = children };

    private static readonly DataCatalog Catalog = new() { CatalogKey = "demo", Fields = [Key, Rows(Key)] };

    private static readonly TableBlock Table = new()
    {
        BlockId = "table", Label = "记录", DatasetKey = "rows", RowKeyField = "key",
        Columns = [new TableColumn { ColumnId = "no", FieldKey = "@rowNumber", HeaderText = "序号" }]
    };

    private static readonly GroupBlock Group = new()
    {
        BlockId = "group", Label = "分区", DatasetKey = "rows", GroupKeyField = "key", HeaderTemplate = "分区 {{@groupNumber}}"
    };

    private static ReportTemplate Template(ReportBlock block) =>
        new() { TemplateKey = "test", Name = "测试", Blocks = [block] };

    private RenderResult Render(ReportTemplate template, object data, DataCatalog? catalog = null, BindingMode mode = BindingMode.Strict) =>
        _renderer.Render(new RenderRequest
        {
            Template = template, Data = JsonSerializer.SerializeToElement(data), Catalog = catalog, Binding = new() { Mode = mode }
        });

    private static string Text(RenderResult result)
    {
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Select(d => d.Message)));
        using var pdf = PdfDocument.Open(result.PdfBytes!);
        return string.Concat(pdf.GetPages().Select(p => p.Text));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HiddenRecordKeyUsesTheLocalFieldContract(bool grouped)
    {
        var template = Template(grouped ? Group : Table);
        foreach (var mode in new[] { BindingMode.Compatible, BindingMode.Strict })
        {
            foreach (var (row, code) in new (object, DiagnosticCode)[]
            {
                (new { }, DiagnosticCode.MISSING_REQUIRED_FIELD),
                (new { key = (string?)null }, DiagnosticCode.MISSING_REQUIRED_FIELD),
                (new { key = " \u3000\t" }, DiagnosticCode.MISSING_REQUIRED_FIELD),
                (new { key = true }, DiagnosticCode.FIELD_TYPE_MISMATCH)
            })
            {
                var result = Render(template, new { key = "ROOT", rows = new[] { row } }, Catalog, mode);
                Assert.False(result.Success);
                Assert.Null(result.PdfBytes);
                var error = Assert.Single(result.Diagnostics);
                Assert.Equal(code, error.Code);
                Assert.Equal("key", error.FieldKey);
                Assert.Equal("1", error.RecordKey);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StrictRecordKeyIsLocalEvenWithoutCatalog(bool grouped)
    {
        var template = Template(grouped ? Group : Table);
        var data = new { key = "ROOT", rows = new[] { new { note = "detail" } } };
        var result = Render(template, data);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCode.UNDEFINED_FIELD && d.FieldKey == "key");
        Assert.Null(result.PdfBytes);
        Assert.True(Render(template, data, mode: BindingMode.Compatible).Success);
        Assert.True(Render(Template(grouped ? Group with { GroupKeyField = null } : Table with { RowKeyField = null }), data).Success);
        Assert.True(Render(template, new { rows = new[] { new { key = 0 } } }).Success);
    }

    [Fact]
    public void TableKeyIsValidatedEvenForAnEmptyDataset()
    {
        var diagnostics = ReportRenderer.ValidateTemplate(Template(Table with { RowKeyField = "missing" }), Catalog);
        Assert.Contains(diagnostics, d => d.Stage == RenderStage.Schema && d.FieldKey == "missing");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitOptionalKeyCanFallBackOnlyInCompatibleMode(bool grouped)
    {
        var catalog = Catalog with { Fields = [Rows(Key with { Required = false })] };
        var template = Template(grouped ? Group : Table);
        var data = new { rows = new[] { new { key = " \u3000" } } };
        var strict = Render(template, data, catalog);
        Assert.Null(strict.PdfBytes);
        Assert.Contains(strict.Diagnostics, d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
            d.FieldKey == "key" && d.RecordKey == "1");

        var compatible = Render(template, data, catalog, BindingMode.Compatible);
        Assert.True(compatible.Success);
        Assert.Contains("1", Text(compatible));
    }

    [Fact]
    public void LongRowKeepsTheHiddenKeyOnEveryContinuationPage()
    {
        var template = Template(Table with
        {
            Columns = [new TableColumn
            {
                ColumnId = "description", FieldKey = "note", HeaderText = "说明",
                AllowRowSplit = true, ContinuationPrefixTemplate = "续行键 {rowKey}"
            }]
        });
        var note = string.Join("\n", Enumerable.Range(1, 136).Select(i => $"N{i:D3}X"));
        var result = Render(template, new { rows = new[] { new { key = "RK-042", note } } });
        Assert.True(result.Success);
        using var pdf = PdfDocument.Open(result.PdfBytes!);
        Assert.True(pdf.NumberOfPages > 1);
        Assert.All(pdf.GetPages().Skip(1), page => Assert.Contains("RK-042", page.Text));
        var text = string.Concat(pdf.GetPages().Select(page => page.Text));
        var markers = System.Text.RegularExpressions.Regex.Matches(text, @"N\d{3}X");
        Assert.Equal(Enumerable.Range(1, 136).Select(i => $"N{i:D3}X"), markers.Select(m => m.Value));
    }

    [Fact]
    public void StrictGroupDoesNotBorrowMissingFieldFromParent()
    {
        var template = Template(Group with { GroupKeyField = null, HeaderTemplate = "{{key}}" });
        var data = new { key = "ROOT", rows = new[] { new { note = "detail" } } };
        var result = Render(template, data);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCode.UNDEFINED_FIELD && d.FieldKey == "key");
        Assert.Null(result.PdfBytes);
        Assert.Contains("ROOT", Text(Render(template, data, mode: BindingMode.Compatible)));
    }

    [Fact]
    public void ExplicitGroupScopesResolveOnlyTheNamedLevel()
    {
        var inner = Group with { BlockId = "nested", HeaderTemplate = "{{@root.key}}/{{@parent.key}}/{{key}}" };
        var template = Template(Group with { Children = [inner] });
        var data = new { key = "ROOT", rows = new[] { new { key = "PARENT", rows = new[] { new { key = "LOCAL" } } } } };
        var catalog = Catalog with { Fields = [Key, Rows(Key, Rows(Key))] };
        Assert.Contains("ROOT/PARENT/LOCAL", Text(Render(template, data)));
        Assert.Contains("ROOT/PARENT/LOCAL", Text(Render(template, data, catalog)));
        var missing = new { key = "ROOT", rows = new[] { new { rows = new[] { new { key = "LOCAL" } } } } };
        Assert.False(Render(Template(Group with { GroupKeyField = null, Children = [inner] }), missing).Success);
    }

    [Theory]
    [InlineData("P {page} / {totalPages", "{totalPages}")]
    [InlineData("版次 {{key}}}", "{{key}}")]
    public void MalformedBracesAreDiagnosedInTheFooter(string expression, string correction)
    {
        var template = Template(new ParagraphBlock { BlockId = "text", Label = "正文", TextTemplate = "正文" }) with
        {
            Footer = new() { CenterText = expression }
        };
        var data = new { key = "V2" };
        var diag = Assert.Single(ReportRenderer.ValidateTemplate(template, null, BindingMode.Strict));
        Assert.Equal("page-footer", diag.BlockId);
        Assert.Equal("center", diag.ColumnId);
        Assert.Equal(correction, diag.Suggestion);
        Assert.Null(Render(template, data).PdfBytes);
        var compatible = Render(template, data, mode: BindingMode.Compatible);
        Assert.True(compatible.Success);
        Assert.Contains(compatible.Diagnostics, d => d.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void NestedJsonAndEscapedBracesSurviveNextToRealBindings()
    {
        const string json = """{"a":{"text":"{page}","b":1}}""";
        var template = Template(new ParagraphBlock
        {
            BlockId = "text", Label = "正文", TextTemplate = json + @" / \{page\} / {{key}}"
        });
        foreach (var mode in new[] { BindingMode.Strict, BindingMode.Compatible })
        {
            var result = Render(template, new { key = "END" }, mode: mode);
            Assert.Empty(result.Diagnostics);
            var text = Text(result);
            Assert.Contains(json, text);
            Assert.Contains("END", text);
        }
    }
}
