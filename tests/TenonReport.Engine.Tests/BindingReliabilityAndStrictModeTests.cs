using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;

namespace TenonReport.Engine.Tests;

/// <summary>
/// 针对独立代码审查发现的 P1-01（必填纯空白放行）、P1-02（运行时数据类型失真）、
/// P2-01（无目录严格绑定与 Nullable 语义）、P2-02（未知系统变量、字面转义与语法诊断）的回归测试集。
/// </summary>
public sealed partial class BindingReliabilityAndStrictModeTests
{
    private static ReportRenderer CreateRenderer(ReportFontRegistry registry)
    {
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        return new ReportRenderer(registry);
    }

    private static string NormalizeText(string text) =>
        WhitespaceRegex().Replace(text, string.Empty);

    private static string ExtractAllNormalized(byte[] pdfBytes)
    {
        using var pdf = PdfDocument.Open(pdfBytes);
        return string.Concat(Enumerable.Range(1, pdf.NumberOfPages).Select(p => NormalizeText(pdf.GetPage(p).Text)));
    }

    // =========================================================================
    // A. P1-01：空白与必填字段校验
    // =========================================================================

    public static TheoryData<string, string?> BlankRequiredInputs => new()
    {
        { "null", null },
        { "empty", "" },
        { "single-space", " " },
        { "multi-spaces", "   " },
        { "ideographic-space", "\u3000\u3000" },
        { "tab", "\t" },
        { "newline", "\r\n" },
        { "mixed-whitespace", " \t\u3000\r\n " }
    };

    [Theory]
    [MemberData(nameof(BlankRequiredInputs))]
    public void P1_01_RequiredTextFields_RejectAllBlankAndWhitespaceInputs_AcrossHeaderBodyGridTableGroupAndSignature(
        string caseName,
        string? blankValue)
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "p1-01-catalog",
            Fields =
            [
                new FieldDescriptor { FieldKey = "documentNo", Label = "文件编号", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "titleVar", Label = "标题字段", DataType = FieldDataType.String, Required = true },
                // 验证模板级 Required=false 不能绕过目录级 Required=true
                new FieldDescriptor { FieldKey = "catalogReqGrid", Label = "目录必填主表项", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "summaryNote", Label = "汇总说明", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "chiefSigner", Label = "主签人", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor
                {
                    FieldKey = "groups",
                    Label = "章节组",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "groupTitle", Label = "组标题", DataType = FieldDataType.String, Required = true }
                    ]
                },
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "明细项",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "itemCode", Label = "编码", DataType = FieldDataType.String, Required = true }
                    ]
                },
                new FieldDescriptor
                {
                    FieldKey = "signEntries",
                    Label = "会签记录",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "name", Label = "签署人", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "date", Label = "日期", DataType = FieldDataType.String, Required = false }
                    ]
                }
            ]
        };

        var template = new ReportTemplate
        {
            TemplateKey = "p1-01-all-controls",
            Name = $"必填空白拦截-{caseName}",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand { RightText = "文件编号：{{documentNo}}" },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-title", Label = "标题", TextTemplate = "单据：{{titleVar}}" },
                new FieldGridBlock
                {
                    BlockId = "blk-grid",
                    Label = "主表网格",
                    Items = [new FieldGridItem { ItemId = "fg-cat-req", Label = "目录必填", FieldKey = "catalogReqGrid", Required = false }]
                },
                new GroupBlock
                {
                    BlockId = "blk-group",
                    Label = "分组",
                    DatasetKey = "groups",
                    HeaderTemplate = "组：{{groupTitle}}",
                    Children = [new ParagraphBlock { BlockId = "blk-gp", Label = "组文", TextTemplate = "内容" }]
                },
                new TableBlock
                {
                    BlockId = "blk-table",
                    Label = "明细表",
                    DatasetKey = "items",
                    Columns = [new TableColumn { ColumnId = "col-code", HeaderText = "编码", FieldKey = "itemCode", Required = false }],
                    SummaryCells = [new TableSummaryCell { ColumnId = "col-code", Label = "说明：", FieldKey = "summaryNote" }]
                },
                new SignatureGridBlock
                {
                    BlockId = "blk-sig",
                    Label = "签字区",
                    Slots =
                    [
                        new SignatureSlot { SlotId = "slot-single", RoleTitle = "主签", NameFieldKey = "chiefSigner" },
                        new SignatureSlot { SlotId = "slot-multi", RoleTitle = "会签", EntriesFieldKey = "signEntries", EntryNameField = "name", EntryDateField = "date" }
                    ]
                }
            ]
        };

        var payload = JsonSerializer.SerializeToElement(new
        {
            documentNo = blankValue,
            titleVar = blankValue,
            catalogReqGrid = blankValue,
            summaryNote = blankValue,
            chiefSigner = blankValue,
            groups = new[] { new { groupTitle = blankValue } },
            items = new[] { new { itemCode = blankValue } },
            signEntries = new[] { new { name = blankValue, date = "2026-12-17" } }
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = payload, Catalog = catalog });
        Assert.False(result.Success, $"用例 '{caseName}' 应当被阻断，不应生成 PDF。");
        Assert.Null(result.PdfBytes);

        var expectedTargets = new (string BlockId, string? ColumnId, string FieldKey)[]
        {
            ("page-header", "right", "documentNo"),
            ("blk-title", null, "titleVar"),
            ("blk-grid", "fg-cat-req", "catalogReqGrid"),
            ("blk-group", null, "groupTitle"),
            ("blk-table", "col-code", "itemCode"),
            ("blk-table", "col-code", "summaryNote"),
            ("blk-sig", "slot-single", "chiefSigner"),
            ("blk-sig", "slot-multi", "name")
        };

        foreach (var (blockId, colId, fieldKey) in expectedTargets)
        {
            Assert.Contains(result.Diagnostics, d =>
                d.Severity == DiagnosticSeverity.Error &&
                d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
                d.Stage == RenderStage.Binding &&
                d.BlockId == blockId &&
                (colId is null || d.ColumnId == colId) &&
                d.FieldKey == fieldKey &&
                !string.IsNullOrWhiteSpace(d.Message));
        }
    }

    [Fact]
    public void P1_01_Zero_BooleanFalse_OptionalBlanks_AndMeaningfulLeadingIndentation_ArePreserved()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "p1-01-valid-edge",
            Fields =
            [
                new FieldDescriptor { FieldKey = "zeroAmount", Label = "金额", DataType = FieldDataType.Number, Required = true, Decimals = 2 },
                new FieldDescriptor { FieldKey = "isUrgent", Label = "是否加急", DataType = FieldDataType.Boolean, Required = true },
                new FieldDescriptor { FieldKey = "indentedText", Label = "缩进正文", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "unindentedText", Label = "无缩进对照", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "optionalNote", Label = "可选备注", DataType = FieldDataType.String, Required = false }
            ]
        };

        var template = new ReportTemplate
        {
            TemplateKey = "p1-01-preserve",
            Name = "有效零值与缩进保留",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new FieldGridBlock
                {
                    BlockId = "blk-g",
                    Label = "主表",
                    Items =
                    [
                        new FieldGridItem { ItemId = "fg-amt", Label = "金额", FieldKey = "zeroAmount", Required = true, Format = new FieldFormatOptions { Decimals = 2 } },
                        new FieldGridItem { ItemId = "fg-bool", Label = "加急", FieldKey = "isUrgent", Required = true },
                        new FieldGridItem { ItemId = "fg-opt", Label = "备注", FieldKey = "optionalNote", Required = false }
                    ]
                },
                new ParagraphBlock { BlockId = "blk-p-indent", Label = "缩进段", TextTemplate = "{{indentedText}}" },
                new ParagraphBlock { BlockId = "blk-p-plain", Label = "对照段", TextTemplate = "{{unindentedText}}" }
            ]
        };

        var data = JsonSerializer.SerializeToElement(new
        {
            zeroAmount = 0,
            isUrgent = false,
            indentedText = "    缩进首字锚点",
            unindentedText = "无缩进首字锚点",
            optionalNote = "   "
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data, Catalog = catalog });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.PdfBytes);
        File.WriteAllBytes(Path.Combine(ResolveAcceptanceSampleDirectory(), "binding-zero-false-indent.pdf"), result.PdfBytes!);

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        var page = pdf.GetPage(1);
        var normalized = NormalizeText(page.Text);
        Assert.Contains("金额：0.00", normalized);
        Assert.Contains("加急：否", normalized);

        // 验证前导 4 个空格未被 Trim：'缩' 的 X 坐标必须显著大于对照行首字 '无' 的 X 坐标
        var indentedFirstChar = page.Letters.First(l => l.Value == "缩");
        var plainFirstChar = page.Letters.First(l => l.Value == "无");
        Assert.True(
            indentedFirstChar.BoundingBox.Left > plainFirstChar.BoundingBox.Left + 6.0,
            $"有意义的前导空格被意外丢失：'缩' Left={indentedFirstChar.BoundingBox.Left:F2}, '无' Left={plainFirstChar.BoundingBox.Left:F2}");
    }

    // =========================================================================
    // B. P1-02：运行时数据类型一致性校验
    // =========================================================================

    [Fact]
    public void P1_02_StringField_RejectsBooleanNumberObjectAndArray_NeverConvertsTrueToChineseYes()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "p1-02-string",
            Fields =
            [
                new FieldDescriptor { FieldKey = "documentNo", Label = "文件编号", DataType = FieldDataType.String, Required = true }
            ]
        };

        var template = new ReportTemplate
        {
            TemplateKey = "p1-02-str-tpl",
            Name = "字符串类型校验",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand { RightText = "文件编号：{{documentNo}}" },
            Blocks = [new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "正文" }]
        };

        var invalidPayloads = new (string ExpectedActualKind, JsonElement Data)[]
        {
            ("Boolean", JsonSerializer.SerializeToElement(new { documentNo = true })),
            ("Boolean", JsonSerializer.SerializeToElement(new { documentNo = false })),
            ("Number", JsonSerializer.SerializeToElement(new { documentNo = 2026001 })),
            ("Object", JsonSerializer.SerializeToElement(new { documentNo = new { id = "DOC-1" } })),
            ("Array", JsonSerializer.SerializeToElement(new { documentNo = new[] { "DOC-1" } }))
        };

        foreach (var (expectedActual, payload) in invalidPayloads)
        {
            var res = renderer.Render(new RenderRequest { Template = template, Data = payload, Catalog = catalog });
            Assert.False(res.Success);
            Assert.Null(res.PdfBytes);
            var diag = Assert.Single(res.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH);
            Assert.Equal("page-header", diag.BlockId);
            Assert.Equal("right", diag.ColumnId);
            Assert.Equal("documentNo", diag.FieldKey);
            Assert.Contains("页眉右侧", diag.Message);
            Assert.Contains("文件编号（documentNo）", diag.Message);
            Assert.Contains("String", diag.Message);
            Assert.Contains(expectedActual, diag.Message);
        }
    }

    [Fact]
    public void P1_02_NumberBooleanDateAndCollectionFields_EnforceTypeMatrix_AndScopeIsolation()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "p1-02-matrix",
            Fields =
            [
                // 根级 code 为 Number，分组内 code 为 String，用于验证同名字段作用域隔离
                new FieldDescriptor { FieldKey = "code", Label = "根级数字码", DataType = FieldDataType.Number, Required = true },
                new FieldDescriptor { FieldKey = "auditDate", Label = "审核日期", DataType = FieldDataType.Date, Required = true },
                new FieldDescriptor { FieldKey = "passed", Label = "是否通过", DataType = FieldDataType.Boolean, Required = true },
                new FieldDescriptor
                {
                    FieldKey = "zones",
                    Label = "分区集合",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "code", Label = "分区编码", DataType = FieldDataType.String, Required = true }
                    ]
                },
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "商品明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "quantity", Label = "数量", DataType = FieldDataType.Number, Required = true, Decimals = 2 }
                    ]
                }
            ]
        };

        var template = new ReportTemplate
        {
            TemplateKey = "p1-02-matrix-tpl",
            Name = "类型兼容矩阵模板",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new FieldGridBlock
                {
                    BlockId = "blk-meta",
                    Label = "主信息",
                    Items =
                    [
                        new FieldGridItem { ItemId = "fg-code", Label = "数字码", FieldKey = "code", Required = true },
                        new FieldGridItem { ItemId = "fg-date", Label = "审核日期", FieldKey = "auditDate", Required = true },
                        new FieldGridItem { ItemId = "fg-pass", Label = "是否通过", FieldKey = "passed", Required = true }
                    ]
                },
                new GroupBlock
                {
                    BlockId = "blk-zones",
                    Label = "分区",
                    DatasetKey = "zones",
                    HeaderTemplate = "分区：{{code}}",
                    Children = [new ParagraphBlock { BlockId = "blk-zp", Label = "说明", TextTemplate = "子编码={{code}}" }]
                },
                new TableBlock
                {
                    BlockId = "blk-items",
                    Label = "商品明细",
                    DatasetKey = "items",
                    Columns =
                    [
                        new TableColumn
                        {
                            ColumnId = "col-qty",
                            HeaderText = "数量",
                            FieldKey = "quantity",
                            Required = true,
                            Format = new FieldFormatOptions { Decimals = 2 }
                        }
                    ]
                }
            ]
        };

        // 1. 合法边界正例：Number 支持高精度 decimal 与合法十进制字符串，Date 支持闰年与 ISO8601 时区，同名字段按各自作用域校验
        var validData = JsonSerializer.SerializeToElement(new
        {
            code = 108,
            auditDate = "2024-02-29",
            passed = false,
            zones = new[] { new { code = "ZONE-A" } },
            items = new object[]
            {
                new { quantity = 123456789012.34m },
                new { quantity = "-42.50" },
                new { quantity = 0 }
            }
        });
        var ok = renderer.Render(new RenderRequest { Template = template, Data = validData, Catalog = catalog });
        Assert.True(ok.Success, string.Join("; ", ok.Diagnostics.Select(d => d.Message)));
        var okText = ExtractAllNormalized(ok.PdfBytes!);
        Assert.Contains("123456789012.34", okText);
        Assert.Contains("-42.50", okText);
        Assert.Contains("ZONE-A", okText);
        Assert.Contains("是否通过：否", okText);

        // 2. Number 第 5 条收到 Object，或收到含千分位逗号/区域格式 "1,23"（严禁误解析成 123！）
        var badRowObjectData = JsonSerializer.SerializeToElement(new
        {
            code = 1,
            auditDate = "2026-12-17",
            passed = true,
            zones = Array.Empty<object>(),
            items = new object[]
            {
                new { quantity = 1 },
                new { quantity = 2 },
                new { quantity = 3 },
                new { quantity = 4 },
                new { quantity = new { bad = 5 } }
            }
        });
        var badRowObjRes = renderer.Render(new RenderRequest { Template = template, Data = badRowObjectData, Catalog = catalog });
        Assert.False(badRowObjRes.Success);
        var qtyDiag = Assert.Single(badRowObjRes.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "quantity");
        Assert.Contains("商品明细第 5 条", qtyDiag.Message);
        Assert.Contains("数量（quantity）", qtyDiag.Message);
        Assert.Contains("Number", qtyDiag.Message);
        Assert.Contains("Object", qtyDiag.Message);

        foreach (var badNumberValue in new object[] { "1,23", "1,234.56", "abc", true })
        {
            var badNumRes = renderer.Render(new RenderRequest
            {
                Template = template,
                Catalog = catalog,
                Data = JsonSerializer.SerializeToElement(new
                {
                    code = 1,
                    auditDate = "2026-12-17",
                    passed = true,
                    zones = Array.Empty<object>(),
                    items = new object[] { new { quantity = badNumberValue } }
                })
            });
            Assert.False(badNumRes.Success, $"非法 Number 值 '{badNumberValue}' 应被阻断。");
            Assert.Contains(badNumRes.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "quantity");
        }

        // 3. Date 收到非法日历日期（2026-02-30、平年 2025-02-29、区域歧义格式 12/16/2026、数字、布尔）→ FIELD_TYPE_MISMATCH
        foreach (var badDateValue in new object[] { "2026-02-30", "2025-02-29", "2026-13-01", "12/16/2026", "not-a-date", 20261217, true })
        {
            var badDateRes = renderer.Render(new RenderRequest
            {
                Template = template,
                Catalog = catalog,
                Data = JsonSerializer.SerializeToElement(new
                {
                    code = 1,
                    auditDate = badDateValue,
                    passed = true,
                    zones = Array.Empty<object>(),
                    items = Array.Empty<object>()
                })
            });
            Assert.False(badDateRes.Success, $"非法 Date 值 '{badDateValue}' 应被阻断。");
            Assert.Contains(badDateRes.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "auditDate");
        }

        // 4. Boolean 收到字符串或数字 → FIELD_TYPE_MISMATCH
        foreach (var badBoolValue in new object[] { "true", "yes", "1", 1, 0 })
        {
            var badBoolRes = renderer.Render(new RenderRequest
            {
                Template = template,
                Catalog = catalog,
                Data = JsonSerializer.SerializeToElement(new
                {
                    code = 1,
                    auditDate = "2026-12-17",
                    passed = badBoolValue,
                    zones = Array.Empty<object>(),
                    items = Array.Empty<object>()
                })
            });
            Assert.False(badBoolRes.Success, $"非法 Boolean 值 '{badBoolValue}' 应被阻断。");
            Assert.Contains(badBoolRes.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "passed");
        }

        // 5. Collection 元素非 JSON 对象（明细表收到标量数组 [123]）以及同名字段作用域隔离（分组内 code 收到数字 999，或缺失时不许回退读根级数字 code=1）
        var badTableElemRes = renderer.Render(new RenderRequest
        {
            Template = template,
            Catalog = catalog,
            Data = JsonSerializer.SerializeToElement(new
            {
                code = 1,
                auditDate = "2026-12-17",
                passed = true,
                zones = Array.Empty<object>(),
                items = new object[] { 123 }
            })
        });
        Assert.False(badTableElemRes.Success);
        Assert.Contains(badTableElemRes.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.BlockId == "blk-items");

        var scopeLeakRes = renderer.Render(new RenderRequest
        {
            Template = template,
            Catalog = catalog,
            Data = JsonSerializer.SerializeToElement(new
            {
                code = 1,
                auditDate = "2026-12-17",
                passed = true,
                zones = new[] { new { other = "缺失本级必填 code，不能借用根级 code=1" } },
                items = Array.Empty<object>()
            })
        });
        Assert.False(scopeLeakRes.Success);
        Assert.Contains(scopeLeakRes.Diagnostics, d =>
            d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
            d.BlockId == "blk-zones" &&
            d.FieldKey == "code");

        // 6. 集合包含未被模板列绑定的目录 Required=true 子字段：传空串/空白不应误报 MISSING_REQUIRED_FIELD，但传入错误类型仍应报 FIELD_TYPE_MISMATCH
        var partialColCatalog = new DataCatalog
        {
            CatalogKey = "p1-02-partial-cols",
            Fields =
            [
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "收货明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "itemCode", Label = "编码", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "unboundReqName", Label = "未绑定必填品名", DataType = FieldDataType.String, Required = true }
                    ]
                }
            ]
        };
        var partialColTemplate = new ReportTemplate
        {
            TemplateKey = "tpl-partial-cols",
            Name = "部分列绑定模板",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new TableBlock
                {
                    BlockId = "blk-partial",
                    Label = "收货表",
                    DatasetKey = "items",
                    Columns = [new TableColumn { ColumnId = "col-code", HeaderText = "编码", FieldKey = "itemCode", Required = true }]
                }
            ]
        };

        var unboundBlankOk = renderer.Render(new RenderRequest
        {
            Template = partialColTemplate,
            Catalog = partialColCatalog,
            Data = JsonSerializer.SerializeToElement(new { items = new[] { new { itemCode = "R-01", unboundReqName = "   " } } }),
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.True(unboundBlankOk.Success, string.Join("; ", unboundBlankOk.Diagnostics.Select(d => d.Message)));

        var unboundBadType = renderer.Render(new RenderRequest
        {
            Template = partialColTemplate,
            Catalog = partialColCatalog,
            Data = JsonSerializer.SerializeToElement(new { items = new object[] { new { itemCode = "R-01", unboundReqName = new { bad = 1 } } } })
        });
        Assert.False(unboundBadType.Success);
        Assert.Contains(unboundBadType.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "unboundReqName");
    }

    // =========================================================================
    // C. P2-01：严格字段绑定模式（Compatible vs Strict）
    // =========================================================================

    [Fact]
    public void P2_01_StrictBindingMode_BlocksUndefinedFieldsWithoutCatalog_DistinguishesNull_AndHonorsNullableAndEmptyCollections()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var simpleTemplate = new ReportTemplate
        {
            TemplateKey = "p2-01-nocat",
            Name = "无目录严格绑定复现",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand { RightText = "文件编号：{{documentNo}}" },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "{{companyName}}" },
                new TableBlock
                {
                    BlockId = "blk-tbl",
                    Label = "明细",
                    DatasetKey = "items",
                    Columns = [new TableColumn { ColumnId = "col-note", HeaderText = "备注", FieldKey = "rowNote", Required = false }]
                },
                new SignatureGridBlock
                {
                    BlockId = "blk-sig",
                    Label = "签署区",
                    Slots = [new SignatureSlot { SlotId = "s-hand", RoleTitle = "协作方手签", BlankHint = "手签留白" }]
                }
            ]
        };

        var missingDocNoPayload = JsonSerializer.SerializeToElement(new
        {
            companyName = "示例企业",
            rowNote = "根级同名干扰字段",
            items = new[] { new { code = "A-01" } } // 明细行缺失 rowNote
        });

        // 1. 兼容模式（默认）：未提供 Catalog 时可选字段缺失允许留空出件
        var compatRes = renderer.Render(new RenderRequest
        {
            Template = simpleTemplate,
            Data = missingDocNoPayload
        });
        Assert.True(compatRes.Success, string.Join("; ", compatRes.Diagnostics.Select(d => d.Message)));

        // 2. 严格模式（未提供 Catalog）：页眉 documentNo 与明细列 rowNote 缺失必须阻断（且明细列不能错误匹配根级 rowNote！）
        var strictMissingRes = renderer.Render(new RenderRequest
        {
            Template = simpleTemplate,
            Data = missingDocNoPayload,
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.False(strictMissingRes.Success);
        Assert.Null(strictMissingRes.PdfBytes);
        Assert.Contains(strictMissingRes.Diagnostics, d =>
            d.Code == DiagnosticCode.UNDEFINED_FIELD &&
            d.BlockId == "page-header" &&
            d.ColumnId == "right" &&
            d.FieldKey == "documentNo");
        Assert.Contains(strictMissingRes.Diagnostics, d =>
            d.Code == DiagnosticCode.UNDEFINED_FIELD &&
            d.BlockId == "blk-tbl" &&
            d.ColumnId == "col-note" &&
            d.FieldKey == "rowNote");

        // 3. 严格模式（未提供 Catalog）：字段显式存在且值为 null（非必填）+ 空集合 [] + 手签留白格 → 合法通过！
        var explicitNullAndEmptyColPayload = JsonSerializer.SerializeToElement(new
        {
            companyName = "示例企业",
            documentNo = (string?)null,
            items = Array.Empty<object>()
        });
        var strictNullOkRes = renderer.Render(new RenderRequest
        {
            Template = simpleTemplate,
            Data = explicitNullAndEmptyColPayload,
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.True(strictNullOkRes.Success, string.Join("; ", strictNullOkRes.Diagnostics.Select(d => d.Message)));

        // 4. 严格模式（提供完整 DataCatalog）：严格遵守 Nullable=false（显式传入 null 阻断），同时保留 Nullable=true 可选字段与空集合留白
        var strictCatalog = new DataCatalog
        {
            CatalogKey = "p2-01-strict-cat",
            Fields =
            [
                new FieldDescriptor { FieldKey = "companyName", Label = "企业名称", DataType = FieldDataType.String, Required = true, Nullable = false },
                new FieldDescriptor { FieldKey = "nonNullableTag", Label = "不可空可选标签", DataType = FieldDataType.String, Required = false, Nullable = false },
                new FieldDescriptor { FieldKey = "nullableRemark", Label = "可空备注", DataType = FieldDataType.String, Required = false, Nullable = true },
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "itemCode", Label = "编码", DataType = FieldDataType.String, Required = true, Nullable = false }
                    ]
                }
            ]
        };
        var catTpl = new ReportTemplate
        {
            TemplateKey = "p2-01-with-cat",
            Name = "有目录严格模式",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new ParagraphBlock { BlockId = "blk-p", Label = "段落", TextTemplate = "{{companyName}} / {{nonNullableTag}} / {{nullableRemark}}" },
                new TableBlock
                {
                    BlockId = "blk-items",
                    Label = "明细",
                    DatasetKey = "items",
                    Columns = [new TableColumn { ColumnId = "col-c", HeaderText = "编码", FieldKey = "itemCode", Required = true }]
                }
            ]
        };

        // Nullable=false 的可选字段传入 null → 严格模式报错
        var badNullRes = renderer.Render(new RenderRequest
        {
            Template = catTpl,
            Catalog = strictCatalog,
            Data = JsonSerializer.SerializeToElement(new
            {
                companyName = "星河制造",
                nonNullableTag = (string?)null,
                nullableRemark = (string?)null,
                items = Array.Empty<object>()
            }),
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.False(badNullRes.Success);
        Assert.Contains(badNullRes.Diagnostics, d =>
            d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH &&
            d.BlockId == "blk-p" &&
            d.FieldKey == "nonNullableTag");

        // Nullable=false 的可选字段未传（或缺省为空串）且 items=[] 空集合 → 严格模式正常通过，不误报子字段 itemCode 缺失
        var goodOptionalRes = renderer.Render(new RenderRequest
        {
            Template = catTpl,
            Catalog = strictCatalog,
            Data = JsonSerializer.SerializeToElement(new
            {
                companyName = "星河制造",
                nullableRemark = (string?)null,
                items = Array.Empty<object>()
            }),
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.True(goodOptionalRes.Success, string.Join("; ", goodOptionalRes.Diagnostics.Select(d => d.Message)));
    }

    // =========================================================================
    // D. P2-02：未知系统变量、拼写建议、字面花括号转义与防误判
    // =========================================================================

    [Fact]
    public void P2_02_UnknownSystemVariables_SpellingSuggestions_LiteralEscapes_AndJsonMathProseCompatibility()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 1. 页脚拼写错误 {totalPage}：兼容模式返回 Warning + 修正建议 {totalPages}；严格模式返回 Error 并阻断出件；ValidateTemplate 静态校验一致
        var typoTemplate = new ReportTemplate
        {
            TemplateKey = "p2-02-typo",
            Name = "系统变量拼写诊断",
            Page = new PageSettings { FontKey = "cjk-main" },
            Footer = new HeaderFooterBand { CenterText = "第 {page} 页，共 {totalPage} 页" },
            Blocks = [new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "正文标题" }]
        };
        var emptyData = JsonSerializer.SerializeToElement(new { });

        var staticCompatDiags = ReportRenderer.ValidateTemplate(typoTemplate, null, BindingMode.Compatible);
        var warnStatic = Assert.Single(staticCompatDiags, d => d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Equal(DiagnosticSeverity.Warning, warnStatic.Severity);
        Assert.Equal("page-footer", warnStatic.BlockId);
        Assert.Equal("center", warnStatic.ColumnId);
        Assert.Equal("{totalPage}", warnStatic.Expression);
        Assert.Equal("{totalPages}", warnStatic.Suggestion);
        Assert.Contains("页脚中间", warnStatic.Message);
        Assert.Contains("{totalPage}", warnStatic.Message);
        Assert.Contains("{totalPages}", warnStatic.Message);

        var compatRender = renderer.Render(new RenderRequest
        {
            Template = typoTemplate,
            Data = emptyData,
            Binding = new BindingOptions { Mode = BindingMode.Compatible }
        });
        Assert.True(compatRender.Success);
        Assert.Single(compatRender.Diagnostics, d =>
            d.Severity == DiagnosticSeverity.Warning &&
            d.BlockId == "page-footer" &&
            d.ColumnId == "center" &&
            d.Expression == "{totalPage}" &&
            d.Suggestion == "{totalPages}");

        var strictRender = renderer.Render(new RenderRequest
        {
            Template = typoTemplate,
            Data = emptyData,
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.False(strictRender.Success);
        Assert.Null(strictRender.PdfBytes);
        Assert.Single(strictRender.Diagnostics, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.Code == DiagnosticCode.INVALID_SCHEMA &&
            d.BlockId == "page-footer" &&
            d.ColumnId == "center" &&
            d.Expression == "{totalPage}" &&
            d.Suggestion == "{totalPages}");

        // 2. 其他疑似系统变量（{pages}、{pageNumber}、{TotalPages}、{unknownVariable}）及正文误用 {page} 均给出诊断
        foreach (var badVar in new[] { "{pages}", "{pageNumber}", "{TotalPages}", "{unknownVariable}" })
        {
            var t = typoTemplate with { Header = new HeaderFooterBand { LeftText = $"页眉 {badVar}" }, Footer = null };
            var diags = ReportRenderer.ValidateTemplate(t, null, BindingMode.Strict);
            Assert.Contains(diags, d =>
                d.Severity == DiagnosticSeverity.Error &&
                d.BlockId == "page-header" &&
                d.ColumnId == "left" &&
                d.Expression == badVar);
        }

        var bodyMisplacedPageTpl = new ReportTemplate
        {
            TemplateKey = "p2-02-body-page",
            Name = "正文误用页码变量",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks = [new ParagraphBlock { BlockId = "blk-body", Label = "正文", TextTemplate = "此处误写第 {page} 页" }]
        };
        var bodyMisplacedDiags = ReportRenderer.ValidateTemplate(bodyMisplacedPageTpl, null, BindingMode.Strict);
        Assert.Contains(bodyMisplacedDiags, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.BlockId == "blk-body" &&
            d.Expression == "{page}");

        // 3. 正文未闭合/空/非法业务字段表达式（{{companyName、{{}}、{{@rowNumber}}）在兼容与严格模式下均报 Error
        foreach (var badExpr in new[] { "公司：{{companyName", "空：{{}}", "行号：{{@rowNumber}}", "多余：companyName}}" })
        {
            var badBodyTpl = new ReportTemplate
            {
                TemplateKey = "p2-02-bad-body",
                Name = "非法正文占位符",
                Page = new PageSettings { FontKey = "cjk-main" },
                Blocks = [new ParagraphBlock { BlockId = "blk-p", Label = "段落", TextTemplate = badExpr }]
            };
            var badBodyRes = renderer.Render(new RenderRequest { Template = badBodyTpl, Data = emptyData });
            Assert.False(badBodyRes.Success, $"非法正文表达式 '{badExpr}' 必须报错阻断。");
            Assert.Contains(badBodyRes.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-p");
        }

        // 4. 转义字面花括号 \{...\}、JSON 示例、数学公式、中文说明花括号及业务数据内置占位符：严格模式下零警告零错误原样输出！
        var escapeAndProseTpl = new ReportTemplate
        {
            TemplateKey = "p2-02-escape-prose",
            Name = "字面转义与非变量花括号",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand
            {
                LeftText = @"示例语法：\{page\} 与 \{\{companyName\}\}",
                RightText = "第 {page} / {totalPages} 页"
            },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-prose",
                    Label = "说明正文",
                    TextTemplate = "JSON 示例：{\"id\": 1, \"ok\": true}\n数学集合：S = {1, 2, 3} 且 {x | x > 0}\n中文括注：{注：内部受控说明}\n转义变量：\\{totalPage\\}\n动态备注：{{remark}}"
                }
            ]
        };
        var proseData = JsonSerializer.SerializeToElement(new
        {
            remark = "业务值原样 {page} {totalPage} {{companyName}} {{未闭合"
        });

        var proseRes = renderer.Render(new RenderRequest
        {
            Template = escapeAndProseTpl,
            Data = proseData,
            Binding = new BindingOptions { Mode = BindingMode.Strict }
        });
        Assert.True(proseRes.Success, string.Join("; ", proseRes.Diagnostics.Select(d => d.Message)));
        Assert.Empty(proseRes.Diagnostics);
        File.WriteAllBytes(Path.Combine(ResolveAcceptanceSampleDirectory(), "binding-escape-and-prose.pdf"), proseRes.PdfBytes!);

        var extracted = ExtractAllNormalized(proseRes.PdfBytes!);
        Assert.Contains("示例语法：{page}与{{companyName}}", extracted);
        Assert.Contains("{\"id\":1,\"ok\":true}", extracted);
        Assert.Contains("S={1,2,3}且{x|x>0}", extracted);
        Assert.Contains("{注：内部受控说明}", extracted);
        Assert.Contains("转义变量：{totalPage}", extracted);
        Assert.Contains("业务值原样{page}{totalPage}{{companyName}}{{未闭合", extracted);
    }

    private static string ResolveAcceptanceSampleDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "TenonReport.sln")))
        {
            current = current.Parent;
        }

        var root = current?.FullName ?? AppContext.BaseDirectory;
        var outputDir = Path.Combine(root, "TestResults", "acceptance-samples");
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
