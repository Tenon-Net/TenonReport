using System.Text.Json;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using Xunit;

namespace TenonReport.Engine.Tests;

public sealed class CatalogValidationTests
{
    internal static DataCatalog CreateCatalog(string quantityLabel = "数量") => new()
    {
        CatalogKey = "test-catalog",
        Fields =
        [
            new FieldDescriptor { FieldKey = "orderNo", Label = "单号", DataType = FieldDataType.String, Required = true },
            new FieldDescriptor { FieldKey = "orderDate", Label = "日期", DataType = FieldDataType.Date, Required = true },
            new FieldDescriptor { FieldKey = "vendorName", Label = "供应商", DataType = FieldDataType.String, Required = true },
            new FieldDescriptor { FieldKey = "totalAmount", Label = "合计", DataType = FieldDataType.Number },
            new FieldDescriptor { FieldKey = "buyer", Label = "经办", DataType = FieldDataType.String },
            new FieldDescriptor { FieldKey = "reviewer", Label = "复核", DataType = FieldDataType.String },
            new FieldDescriptor { FieldKey = "approver", Label = "审批", DataType = FieldDataType.String },
            new FieldDescriptor { FieldKey = "signDate", Label = "签字日期", DataType = FieldDataType.Date },
            new FieldDescriptor
            {
                FieldKey = "items",
                Label = "明细",
                DataType = FieldDataType.Collection,
                Children =
                [
                    new FieldDescriptor { FieldKey = "itemCode", Label = "编码", DataType = FieldDataType.String },
                    new FieldDescriptor { FieldKey = "itemName", Label = "品名", DataType = FieldDataType.String },
                    new FieldDescriptor { FieldKey = "quantity", Label = quantityLabel, DataType = FieldDataType.Number },
                    new FieldDescriptor { FieldKey = "unitPrice", Label = "单价", DataType = FieldDataType.Number },
                    new FieldDescriptor { FieldKey = "lineAmount", Label = "金额", DataType = FieldDataType.Number }
                ]
            }
        ]
    };

    private static ReportRenderer CreateRenderer(ReportFontRegistry registry)
    {
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        return new ReportRenderer(registry);
    }

    [Fact]
    public void RenamingCatalogLabels_DoesNotAffectBindings()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var template = Stage0SpikeTests.CreatePurchaseOrderTemplate();
        var data = Stage0SpikeTests.CreatePurchaseOrderData(5);

        var original = renderer.Render(new RenderRequest { Template = template, Data = data, Catalog = CreateCatalog("数量") });
        var renamed = renderer.Render(new RenderRequest { Template = template, Data = data, Catalog = CreateCatalog("实收采购数量") });

        Assert.True(original.Success, string.Join("; ", original.Diagnostics.Select(d => d.Message)));
        Assert.True(renamed.Success, string.Join("; ", renamed.Diagnostics.Select(d => d.Message)));
        Assert.Equal(original.PageCount, renamed.PageCount);
        Assert.Equal(original.PdfSha256, renamed.PdfSha256);
    }

    [Fact]
    public void ColumnBoundToFieldMissingFromCatalog_FailsWithPreciseLocation()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var template = Stage0SpikeTests.CreatePurchaseOrderTemplate();
        var table = (TableBlock)template.Blocks.Single(b => b is TableBlock);
        var rebound = table with
        {
            Columns = table.Columns
                .Select(c => c.ColumnId == "col-qty" ? c with { FieldKey = "legacyQty" } : c)
                .ToList()
        };
        template = template with { Blocks = template.Blocks.Select(b => b.BlockId == table.BlockId ? rebound : b).ToList() };

        var result = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = Stage0SpikeTests.CreatePurchaseOrderData(5),
            Catalog = CreateCatalog()
        });

        Assert.False(result.Success);
        Assert.Null(result.PdfBytes);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCode.MISSING_REQUIRED_FIELD, error.Code);
        Assert.Equal(RenderStage.Schema, error.Stage);
        Assert.Equal("blk-detail-table", error.BlockId);
        Assert.Equal("col-qty", error.ColumnId);
        Assert.Equal("legacyQty", error.FieldKey);
    }

    [Fact]
    public void DuplicateColumnIds_AreRejectedAsInvalidSchema()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var template = Stage0SpikeTests.CreatePurchaseOrderTemplate();
        var table = (TableBlock)template.Blocks.Single(b => b is TableBlock);
        var duplicated = table with
        {
            Columns = table.Columns
                .Select(c => c.ColumnId == "col-amount" ? c with { ColumnId = "col-qty" } : c)
                .ToList(),
            SummaryCells = []
        };
        template = template with { Blocks = template.Blocks.Select(b => b.BlockId == table.BlockId ? duplicated : b).ToList() };

        var result = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = Stage0SpikeTests.CreatePurchaseOrderData(5),
            Catalog = CreateCatalog()
        });

        Assert.False(result.Success);
        Assert.Null(result.PdfBytes);
        var error = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Equal("col-qty", error.ColumnId);
    }

    [Fact]
    public void CollectionFieldBoundToScalarControl_IsTypeMismatch()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var template = Stage0SpikeTests.CreatePurchaseOrderTemplate();
        var grid = (FieldGridBlock)template.Blocks.Single(b => b is FieldGridBlock);
        var broken = grid with
        {
            Items = [.. grid.Items, new FieldGridItem { ItemId = "fg-bad", Label = "明细", FieldKey = "items" }]
        };
        template = template with { Blocks = template.Blocks.Select(b => b.BlockId == grid.BlockId ? broken : b).ToList() };

        var result = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = Stage0SpikeTests.CreatePurchaseOrderData(5),
            Catalog = CreateCatalog()
        });

        Assert.False(result.Success);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCode.FIELD_TYPE_MISMATCH, error.Code);
        Assert.Equal("fg-bad", error.ColumnId);
        Assert.Equal("items", error.FieldKey);
    }
}
