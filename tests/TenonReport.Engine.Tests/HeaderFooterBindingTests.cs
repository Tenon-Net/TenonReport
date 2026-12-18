using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;
using Xunit.Abstractions;

namespace TenonReport.Engine.Tests;

public sealed partial class HeaderFooterBindingTests
{
    private const float PointsPerMm = 72f / 25.4f;
    private readonly ITestOutputHelper _output;

    public HeaderFooterBindingTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void SameTemplate_TwoDifferentBusinessSnapshots_UpdatesDynamicHeaderFooterAcrossMultiPagePdf()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var catalog = CreatePurchaseCatalog();
        var template = CreateDynamicBandPurchaseTemplate();

        var validation = ReportRenderer.ValidateTemplate(template, catalog);
        Assert.DoesNotContain(validation, d => d.Severity == DiagnosticSeverity.Error);

        // 数据快照 A：星河制造 / PO-2026-0101 / V1.0 / 内部公开 / 48 条明细（跨多页，且分组子项包含同名干扰字段）
        var datasetA = CreatePurchaseDataset(
            companyName: "星河制造集团有限公司",
            reportTitle: "年度设备备件采购单",
            documentNo: "PO-2026-0101",
            classification: "内部公开",
            revision: "V1.0",
            totalAmount: 128450.5m,
            itemPrefix: "XH",
            itemCount: 48);

        // 数据快照 B：瀚海工业 / PO-2026-0889 / V2.3 / 受控文件 / 95 条明细（3 页以上）
        var datasetB = CreatePurchaseDataset(
            companyName: "瀚海工业装备有限公司",
            reportTitle: "季度产线耗材采购单",
            documentNo: "PO-2026-0889",
            classification: "受控文件",
            revision: "V2.3",
            totalAmount: 96300m,
            itemPrefix: "HH",
            itemCount: 95);

        var resultA = renderer.Render(new RenderRequest { Template = template, Data = datasetA, Catalog = catalog });
        var resultB = renderer.Render(new RenderRequest { Template = template, Data = datasetB, Catalog = catalog });

        Assert.True(resultA.Success, FormatDiagnostics(resultA.Diagnostics));
        Assert.True(resultB.Success, FormatDiagnostics(resultB.Diagnostics));
        Assert.NotNull(resultA.PdfBytes);
        Assert.NotNull(resultB.PdfBytes);
        Assert.True(resultA.PageCount >= 2, $"快照 A 应生成多页 PDF，实际 {resultA.PageCount} 页。");
        Assert.True(resultB.PageCount >= 3, $"快照 B 应生成至少 3 页 PDF，实际 {resultB.PageCount} 页。");
        Assert.NotEqual(resultA.PdfSha256, resultB.PdfSha256);

        var sampleDir = ResolveAcceptanceSampleDirectory();
        var pathA = Path.Combine(sampleDir, "po-dynamic-band-dataset-a.pdf");
        var pathB = Path.Combine(sampleDir, "po-dynamic-band-dataset-b.pdf");
        File.WriteAllBytes(pathA, resultA.PdfBytes!);
        File.WriteAllBytes(pathB, resultB.PdfBytes!);
        _output.WriteLine($"采购单动态页眉页脚样张 A: {pathA} ({resultA.PageCount} 页)");
        _output.WriteLine($"采购单动态页眉页脚样张 B: {pathB} ({resultB.PageCount} 页)");

        VerifyDynamicPurchasePdf(
            resultA.PdfBytes!,
            expectedCompany: "星河制造集团有限公司",
            expectedTitle: "年度设备备件采购单",
            expectedDocNo: "PO-2026-0101",
            expectedClassification: "内部公开",
            expectedRevision: "V1.0",
            expectedFormattedAmount: "128450.50",
            forbiddenOtherCompany: "瀚海工业装备有限公司",
            itemPrefix: "XH",
            itemCount: 48);

        VerifyDynamicPurchasePdf(
            resultB.PdfBytes!,
            expectedCompany: "瀚海工业装备有限公司",
            expectedTitle: "季度产线耗材采购单",
            expectedDocNo: "PO-2026-0889",
            expectedClassification: "受控文件",
            expectedRevision: "V2.3",
            expectedFormattedAmount: "96300.00",
            forbiddenOtherCompany: "星河制造集团有限公司",
            itemPrefix: "HH",
            itemCount: 95);
    }

    [Fact]
    public void SinglePage_Cross10Pages_AndDigitWidthTransition_AreMeasuredAccuratelyPerPage()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var catalog = CreatePurchaseCatalog();
        var baseTemplate = CreateDynamicBandPurchaseTemplate();

        // 1. 单页场景：仅 3 条明细 → 共 1 页，“第 1 页，共 1 页”
        var singlePageData = CreatePurchaseDataset(
            companyName: "新晨精密科技有限公司",
            reportTitle: "零星采购单",
            documentNo: "PO-SINGLE-001",
            classification: "普通单据",
            revision: "V1.0",
            totalAmount: 580m,
            itemPrefix: "SP",
            itemCount: 3);

        var singleResult = renderer.Render(new RenderRequest { Template = baseTemplate, Data = singlePageData, Catalog = catalog });
        Assert.True(singleResult.Success, FormatDiagnostics(singleResult.Diagnostics));
        Assert.Equal(1, singleResult.PageCount);
        using (var singlePdf = PdfDocument.Open(singleResult.PdfBytes!))
        {
            var p1Text = NormalizeText(singlePdf.GetPage(1).Text);
            Assert.Contains("新晨精密科技有限公司", p1Text);
            Assert.Contains("文件编号：PO-SINGLE-001", p1Text);
            Assert.Contains("第1页，共1页", p1Text);
            Assert.Contains("版本：V1.0", p1Text);
            Assert.DoesNotContain("{{", p1Text);
        }

        // 2. 跨越 10 页（共 12+ 页）场景：逐页验证 1..9 页一位数页码向 10..N 页两位数页码过渡及正文完整性
        var over10PagesData = CreatePurchaseDataset(
            companyName: "远航轨道装备制造有限公司",
            reportTitle: "批量物资集中采购清单",
            documentNo: "PO-BATCH-2026-12",
            classification: "受控内部资料",
            revision: "V4.2",
            totalAmount: 1850200.8m,
            itemPrefix: "BT",
            itemCount: 380);

        var over10Result = renderer.Render(new RenderRequest { Template = baseTemplate, Data = over10PagesData, Catalog = catalog });
        Assert.True(over10Result.Success, FormatDiagnostics(over10Result.Diagnostics));
        Assert.True(over10Result.PageCount >= 11, $"380 条明细应超过 10 页，实际 {over10Result.PageCount} 页。");

        VerifyDynamicPurchasePdf(
            over10Result.PdfBytes!,
            expectedCompany: "远航轨道装备制造有限公司",
            expectedTitle: "批量物资集中采购清单",
            expectedDocNo: "PO-BATCH-2026-12",
            expectedClassification: "受控内部资料",
            expectedRevision: "V4.2",
            expectedFormattedAmount: "1850200.80",
            forbiddenOtherCompany: "新晨精密科技有限公司",
            itemPrefix: "BT",
            itemCount: 380);

        // 3. 页码位数变化临界宽度检查：窄页面（宽 90mm，有效内容宽 62mm ≈ 175.75pt），10pt 字号
        // 第 1..9 页：左侧 13 个汉字（130pt）+ 右侧“第9/12页”（约 41pt）+ 2pt 最小间距 < 175.75pt，不重叠；
        // 第 10 页：右侧变为“第10/12页”（增加一位数字约 5.5pt），总占用超过有效内容宽发生横向碰撞 → 必须在第 10 页准确阻断！
        var tightPageTemplate = new ReportTemplate
        {
            TemplateKey = "digit-transition-check",
            Name = "页码位数跳变碰撞检测",
            Page = new PageSettings
            {
                WidthMm = 90f,
                HeightMm = 120f,
                MarginLeftMm = 14f,
                MarginRightMm = 14f,
                MarginTopMm = 10f,
                MarginBottomMm = 10f,
                FontKey = "cjk-main"
            },
            Footer = new HeaderFooterBand
            {
                LeftText = "{{fixedPrefix}}",
                RightText = "第{page}/{totalPages}页",
                FontSizePt = 10f,
                HeightMm = 8f
            },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-lines",
                    Label = "多页正文",
                    FontSizePt = 10f,
                    TextTemplate = string.Join("\n", Enumerable.Range(1, 210).Select(i => $"行{i:D3}"))
                }
            ]
        };

        // 探测第 1..9 页一位数页码可容纳、而第 10 页两位数页码恰好触发横向重叠的前缀宽度
        int? exactPage10TriggerIndex = null;
        var candidatePrefixes = Enumerable.Range(10, 8)
            .SelectMany(cjkCount => new[] { new string('测', cjkCount), new string('测', cjkCount) + "A" })
            .ToList();
        for (var idx = 0; idx < candidatePrefixes.Count; idx++)
        {
            var probeData = JsonSerializer.SerializeToElement(new { fixedPrefix = candidatePrefixes[idx] });
            var probeRes = renderer.Render(new RenderRequest { Template = tightPageTemplate, Data = probeData });
            if (!probeRes.Success &&
                probeRes.Diagnostics.Any(d =>
                    d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE &&
                    d.BlockId == "page-footer" &&
                    d.ColumnId == "right" &&
                    d.PageNumber == 10))
            {
                exactPage10TriggerIndex = idx;
                break;
            }
        }

        Assert.True(exactPage10TriggerIndex.HasValue, "应能在页码从 9 变为 10 位数变宽时精准在第 10 页捕获页脚横向重叠。");
    }

    [Fact]
    public void BusinessDataContainingPlaceholderTokens_SpecialChars_AndNulls_NeverDoubleParsesOrLeavesRawBraces()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "anti-double-parse",
            Fields =
            [
                new FieldDescriptor { FieldKey = "companyName", Label = "企业名称", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "literalTokenNote", Label = "含占位符文本", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "optionalTag", Label = "可选标签", DataType = FieldDataType.String, Required = false, Nullable = true },
                new FieldDescriptor { FieldKey = "optionalEmpty", Label = "空字符串标签", DataType = FieldDataType.String, Required = false, Nullable = true },
                new FieldDescriptor { FieldKey = "optionalOmitted", Label = "缺省标签", DataType = FieldDataType.String, Required = false, Nullable = true }
            ]
        };

        var template = new ReportTemplate
        {
            TemplateKey = "tpl-anti-double-parse",
            Name = "防二次解析与空值边界",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand
            {
                LeftText = "{{companyName}}{{optionalTag}}",
                RightText = "系统页:{page}/{totalPages}",
                FontSizePt = 8.5f,
                HeightMm = 9f
            },
            Footer = new HeaderFooterBand
            {
                LeftText = "原样:{{literalTokenNote}}{{optionalEmpty}}{{optionalOmitted}}",
                RightText = "P{page}of{totalPages}",
                FontSizePt = 8.5f,
                HeightMm = 9f
            },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-body",
                    Label = "跨两页正文",
                    TextTemplate = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"正文第 {i:D2} 行：用于验证跨页防二次解析。"))
                }
            ]
        };

        var payload = JsonSerializer.SerializeToElement(new
        {
            companyName = "星海科技【A&B】#01",
            literalTokenNote = "字面{page}/{totalPages}/{{companyName}}/{{未闭合",
            optionalTag = (string?)null,
            optionalEmpty = ""
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = payload, Catalog = catalog });
        Assert.True(result.Success, FormatDiagnostics(result.Diagnostics));
        Assert.Equal(2, result.PageCount);

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        for (var p = 1; p <= 2; p++)
        {
            var text = NormalizeText(pdf.GetPage(p).Text);
            // 业务字段中的 {page}、{totalPages}、{{companyName}}、{{未闭合 必须原样输出，绝不被二次替换或报错
            Assert.Contains("星海科技【A&B】#01", text);
            Assert.Contains("原样:字面{page}/{totalPages}/{{companyName}}/{{未闭合", text);
            // 同时真正的模板级系统变量仍然正常替换
            Assert.Contains($"系统页:{p}/2", text);
            Assert.Contains($"P{p}of2", text);
        }
    }

    [Fact]
    public void MultiLine_ChineseAutoWrap_CoordinateBounds_DoNotOverlapInvadeBodyOrCreateBlankPages()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        const float pageHeightMm = 297f;
        const float marginTopMm = 14f;
        const float marginBottomMm = 16f;
        const float headerHeightMm = 16f;
        const float footerHeightMm = 15f;

        var bodyBlocks = new List<ReportBlock>
        {
            new TitleBlock { BlockId = "blk-title", Label = "标题", TextTemplate = "巡检报告版面边界核验", Align = TextAlign.Center },
            new ParagraphBlock
            {
                BlockId = "blk-p1",
                Label = "正文段落",
                TextTemplate = string.Join("\n", Enumerable.Range(1, 32).Select(i => $"巡检记录第 {i:D2} 条：设备运行平稳，温升与振动指标均在受控范围内。"))
            }
        };

        var templateWithBands = new ReportTemplate
        {
            TemplateKey = "band-geometry-check",
            Name = "页眉页脚几何边界核验",
            Page = new PageSettings
            {
                HeightMm = pageHeightMm,
                MarginTopMm = marginTopMm,
                MarginBottomMm = marginBottomMm,
                FontKey = "cjk-main"
            },
            Header = new HeaderFooterBand
            {
                LeftText = "单位：{{orgName}}\n区域：{{zoneName}}",
                CenterText = "{{docTitle}}",
                RightText = "单号：{{inspectNo}}\n版本：{{rev}}",
                FontSizePt = 8.5f,
                HeightMm = headerHeightMm
            },
            Footer = new HeaderFooterBand
            {
                // 单区域中文长文本自动折行（无中/右文本，利用整行有效宽度自动换行）
                LeftText = "说明：{{longFooterNote}}（第 {page}/{totalPages} 页）",
                FontSizePt = 8f,
                HeightMm = footerHeightMm
            },
            Blocks = bodyBlocks
        };

        // 对照模板：把上下页边距设为等价有效内容区（marginTop + headerHeight, marginBottom + footerHeight），不启用页眉页脚
        var equivalentContentTemplate = new ReportTemplate
        {
            TemplateKey = "band-geometry-baseline",
            Name = "等价内容高对照模板",
            Page = new PageSettings
            {
                HeightMm = pageHeightMm,
                MarginTopMm = marginTopMm + headerHeightMm,
                MarginBottomMm = marginBottomMm + footerHeightMm,
                FontKey = "cjk-main"
            },
            Blocks = bodyBlocks
        };

        var data = JsonSerializer.SerializeToElement(new
        {
            orgName = "星桥设施管理有限公司",
            zoneName = "华东智造园区 A 区",
            docTitle = "月度巡检记录单",
            inspectNo = "INS-2026-0318",
            rev = "V2.0",
            longFooterNote = "本巡检报告页脚采用单区域长中文说明以验证自动换行能力：所有检测数据均来自虚构测试环境，打印归档前须由现场巡检员与复核工程师双人签字确认并留存备查"
        });

        var bandResult = renderer.Render(new RenderRequest { Template = templateWithBands, Data = data });
        var baselineResult = renderer.Render(new RenderRequest { Template = equivalentContentTemplate, Data = data });

        Assert.True(bandResult.Success, FormatDiagnostics(bandResult.Diagnostics));
        Assert.True(baselineResult.Success, FormatDiagnostics(baselineResult.Diagnostics));
        // 不会产生异常空白页
        Assert.Equal(1, bandResult.PageCount);
        Assert.Equal(baselineResult.PageCount, bandResult.PageCount);

        using var pdf = PdfDocument.Open(bandResult.PdfBytes!);
        var page = pdf.GetPage(1);
        var letters = page.Letters;
        Assert.NotEmpty(letters);

        // PdfPig 坐标系原点在页面左下角 (0, 0)，向上为 Y 正方向
        var pageHeightPt = pageHeightMm * PointsPerMm;
        var contentTopPdfY = pageHeightPt - (marginTopMm + headerHeightMm) * PointsPerMm;
        var headerTopPdfY = pageHeightPt - marginTopMm * PointsPerMm;
        var contentBottomPdfY = (marginBottomMm + footerHeightMm) * PointsPerMm;
        var footerBottomPdfY = marginBottomMm * PointsPerMm;

        var headerLetters = letters.Where(l => l.StartBaseLine.Y > contentTopPdfY).ToList();
        var footerLetters = letters.Where(l => l.StartBaseLine.Y < contentBottomPdfY).ToList();
        var bodyLetters = letters.Where(l => l.StartBaseLine.Y <= contentTopPdfY && l.StartBaseLine.Y >= contentBottomPdfY).ToList();

        Assert.NotEmpty(headerLetters);
        Assert.NotEmpty(footerLetters);
        Assert.NotEmpty(bodyLetters);

        // 1. 页眉所有字形严格位于页眉带内，绝不越过 contentTopPdfY 侵占正文，也不超出上边距
        var minHeaderBottom = headerLetters.Min(l => l.BoundingBox.Bottom);
        var maxHeaderTop = headerLetters.Max(l => l.BoundingBox.Top);
        var maxBodyTop = bodyLetters.Max(l => l.BoundingBox.Top);
        Assert.True(minHeaderBottom >= contentTopPdfY - 0.5, $"页眉字形下沿 {minHeaderBottom:F2} 越过了正文顶界 {contentTopPdfY:F2}。");
        Assert.True(maxHeaderTop <= headerTopPdfY + 2.0, $"页眉字形上沿 {maxHeaderTop:F2} 超出了页面上边距界 {headerTopPdfY:F2}。");
        Assert.True(minHeaderBottom > maxBodyTop, $"页眉下沿 {minHeaderBottom:F2} 与正文上沿 {maxBodyTop:F2} 发生垂直侵占。");

        // 2. 页脚自动折为多行（至少 2 个不同基线 Y），且严格位于页脚带内，绝不侵占正文下界
        var footerLineClusters = footerLetters
            .Select(l => Math.Round(l.StartBaseLine.Y, 1))
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();
        Assert.True(footerLineClusters.Count >= 2, $"长中文页脚应自动换行产生至少 2 行，实际基线数 {footerLineClusters.Count}。");

        var maxFooterTop = footerLetters.Max(l => l.BoundingBox.Top);
        var minFooterBottom = footerLetters.Min(l => l.BoundingBox.Bottom);
        var minBodyBottom = bodyLetters.Min(l => l.BoundingBox.Bottom);
        Assert.True(maxFooterTop <= contentBottomPdfY + 1.5, $"页脚字形上沿 {maxFooterTop:F2} 越过了正文底界 {contentBottomPdfY:F2}。");
        Assert.True(minFooterBottom >= footerBottomPdfY - 1.0, $"页脚字形下沿 {minFooterBottom:F2} 超出了页面下边距界 {footerBottomPdfY:F2}。");
        Assert.True(minBodyBottom > maxFooterTop, $"正文下沿 {minBodyBottom:F2} 与页脚上沿 {maxFooterTop:F2} 发生垂直侵占。");

        // 3. 页眉首行左、中、右三段 X 区间互不重叠
        var headerFirstRowY = headerLetters.Max(l => l.StartBaseLine.Y);
        var firstRowHeaderLetters = headerLetters
            .Where(l => Math.Abs(l.StartBaseLine.Y - headerFirstRowY) < 1.5)
            .OrderBy(l => l.BoundingBox.Left)
            .ToList();
        for (var i = 0; i < firstRowHeaderLetters.Count - 1; i++)
        {
            Assert.True(
                firstRowHeaderLetters[i].BoundingBox.Right <= firstRowHeaderLetters[i + 1].BoundingBox.Left + 0.8,
                $"页眉首行字符发生横向覆盖：'{firstRowHeaderLetters[i].Value}'({firstRowHeaderLetters[i].BoundingBox.Right:F2}) vs '{firstRowHeaderLetters[i + 1].Value}'({firstRowHeaderLetters[i + 1].BoundingBox.Left:F2})");
        }
    }

    [Fact]
    public void Diagnostics_AccuratelyDistinguishHeaderOrFooter_LeftCenterRight_FieldKey_AndPageNumber()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        registry.RegisterFontFromFiles("latin-only", TestFontFixture.ResolveLatinOnlyFontPath());
        var renderer = new ReportRenderer(registry);

        var catalog = CreatePurchaseCatalog();
        var validData = CreatePurchaseDataset(
            companyName: "测试企业",
            reportTitle: "测试单据",
            documentNo: "DOC-01",
            classification: "公开",
            revision: "V1",
            totalAmount: 100m,
            itemPrefix: "IT",
            itemCount: 2);

        // 1. 不存在的业务字段（页眉右侧）→ Schema 阶段 MISSING_REQUIRED_FIELD，带 page-header + right + nonExistentField
        var missingFieldTpl = CreateMinimalBandTemplate(
            header: new HeaderFooterBand { RightText = "编号：{{nonExistentField}}" });
        var missingFieldRes = renderer.Render(new RenderRequest { Template = missingFieldTpl, Data = validData, Catalog = catalog });
        Assert.False(missingFieldRes.Success);
        Assert.Null(missingFieldRes.PdfBytes);
        Assert.Contains(missingFieldRes.Diagnostics, d =>
            d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "page-header" &&
            d.ColumnId == "right" &&
            d.FieldKey == "nonExistentField");

        // 2. 集合字段误绑定（页脚左侧绑定集合 items 及 items.itemCode）→ FIELD_TYPE_MISMATCH，带 page-footer + left + fieldKey
        foreach (var badCollectionField in new[] { "items", "items.itemCode" })
        {
            var colBindTpl = CreateMinimalBandTemplate(
                footer: new HeaderFooterBand { LeftText = $"明细：{{{{{badCollectionField}}}}}" });
            var colBindRes = renderer.Render(new RenderRequest { Template = colBindTpl, Data = validData, Catalog = catalog });
            Assert.False(colBindRes.Success);
            Assert.Null(colBindRes.PdfBytes);
            Assert.Contains(colBindRes.Diagnostics, d =>
                d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH &&
                d.BlockId == "page-footer" &&
                d.ColumnId == "left" &&
                d.FieldKey == badCollectionField);
        }

        // 3. 无 Catalog 时运行时传入数组/对象到页眉中间 → Binding 阶段 FIELD_TYPE_MISMATCH，带 page-header + center + fieldKey
        var runtimeTypeTpl = CreateMinimalBandTemplate(
            header: new HeaderFooterBand { CenterText = "{{badArrayField}}" });
        var runtimeTypeRes = renderer.Render(new RenderRequest
        {
            Template = runtimeTypeTpl,
            Data = JsonSerializer.SerializeToElement(new { badArrayField = new[] { 1, 2, 3 } })
        });
        Assert.False(runtimeTypeRes.Success);
        Assert.Null(runtimeTypeRes.PdfBytes);
        Assert.Contains(runtimeTypeRes.Diagnostics, d =>
            d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH &&
            d.Stage == RenderStage.Binding &&
            d.BlockId == "page-header" &&
            d.ColumnId == "center" &&
            d.FieldKey == "badArrayField");

        // 4. 缺失必填运行时数据（五态语义中的空字符串 ""、null、属性缺省）→ Binding 阶段 MISSING_REQUIRED_FIELD
        var missingRequiredPayloads = new[]
        {
            JsonSerializer.SerializeToElement(new
            {
                companyName = "测试企业",
                reportTitle = "测试单据",
                documentNo = "",
                classification = "公开",
                revision = "V1",
                totalAmount = 100,
                groups = Array.Empty<object>(),
                items = Array.Empty<object>()
            }),
            JsonSerializer.SerializeToElement(new
            {
                companyName = "测试企业",
                reportTitle = "测试单据",
                documentNo = (string?)null,
                classification = "公开",
                revision = "V1",
                totalAmount = 100,
                groups = Array.Empty<object>(),
                items = Array.Empty<object>()
            }),
            JsonSerializer.SerializeToElement(new
            {
                companyName = "测试企业",
                reportTitle = "测试单据",
                classification = "公开",
                revision = "V1",
                totalAmount = 100,
                groups = Array.Empty<object>(),
                items = Array.Empty<object>()
            })
        };
        var reqTpl = CreateMinimalBandTemplate(
            header: new HeaderFooterBand { RightText = "文件编号：{{documentNo}}" });
        foreach (var missingPayload in missingRequiredPayloads)
        {
            var reqRes = renderer.Render(new RenderRequest { Template = reqTpl, Data = missingPayload, Catalog = catalog });
            Assert.False(reqRes.Success);
            Assert.Null(reqRes.PdfBytes);
            Assert.Contains(reqRes.Diagnostics, d =>
                d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
                d.Stage == RenderStage.Binding &&
                d.BlockId == "page-header" &&
                d.ColumnId == "right" &&
                d.FieldKey == "documentNo");
        }

        // 5. 非法占位符语法（未闭合、多余右括号、空占位符、行序号系统变量、非法字符）→ INVALID_SCHEMA，绝不静默保留原样输出
        var syntaxCases = new (bool IsHeader, string ColumnId, HeaderFooterBand Band)[]
        {
            (true, "left", new HeaderFooterBand { LeftText = "前缀{{unclosed" }),
            (true, "center", new HeaderFooterBand { CenterText = "多余}}后缀" }),
            (true, "right", new HeaderFooterBand { RightText = "空{{}}字段" }),
            (false, "left", new HeaderFooterBand { LeftText = "禁止行号{{@rowNumber}}" }),
            (false, "right", new HeaderFooterBand { RightText = "非法字符{{bad key!}}" })
        };

        foreach (var (isHeader, expectedCol, band) in syntaxCases)
        {
            var badSyntaxTpl = CreateMinimalBandTemplate(
                header: isHeader ? band : null,
                footer: isHeader ? null : band);
            var badSyntaxRes = renderer.Render(new RenderRequest { Template = badSyntaxTpl, Data = validData });
            Assert.False(badSyntaxRes.Success);
            Assert.Null(badSyntaxRes.PdfBytes);
            var expectedBlockId = isHeader ? "page-header" : "page-footer";
            Assert.Contains(badSyntaxRes.Diagnostics, d =>
                d.Code == DiagnosticCode.INVALID_SCHEMA &&
                d.BlockId == expectedBlockId &&
                d.ColumnId == expectedCol);
        }

        // 6. 不可用字形（纯西文字体渲染含中文动态字段的页脚中间）→ MISSING_FONT_GLYPH，带 page-footer + center + PageNumber=1
        var latinTpl = new ReportTemplate
        {
            TemplateKey = "latin-band-glyph",
            Name = "Band Glyph Check",
            Page = new PageSettings { FontKey = "latin-only" },
            Footer = new HeaderFooterBand { CenterText = "Dept: {{cnName}}", HeightMm = 8f },
            Blocks = [new TitleBlock { BlockId = "blk-t", Label = "Title", TextTemplate = "Report" }]
        };
        var glyphRes = renderer.Render(new RenderRequest
        {
            Template = latinTpl,
            Data = JsonSerializer.SerializeToElement(new { cnName = "质量管理部" })
        });
        Assert.False(glyphRes.Success);
        Assert.Null(glyphRes.PdfBytes);
        Assert.Contains(glyphRes.Diagnostics, d =>
            d.Code == DiagnosticCode.MISSING_FONT_GLYPH &&
            d.BlockId == "page-footer" &&
            d.ColumnId == "center" &&
            d.PageNumber == 1);

        // 7. 动态多行文字超出配置高度（页眉左侧动态字段含 3 行文本，但页眉高度仅 6mm）→ BLOCK_OVERFLOW_PAGE，带 page-header + left + PageNumber=1
        var tallHeaderTpl = CreateMinimalBandTemplate(
            header: new HeaderFooterBand { LeftText = "{{multiLineOrg}}", FontSizePt = 9f, HeightMm = 6f });
        var tallHeaderRes = renderer.Render(new RenderRequest
        {
            Template = tallHeaderTpl,
            Data = JsonSerializer.SerializeToElement(new { multiLineOrg = "第一行公司名称\n第二行事业部名称\n第三行工厂车间名称" })
        });
        Assert.False(tallHeaderRes.Success);
        Assert.Null(tallHeaderRes.PdfBytes);
        Assert.Contains(tallHeaderRes.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE &&
            d.BlockId == "page-header" &&
            d.ColumnId == "left" &&
            d.PageNumber == 1);

        // 8. 三个区域内容过长互相重叠（页眉左、中、右同处第 1 行碰撞）→ BLOCK_OVERFLOW_PAGE，带 page-header + columnId + PageNumber=1
        var overlapTpl = CreateMinimalBandTemplate(
            header: new HeaderFooterBand
            {
                LeftText = "{{longLeft}}",
                CenterText = "{{longCenter}}",
                RightText = "{{longRight}}",
                FontSizePt = 9f,
                HeightMm = 9f
            });
        var overlapRes = renderer.Render(new RenderRequest
        {
            Template = overlapTpl,
            Data = JsonSerializer.SerializeToElement(new
            {
                longLeft = new string('左', 24),
                longCenter = new string('中', 24),
                longRight = new string('右', 24)
            })
        });
        Assert.False(overlapRes.Success);
        Assert.Null(overlapRes.PdfBytes);
        Assert.Contains(overlapRes.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE &&
            d.BlockId == "page-header" &&
            (d.ColumnId == "center" || d.ColumnId == "right") &&
            d.PageNumber == 1);
    }

    private static ReportTemplate CreateMinimalBandTemplate(HeaderFooterBand? header = null, HeaderFooterBand? footer = null)
    {
        return new ReportTemplate
        {
            TemplateKey = "minimal-band-test",
            Name = "页眉页脚诊断验证",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = header,
            Footer = footer,
            Blocks =
            [
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "测试正文" }
            ]
        };
    }

    private static DataCatalog CreatePurchaseCatalog()
    {
        return new DataCatalog
        {
            CatalogKey = "dynamic-band-po",
            Fields =
            [
                new FieldDescriptor { FieldKey = "companyName", Label = "公司名称", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "reportTitle", Label = "报表标题", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "documentNo", Label = "单据编号", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "classification", Label = "密级", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "revision", Label = "版本号", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "totalAmount", Label = "采购总额", DataType = FieldDataType.Number, Decimals = 2, Required = true },
                new FieldDescriptor
                {
                    FieldKey = "groups",
                    Label = "交付批次",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "batchNo", Label = "批次号", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "companyName", Label = "子级同名字段", DataType = FieldDataType.String },
                        new FieldDescriptor { FieldKey = "note", Label = "批次说明", DataType = FieldDataType.String }
                    ]
                },
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "采购明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "itemCode", Label = "物料编码", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "itemName", Label = "物料名称", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "qty", Label = "数量", DataType = FieldDataType.Number, Decimals = 0, Required = true },
                        new FieldDescriptor { FieldKey = "amount", Label = "金额", DataType = FieldDataType.Number, Decimals = 2, Required = true }
                    ]
                }
            ]
        };
    }

    private static ReportTemplate CreateDynamicBandPurchaseTemplate()
    {
        return new ReportTemplate
        {
            SchemaVersion = "1.0",
            TemplateKey = "po-dynamic-header-footer",
            Name = "动态页眉页脚采购单样板",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand
            {
                LeftText = "{{companyName}}",
                CenterText = "{{reportTitle}}",
                RightText = "文件编号：{{documentNo}}",
                FontSizePt = 8.5f,
                HeightMm = 9f
            },
            Footer = new HeaderFooterBand
            {
                LeftText = "{{classification}}｜总额：{{totalAmount}}",
                CenterText = "第 {page} 页，共 {totalPages} 页",
                RightText = "版本：{{revision}}",
                FontSizePt = 8.5f,
                HeightMm = 8.5f
            },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-title", Label = "主标题", TextTemplate = "{{companyName}} · {{reportTitle}}" },
                new GroupBlock
                {
                    BlockId = "blk-batch-group",
                    Label = "交付批次说明",
                    DatasetKey = "groups",
                    GroupKeyField = "batchNo",
                    HeaderTemplate = "批次 {{batchNo}}",
                    Children =
                    [
                        new ParagraphBlock { BlockId = "blk-batch-note", Label = "批次备注", TextTemplate = "{{note}}（子级名：{{companyName}}）", FontSizePt = 9f }
                    ]
                },
                new TableBlock
                {
                    BlockId = "blk-items",
                    Label = "采购明细",
                    DatasetKey = "items",
                    RowKeyField = "itemCode",
                    RepeatHeaderOnPages = true,
                    KeepHeaderWithFirstRow = true,
                    Columns =
                    [
                        new TableColumn { ColumnId = "col-seq", HeaderText = "序号", FieldKey = "@rowNumber", WidthWeight = 0.8f, Align = TextAlign.Center },
                        new TableColumn { ColumnId = "col-code", HeaderText = "物料编码", FieldKey = "itemCode", WidthWeight = 1.6f, Required = true },
                        new TableColumn { ColumnId = "col-name", HeaderText = "物料名称", FieldKey = "itemName", WidthWeight = 3.2f, Required = true },
                        new TableColumn { ColumnId = "col-qty", HeaderText = "数量", FieldKey = "qty", WidthWeight = 1.0f, Align = TextAlign.Right, Required = true },
                        new TableColumn { ColumnId = "col-amt", HeaderText = "金额", FieldKey = "amount", WidthWeight = 1.4f, Align = TextAlign.Right, Required = true }
                    ]
                }
            ]
        };
    }

    private static JsonElement CreatePurchaseDataset(
        string companyName,
        string reportTitle,
        string documentNo,
        string classification,
        string revision,
        decimal totalAmount,
        string itemPrefix,
        int itemCount)
    {
        var groups = new[]
        {
            new
            {
                batchNo = "B-01",
                companyName = "子级局部干扰公司名（不应出现在页眉）",
                note = "首批交付至中心自动化立体仓"
            }
        };

        var items = Enumerable.Range(1, itemCount).Select(i => new
        {
            itemCode = $"{itemPrefix}-{i:D3}",
            itemName = $"虚构通用工业组件规格 #{i:D3}",
            qty = (i % 12) + 1,
            amount = Math.Round(125.4m * ((i % 9) + 1), 2)
        }).ToList();

        return JsonSerializer.SerializeToElement(new
        {
            companyName,
            reportTitle,
            documentNo,
            classification,
            revision,
            totalAmount,
            groups,
            items
        });
    }

    private static void VerifyDynamicPurchasePdf(
        byte[] pdfBytes,
        string expectedCompany,
        string expectedTitle,
        string expectedDocNo,
        string expectedClassification,
        string expectedRevision,
        string expectedFormattedAmount,
        string forbiddenOtherCompany,
        string itemPrefix,
        int itemCount)
    {
        using var pdf = PdfDocument.Open(pdfBytes);
        var totalPages = pdf.NumberOfPages;
        var pageTexts = Enumerable.Range(1, totalPages).Select(p => NormalizeText(pdf.GetPage(p).Text)).ToList();

        for (var p = 0; p < totalPages; p++)
        {
            var text = pageTexts[p];
            Assert.Contains(NormalizeText(expectedCompany), text);
            Assert.Contains(NormalizeText(expectedTitle), text);
            Assert.Contains(NormalizeText($"文件编号：{expectedDocNo}"), text);
            Assert.Contains(NormalizeText($"{expectedClassification}｜总额：{expectedFormattedAmount}"), text);
            Assert.Contains($"第{p + 1}页，共{totalPages}页", text);
            Assert.Contains(NormalizeText($"版本：{expectedRevision}"), text);
            Assert.DoesNotContain(NormalizeText(forbiddenOtherCompany), text);
            Assert.DoesNotContain("{{", text);

            // 非第 1 页的正文不含分组子项，但页眉仍必须绑定根级 expectedCompany，而非子级干扰值
            if (p > 0)
            {
                Assert.DoesNotContain("子级局部干扰公司名", text);
            }
        }

        var fullText = string.Concat(pageTexts);
        var cursor = 0;
        for (var i = 1; i <= itemCount; i++)
        {
            var code = $"{itemPrefix}-{i:D3}";
            var idx = fullText.IndexOf(code, cursor, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"缺少明细编号 '{code}' 或顺序错乱。");
            cursor = idx + code.Length;
        }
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

    private static string NormalizeText(string text) =>
        WhitespaceRegex().Replace(text, string.Empty);

    private static string FormatDiagnostics(IReadOnlyList<RenderDiagnostic> diagnostics) =>
        string.Join("; ", diagnostics.Select(d => $"[{d.Severity}/{d.Code}/{d.Stage}] {d.BlockId}:{d.ColumnId}:{d.FieldKey}@p{d.PageNumber} - {d.Message}"));

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();
}
