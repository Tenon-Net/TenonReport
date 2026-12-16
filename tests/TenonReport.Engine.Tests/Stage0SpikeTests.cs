using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;
using Xunit.Abstractions;

namespace TenonReport.Engine.Tests;

public sealed partial class Stage0SpikeTests
{
    private readonly ITestOutputHelper _output;

    public Stage0SpikeTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void TemplateSerialization_RoundTripsPreservingIdsAndBindings()
    {
        var template = CreatePurchaseOrderTemplate();

        var json = TenonJson.SerializeTemplate(template);
        var restored = TenonJson.DeserializeTemplate(json);

        Assert.Equal("1.0", restored.SchemaVersion);
        Assert.Equal(template.TemplateKey, restored.TemplateKey);
        Assert.Equal(template.Name, restored.Name);
        Assert.Equal(template.Page, restored.Page);
        Assert.Equal(template.Blocks.Count, restored.Blocks.Count);

        var originalTable = Assert.IsType<TableBlock>(template.Blocks[2]);
        var restoredTable = Assert.IsType<TableBlock>(restored.Blocks[2]);
        Assert.Equal(originalTable.BlockId, restoredTable.BlockId);
        Assert.Equal(originalTable.Columns.Select(c => c.ColumnId), restoredTable.Columns.Select(c => c.ColumnId));
        Assert.Equal(originalTable.Columns.Select(c => c.FieldKey), restoredTable.Columns.Select(c => c.FieldKey));
        Assert.Equal(originalTable.RepeatHeaderOnPages, restoredTable.RepeatHeaderOnPages);
        Assert.Equal(originalTable.KeepHeaderWithFirstRow, restoredTable.KeepHeaderWithFirstRow);
        Assert.Equal(2, restoredTable.Columns.Single(c => c.ColumnId == "col-unit-price").Format?.Decimals);
    }

    [Fact]
    public void UnicodeTextFidelity_RoundTripsExactLogicalText()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var template = new ReportTemplate
        {
            TemplateKey = "spike-unicode",
            Name = "中文保真核验样张",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand { LeftText = "TenonReport 样张", RightText = "第 {page} / {totalPages} 页" },
            Blocks =
            [
                new TitleBlock
                {
                    BlockId = "blk-title",
                    Label = "标题",
                    TextTemplate = "示例采购记录 · 多行中文标题核验（含标点与币种）"
                },
                new ParagraphBlock
                {
                    BlockId = "blk-para",
                    Label = "正文段落",
                    TextTemplate = "编号 PO-20261216-001，单价 ￥62.50 / $62.50，数量 42，合计 2,625.00 元——用于核验中文折行、全半角标点（）、顿号、破折号及末尾校验标记：甲七完成。"
                }
            ]
        };

        var data = JsonSerializer.SerializeToElement(new { });
        var result = renderer.Render(new RenderRequest { Template = template, Data = data });

        Assert.True(result.Success, FormatDiagnostics(result.Diagnostics));
        Assert.NotNull(result.PdfBytes);
        Assert.Equal(1, result.PageCount);

        using var pdf = PdfDocument.Open(result.PdfBytes);
        Assert.Equal(1, pdf.NumberOfPages);
        var page = pdf.GetPage(1);
        Assert.InRange(page.Width, 594.0, 596.5);
        Assert.InRange(page.Height, 840.5, 843.0);

        var extracted = NormalizeText(page.Text);
        var expectedTokens = new[]
        {
            "TenonReport样张",
            "第1/1页",
            "示例采购记录·多行中文标题核验（含标点与币种）",
            "编号PO-20261216-001，单价￥62.50/$62.50，数量42，合计2,625.00元——用于核验中文折行、全半角标点（）、顿号、破折号及末尾校验标记：甲七完成。"
        };

        var cursor = 0;
        foreach (var token in expectedTokens)
        {
            var foundAt = extracted.IndexOf(token, cursor, StringComparison.Ordinal);
            Assert.True(foundAt >= 0, $"未按顺序提取到预期文本 '{token}'。实际提取：{extracted}");
            cursor = foundAt + token.Length;
        }
    }

    [Fact]
    public void PurchaseOrder_5And91Rows_PaginatesWithRepeatedHeaderAndSubsetFont()
    {
        var fontPath = TestFontFixture.ResolveCjkStaticFontPath();
        var originalFontSize = new FileInfo(fontPath).Length;

        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", fontPath);
        var renderer = new ReportRenderer(registry);
        var template = CreatePurchaseOrderTemplate();

        var result5 = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = CreatePurchaseOrderData(5)
        });
        var result91 = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = CreatePurchaseOrderData(91)
        });

        Assert.True(result5.Success, FormatDiagnostics(result5.Diagnostics));
        Assert.True(result91.Success, FormatDiagnostics(result91.Diagnostics));
        Assert.NotNull(result5.PdfBytes);
        Assert.NotNull(result91.PdfBytes);

        Assert.Equal(1, result5.PageCount);
        Assert.True(result91.PageCount >= 3, $"91 条明细应分页至少 3 页，实际为 {result91.PageCount} 页。");

        // 写出样本供阶段 0 PyMuPDF 第二提取器交叉验证
        var sampleDir = TestFontFixture.ResolveSampleOutputDirectory();
        File.WriteAllBytes(Path.Combine(sampleDir, "purchase-order-5.pdf"), result5.PdfBytes);
        File.WriteAllBytes(Path.Combine(sampleDir, "purchase-order-91.pdf"), result91.PdfBytes);

        _output.WriteLine($"原始字体体积: {originalFontSize:N0} bytes");
        _output.WriteLine($"5 条明细 PDF: {result5.PdfBytes.Length:N0} bytes ({result5.PageCount} 页)");
        _output.WriteLine($"91 条明细 PDF: {result91.PdfBytes.Length:N0} bytes ({result91.PageCount} 页)");

        // 字体子集化验证：PDF 字节体积必须远小于原始全量字体，且 91 条增量合理
        Assert.True(result5.PdfBytes.Length < originalFontSize / 3,
            $"5 条明细 PDF 体积 ({result5.PdfBytes.Length}) 过大，疑似未启用字体子集化（原始字体 {originalFontSize}）。");
        Assert.True(result91.PdfBytes.Length < originalFontSize / 2,
            $"91 条明细 PDF 体积 ({result91.PdfBytes.Length}) 过大，疑似重复嵌入多份全量字体。");

        // 逐页检查 91 条明细：重复表头、序号 1..91 唯一且递增、合计金额与签字区
        using var pdf91 = PdfDocument.Open(result91.PdfBytes);
        Assert.Equal(result91.PageCount, pdf91.NumberOfPages);

        var foundRowIds = new List<int>();
        for (var p = 1; p <= pdf91.NumberOfPages; p++)
        {
            var pageText = NormalizeText(pdf91.GetPage(p).Text);
            Assert.Contains($"第{p}/{pdf91.NumberOfPages}页", pageText);

            var rowMatches = RowMarkerRegex().Matches(pageText);
            if (rowMatches.Count > 0)
            {
                Assert.Contains("序号", pageText);
                Assert.Contains("品名规格", pageText);
                Assert.Contains("单价", pageText);
                Assert.Contains("金额", pageText);
            }

            foreach (Match m in rowMatches)
            {
                foundRowIds.Add(int.Parse(m.Groups[1].Value));
            }
        }

        Assert.Equal(Enumerable.Range(1, 91).ToList(), foundRowIds);

        var lastPageText = NormalizeText(pdf91.GetPage(pdf91.NumberOfPages).Text);
        Assert.Contains("总计", lastPageText);
        Assert.Contains("采购经办", lastPageText);
        Assert.Contains("财务复核", lastPageText);
        Assert.Contains("部门审批", lastPageText);

        // 核对 5 条样例显示精度：62.50 × 42 = 2,625.00
        using var pdf5 = PdfDocument.Open(result5.PdfBytes);
        var text5 = NormalizeText(pdf5.GetPage(1).Text);
        Assert.Contains("62.50", text5);
        Assert.Contains("2,625.00", text5);
    }

    [Fact]
    public void MissingGlyph_BlocksOutputOnLatinOnlyFont_AndSucceedsWithFallback_IgnoringNewlines()
    {
        var latinFontPath = TestFontFixture.ResolveLatinOnlyFontPath();
        var cjkFontPath = TestFontFixture.ResolveCjkStaticFontPath();

        var template = new ReportTemplate
        {
            TemplateKey = "spike-glyph-check",
            Name = "GlyphCheck",
            Page = new PageSettings { FontKey = "latin-only" },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-mixed-text",
                    Label = "多行测试段落",
                    TextTemplate = "Line1 ASCII OK\n第二行包含中文标题"
                }
            ]
        };

        var data = JsonSerializer.SerializeToElement(new { });

        // 1. 仅注册纯西文字体：换行符不能误报，中文必须拦截且不产出 PDF
        using (var latinRegistry = new ReportFontRegistry())
        {
            latinRegistry.RegisterFontFromFiles("latin-only", latinFontPath);
            var renderer = new ReportRenderer(latinRegistry);

            // 纯 ASCII + 换行符必须通过（证明 \n 不会被误判为缺字）
            var asciiOnlyTemplate = template with
            {
                Blocks =
                [
                    new ParagraphBlock
                    {
                        BlockId = "blk-ascii",
                        Label = "ASCII",
                        TextTemplate = "Line1\nLine2\r\nLine3"
                    }
                ]
            };
            var asciiResult = renderer.Render(new RenderRequest { Template = asciiOnlyTemplate, Data = data });
            Assert.True(asciiResult.Success, FormatDiagnostics(asciiResult.Diagnostics));

            // 含中文时必须阻断并精确报错
            var blockedResult = renderer.Render(new RenderRequest { Template = template, Data = data });
            Assert.False(blockedResult.Success);
            Assert.Null(blockedResult.PdfBytes);

            var glyphError = Assert.Single(blockedResult.Diagnostics, d => d.Code == DiagnosticCode.MISSING_FONT_GLYPH);
            Assert.Equal(DiagnosticSeverity.Error, glyphError.Severity);
            Assert.Equal("blk-mixed-text", glyphError.BlockId);
            Assert.Contains("第", glyphError.Message);
        }

        // 2. 配置中文字体回退链后重跑：通过且可完整提取中英文
        using (var fallbackRegistry = new ReportFontRegistry())
        {
            fallbackRegistry.RegisterFontFromFiles("latin-only", latinFontPath, [cjkFontPath]);
            var renderer = new ReportRenderer(fallbackRegistry);
            var recoveredResult = renderer.Render(new RenderRequest { Template = template, Data = data });

            Assert.True(recoveredResult.Success, FormatDiagnostics(recoveredResult.Diagnostics));
            Assert.NotNull(recoveredResult.PdfBytes);

            using var pdf = PdfDocument.Open(recoveredResult.PdfBytes);
            var extracted = NormalizeText(pdf.GetPage(1).Text);
            Assert.Contains("Line1ASCIIOK", extracted);
            Assert.Contains("第二行包含中文标题", extracted);
        }
    }

    [Fact]
    public void PaginationStress_60LineRowSplitWithContinuation_AndOversizedSignatureFailsFast()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        // 子断言 A：6 条明细中第 3 条（ITEM-003）含 60 行编号中文说明跨页续排 + 续页标识
        var longNoteLines = Enumerable.Range(1, 60)
            .Select(i => $"X{i:D4}Z 测试跨页连续中文说明内容，验证续排归属与顺序完整性。")
            .ToArray();

        var splitTemplate = new ReportTemplate
        {
            TemplateKey = "spike-long-split",
            Name = "长说明跨页续排压力样张",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand { LeftText = "跨页续排压力测试", RightText = "第 {page} / {totalPages} 页" },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "长中文说明跨页续排验证" },
                new TableBlock
                {
                    BlockId = "blk-items",
                    Label = "检查明细",
                    DatasetKey = "items",
                    RowKeyField = "recordNo",
                    RepeatHeaderOnPages = true,
                    KeepHeaderWithFirstRow = true,
                    Columns =
                    [
                        new TableColumn { ColumnId = "col-no", HeaderText = "编号", FieldKey = "recordNo", WidthWeight = 1.4f, Required = true },
                        new TableColumn { ColumnId = "col-name", HeaderText = "检查项", FieldKey = "title", WidthWeight = 2.0f, Required = true },
                        new TableColumn
                        {
                            ColumnId = "col-note",
                            HeaderText = "详细说明",
                            FieldKey = "note",
                            WidthWeight = 6.6f,
                            Required = true,
                            AllowRowSplit = true,
                            ContinuationPrefixTemplate = "（续 {rowKey}）"
                        }
                    ]
                },
                new SignatureGridBlock
                {
                    BlockId = "blk-sig",
                    Label = "复核签字区",
                    Columns = 2,
                    KeepTogether = KeepTogetherMode.Required,
                    Slots =
                    [
                        new SignatureSlot { SlotId = "sig-1", RoleTitle = "巡检员", NameFieldKey = "inspector", DateFieldKey = "inspectDate", MinHeightMm = 26f },
                        new SignatureSlot { SlotId = "sig-2", RoleTitle = "复核人", NameFieldKey = "reviewer", DateFieldKey = "reviewDate", MinHeightMm = 26f }
                    ]
                }
            ]
        };

        var items = Enumerable.Range(1, 6).Select(i => new
        {
            recordNo = $"ITEM-{i:D3}",
            title = $"虚构检查项 {i}",
            note = i == 3 ? string.Join("\n", longNoteLines) : $"常规检查记录 {i}，状态正常。"
        }).ToArray();

        var splitData = JsonSerializer.SerializeToElement(new
        {
            items,
            inspector = "林测试",
            inspectDate = "2026-12-16",
            reviewer = "周复核",
            reviewDate = "2026-12-16"
        });

        var splitResult = renderer.Render(new RenderRequest { Template = splitTemplate, Data = splitData });
        Assert.True(splitResult.Success, FormatDiagnostics(splitResult.Diagnostics));
        Assert.NotNull(splitResult.PdfBytes);
        Assert.True(splitResult.PageCount >= 2, $"60 行长说明应至少跨 2 页，实际为 {splitResult.PageCount} 页。");

        var sampleDir = TestFontFixture.ResolveSampleOutputDirectory();
        File.WriteAllBytes(Path.Combine(sampleDir, "long-text-split-60.pdf"), splitResult.PdfBytes);

        using var pdf = PdfDocument.Open(splitResult.PdfBytes);
        var foundMarkers = new List<int>();
        var continuationSeen = false;
        var sigPageCount = 0;

        for (var p = 1; p <= pdf.NumberOfPages; p++)
        {
            var pageText = NormalizeText(pdf.GetPage(p).Text);
            if (pageText.Contains("（续ITEM-003）", StringComparison.Ordinal))
            {
                continuationSeen = true;
                Assert.Contains("详细说明", pageText); // 续页必须有重复表头
            }

            foreach (Match m in LongNoteMarkerRegex().Matches(pageText))
            {
                foundMarkers.Add(int.Parse(m.Groups[1].Value));
            }

            if (pageText.Contains("巡检员", StringComparison.Ordinal) || pageText.Contains("复核人", StringComparison.Ordinal))
            {
                sigPageCount++;
                // 签字区整体同页，不得被拆分到两页
                Assert.Contains("巡检员", pageText);
                Assert.Contains("林测试", pageText);
                Assert.Contains("复核人", pageText);
                Assert.Contains("周复核", pageText);
            }
        }

        Assert.True(continuationSeen, "未在续页检测到归属标识 '（续 ITEM-003）'。");
        Assert.Equal(Enumerable.Range(1, 60).ToList(), foundMarkers);
        Assert.Equal(1, sigPageCount);

        // 子断言 B：320mm 单页超高必不拆签字格 → 秒级阻断并报 BLOCK_OVERFLOW_PAGE，无死循环
        var oversizedTemplate = splitTemplate with
        {
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-oversized-sig",
                    Label = "超高签字区",
                    Columns = 1,
                    KeepTogether = KeepTogetherMode.Required,
                    Slots =
                    [
                        new SignatureSlot { SlotId = "sig-huge", RoleTitle = "超长审批区", MinHeightMm = 320f }
                    ]
                }
            ]
        };

        var sw = Stopwatch.StartNew();
        var overflowResult = renderer.Render(new RenderRequest { Template = oversizedTemplate, Data = splitData });
        sw.Stop();

        Assert.False(overflowResult.Success);
        Assert.Null(overflowResult.PdfBytes);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"超高签字格阻断耗时过长：{sw.Elapsed}");
        var overflowError = Assert.Single(overflowResult.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE);
        Assert.Equal("blk-oversized-sig", overflowError.BlockId);
    }

    [Fact]
    public void DataBinding_DistinguishesEmptyCollectionZeroAndMissingRequiredField()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);
        var template = CreatePurchaseOrderTemplate();

        // 1. 空集合 [] 应正常渲染表头与空提示，且合计数值 0 按 0.00 输出而非判空
        var emptyData = JsonSerializer.SerializeToElement(new
        {
            orderNo = "PO-EMPTY-001",
            orderDate = "2026-12-16",
            vendorName = "虚构测试供应商",
            totalAmount = 0m,
            buyer = "王测试",
            reviewer = "李测试",
            approver = "赵测试",
            signDate = "2026-12-16",
            items = Array.Empty<object>()
        });

        var emptyResult = renderer.Render(new RenderRequest { Template = template, Data = emptyData });
        Assert.True(emptyResult.Success, FormatDiagnostics(emptyResult.Diagnostics));
        using (var pdf = PdfDocument.Open(emptyResult.PdfBytes!))
        {
            var text = NormalizeText(pdf.GetPage(1).Text);
            Assert.Contains("暂无采购明细", text);
            Assert.Contains("0.00", text);
        }

        // 2. 缺少必填明细字段 quantity 应精确报出 BlockId + ColumnId + FieldKey + RecordKey
        var missingFieldData = JsonSerializer.SerializeToElement(new
        {
            orderNo = "PO-MISSING-001",
            orderDate = "2026-12-16",
            vendorName = "虚构测试供应商",
            totalAmount = 100m,
            items = new object[]
            {
                new { itemCode = "SKU-001", itemName = "虚构物料 A", unitPrice = 10.00m, lineAmount = 100.00m }
            }
        });

        var missingResult = renderer.Render(new RenderRequest { Template = template, Data = missingFieldData });
        Assert.False(missingResult.Success);
        Assert.Null(missingResult.PdfBytes);
        var missingError = Assert.Single(missingResult.Diagnostics, d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD);
        Assert.Equal("blk-detail-table", missingError.BlockId);
        Assert.Equal("col-qty", missingError.ColumnId);
        Assert.Equal("quantity", missingError.FieldKey);
        Assert.Equal("SKU-001", missingError.RecordKey);
    }

    internal static ReportTemplate CreatePurchaseOrderTemplate()
    {
        return new ReportTemplate
        {
            TemplateKey = "sample-purchase-order",
            Name = "虚构采购单样板",
            Page = new PageSettings
            {
                WidthMm = 210f,
                HeightMm = 297f,
                Orientation = PageOrientation.Portrait,
                MarginTopMm = 14f,
                MarginRightMm = 14f,
                MarginBottomMm = 16f,
                MarginLeftMm = 14f,
                FontKey = "cjk-main"
            },
            Header = new HeaderFooterBand
            {
                LeftText = "TenonReport 示例采购单（虚构数据）",
                RightText = "第 {page} / {totalPages} 页",
                FontSizePt = 8.5f,
                HeightMm = 8f
            },
            Footer = new HeaderFooterBand
            {
                LeftText = "模板：sample-purchase-order",
                RightText = "第 {page} / {totalPages} 页",
                FontSizePt = 8f,
                HeightMm = 7f
            },
            Blocks =
            [
                new TitleBlock
                {
                    BlockId = "blk-title",
                    Label = "单据标题",
                    TextTemplate = "采购订单",
                    FontSizePt = 16f,
                    Bold = true,
                    Align = TextAlign.Center,
                    KeepWithNext = true
                },
                new FieldGridBlock
                {
                    BlockId = "blk-header-fields",
                    Label = "单据主信息",
                    Columns = 2,
                    Items =
                    [
                        new FieldGridItem { ItemId = "fg-order-no", Label = "单号", FieldKey = "orderNo", Required = true },
                        new FieldGridItem { ItemId = "fg-order-date", Label = "日期", FieldKey = "orderDate", Required = true },
                        new FieldGridItem { ItemId = "fg-vendor", Label = "供应商", FieldKey = "vendorName", Required = true }
                    ]
                },
                new TableBlock
                {
                    BlockId = "blk-detail-table",
                    Label = "采购明细",
                    DatasetKey = "items",
                    RowKeyField = "itemCode",
                    ShowRowNumber = true,
                    RepeatHeaderOnPages = true,
                    KeepHeaderWithFirstRow = true,
                    EmptyText = "暂无采购明细",
                    Columns =
                    [
                        new TableColumn { ColumnId = "col-seq", HeaderText = "序号", FieldKey = "@rowNumber", WidthWeight = 0.8f, Align = TextAlign.Center },
                        new TableColumn { ColumnId = "col-code", HeaderText = "编码", FieldKey = "itemCode", WidthWeight = 1.6f, Required = true },
                        new TableColumn { ColumnId = "col-name", HeaderText = "品名规格", FieldKey = "itemName", WidthWeight = 3.2f, Required = true },
                        new TableColumn { ColumnId = "col-qty", HeaderText = "数量", FieldKey = "quantity", WidthWeight = 1.0f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 0 } },
                        new TableColumn { ColumnId = "col-unit-price", HeaderText = "单价", FieldKey = "unitPrice", WidthWeight = 1.4f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true } },
                        new TableColumn { ColumnId = "col-amount", HeaderText = "金额", FieldKey = "lineAmount", WidthWeight = 1.6f, Align = TextAlign.Right, Required = true, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true } }
                    ],
                    SummaryCells =
                    [
                        new TableSummaryCell { ColumnId = "col-name", Label = "总计", Align = TextAlign.Right },
                        new TableSummaryCell { ColumnId = "col-amount", FieldKey = "totalAmount", Align = TextAlign.Right, Format = new FieldFormatOptions { Decimals = 2, UseGrouping = true, Prefix = "￥" } }
                    ]
                },
                new SignatureGridBlock
                {
                    BlockId = "blk-signature",
                    Label = "审批签字区",
                    Columns = 3,
                    KeepTogether = KeepTogetherMode.Required,
                    Slots =
                    [
                        new SignatureSlot { SlotId = "sig-buyer", RoleTitle = "采购经办", NameFieldKey = "buyer", DateFieldKey = "signDate", MinHeightMm = 24f },
                        new SignatureSlot { SlotId = "sig-reviewer", RoleTitle = "财务复核", NameFieldKey = "reviewer", DateFieldKey = "signDate", MinHeightMm = 24f },
                        new SignatureSlot { SlotId = "sig-approver", RoleTitle = "部门审批", NameFieldKey = "approver", DateFieldKey = "signDate", MinHeightMm = 24f }
                    ]
                }
            ]
        };
    }

    internal static JsonElement CreatePurchaseOrderData(int rowCount)
    {
        var items = new List<object>(rowCount);
        decimal total = 0m;

        for (var i = 1; i <= rowCount; i++)
        {
            var qty = i == 1 ? 42 : (i % 9) + 1;
            var unitPrice = i == 1 ? 62.50m : 15.25m + i;
            var lineAmount = qty * unitPrice;
            total += lineAmount;

            items.Add(new
            {
                itemCode = $"R{i:D4}Z",
                itemName = $"虚构标准零件-{i:D2}（A4 批次测试物料）",
                quantity = qty,
                unitPrice,
                lineAmount
            });
        }

        return JsonSerializer.SerializeToElement(new
        {
            orderNo = $"PO-20261216-{rowCount:D3}",
            orderDate = "2026-12-16",
            vendorName = "北辰虚构工业器材有限公司",
            totalAmount = total,
            buyer = "陈经办",
            reviewer = "林复核",
            approver = "周审批",
            signDate = "2026-12-16",
            items
        });
    }

    private static string NormalizeText(string text) =>
        WhitespaceRegex().Replace(text, string.Empty);

    private static string FormatDiagnostics(IReadOnlyList<RenderDiagnostic> diagnostics) =>
        string.Join("; ", diagnostics.Select(d => $"[{d.Severity}/{d.Code}/{d.Stage}] {d.BlockId}:{d.ColumnId}:{d.FieldKey} - {d.Message}"));

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"R(\d{4})Z", RegexOptions.Compiled)]
    private static partial Regex RowMarkerRegex();

    [GeneratedRegex(@"X(\d{4})Z", RegexOptions.Compiled)]
    private static partial Regex LongNoteMarkerRegex();
}
