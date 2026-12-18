using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;
using Xunit.Abstractions;

namespace TenonReport.Engine.Tests;

public sealed partial class SignatureAndWatermarkTests
{
    private readonly ITestOutputHelper _output;

    public SignatureAndWatermarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Plan26Chapters_91RiskItems_OverOnePageLongText_ThreePdfVariants_FullVerification()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var template = CreatePlan26ChaptersTemplate();
        var catalog = CreatePlan26Catalog();
        Assert.DoesNotContain(ReportRenderer.ValidateTemplate(template, catalog), d => d.Severity == DiagnosticSeverity.Error);

        // 1. 草稿数据：签署区全留白
        var draftData = CreatePlan26Data(
            organizationName: "星河重工装备技术有限公司",
            docNo: "PLAN-2026-026-D",
            docRevision: "V0.9",
            securityLevel: "内部草稿",
            usageBadge: "用途：内部编制核对",
            usageNotice: "当前用途：内部编制草稿（未定稿，不得作为正式签署依据）。",
            signNotice: "签署声明：本文件为草稿版本，待定稿后由双方按权限签署。",
            includeInternalSigners: false);

        var draftWatermark = new PageWatermarkOptions
        {
            Text = "草稿 · 仅供内部核对",
            FontSizePt = 40f,
            AngleDegrees = -35f,
            Opacity = 0.14f,
            ColorHex = "#6B7280"
        };

        var draftWithWatermark = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = draftData,
            Catalog = catalog,
            Watermark = draftWatermark
        });
        var draftWithoutWatermark = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = draftData,
            Catalog = catalog,
            Watermark = null
        });

        Assert.True(draftWithWatermark.Success, FormatDiagnostics(draftWithWatermark.Diagnostics));
        Assert.True(draftWithoutWatermark.Success, FormatDiagnostics(draftWithoutWatermark.Diagnostics));
        Assert.NotNull(draftWithWatermark.PdfBytes);
        Assert.NotNull(draftWithoutWatermark.PdfBytes);

        // 开关水印不影响页数与正文每一页的布局和文本
        Assert.Equal(draftWithoutWatermark.PageCount, draftWithWatermark.PageCount);
        Assert.True(draftWithWatermark.PageCount >= 6, $"26 章节含 91 条明细与跨整页长文应至少 6 页，实际 {draftWithWatermark.PageCount} 页。");
        AssertSameBodyTextAcrossWatermarkToggle(draftWithoutWatermark.PdfBytes!, draftWithWatermark.PdfBytes!, "草稿·仅供内部核对");

        // 2. 协作方签署样张：无草稿水印，有用途提示，保留顶部手签与右侧外部手签位置及左侧内部留白
        var externalSignData = CreatePlan26Data(
            organizationName: "星河重工装备技术有限公司",
            docNo: "PLAN-2026-026-S",
            docRevision: "V1.0",
            securityLevel: "受控外发",
            usageBadge: "用途：外部协作方签署",
            usageNotice: "当前用途：发往外部协作方核对并手写签署（内部审批栏位暂留白）。",
            signNotice: "签署声明：请外部协作方确认第 1 至 26 章及 91 项措施后在右侧手写签章。",
            includeInternalSigners: false);
        var externalSignResult = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = externalSignData,
            Catalog = catalog,
            Watermark = null
        });
        Assert.True(externalSignResult.Success, FormatDiagnostics(externalSignResult.Diagnostics));
        Assert.NotNull(externalSignResult.PdfBytes);

        // 3. 内部批准样张：无草稿水印，左侧多人姓名、部门与日期成对，无节点留白，保留右侧外部手签留白
        var internalApprovedData = CreatePlan26Data(
            organizationName: "星河重工装备技术有限公司",
            docNo: "PLAN-2026-026-A",
            docRevision: "V1.2",
            securityLevel: "受控归档",
            usageBadge: "用途：内部批准归档",
            usageNotice: "当前用途：内部批准归档文本（左侧展示内部批准记录，右侧保留外部手签位置）。",
            signNotice: "签署声明：经内部各节点审核批准，以下签署信息按真实审批记录生成。",
            includeInternalSigners: true);
        var internalApprovedResult = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = internalApprovedData,
            Catalog = catalog,
            Watermark = null
        });
        Assert.True(internalApprovedResult.Success, FormatDiagnostics(internalApprovedResult.Diagnostics));
        Assert.NotNull(internalApprovedResult.PdfBytes);

        // 写出带水印与无水印对照等四份 PDF 样张到已被 .gitignore 忽略的 TestResults/acceptance-samples 目录
        var sampleDir = ResolveAcceptanceSampleDirectory();
        var draftPath = Path.Combine(sampleDir, "plan-draft-watermarked.pdf");
        var draftNoWmPath = Path.Combine(sampleDir, "plan-draft-unwatermarked.pdf");
        var vendorPath = Path.Combine(sampleDir, "plan-vendor-sign.pdf");
        var internalPath = Path.Combine(sampleDir, "plan-internal-approved.pdf");

        File.WriteAllBytes(draftPath, draftWithWatermark.PdfBytes!);
        File.WriteAllBytes(draftNoWmPath, draftWithoutWatermark.PdfBytes!);
        File.WriteAllBytes(vendorPath, externalSignResult.PdfBytes!);
        File.WriteAllBytes(internalPath, internalApprovedResult.PdfBytes!);

        _output.WriteLine($"草稿样张（带水印）: {draftPath} ({draftWithWatermark.PageCount} 页, {draftWithWatermark.PdfBytes!.Length:N0} B)");
        _output.WriteLine($"草稿样张（无水印对照）: {draftNoWmPath} ({draftWithoutWatermark.PageCount} 页, {draftWithoutWatermark.PdfBytes!.Length:N0} B)");
        _output.WriteLine($"协作方签署样张: {vendorPath} ({externalSignResult.PageCount} 页, {externalSignResult.PdfBytes!.Length:N0} B)");
        _output.WriteLine($"内部批准样张: {internalPath} ({internalApprovedResult.PageCount} 页, {internalApprovedResult.PdfBytes!.Length:N0} B)");

        VerifyPlanPdfContent(
            draftWithWatermark.PdfBytes!,
            expectDraftWatermark: true,
            expectInternalSigners: false,
            expectedOrganization: "星河重工装备技术有限公司",
            expectedDocNo: "PLAN-2026-026-D",
            expectedDocRevision: "V0.9",
            expectedSecurityLevel: "内部草稿",
            expectedUsageBadge: "用途：内部编制核对",
            expectedUsagePrefix: "当前用途：内部编制草稿");
        VerifyPlanPdfContent(
            draftWithoutWatermark.PdfBytes!,
            expectDraftWatermark: false,
            expectInternalSigners: false,
            expectedOrganization: "星河重工装备技术有限公司",
            expectedDocNo: "PLAN-2026-026-D",
            expectedDocRevision: "V0.9",
            expectedSecurityLevel: "内部草稿",
            expectedUsageBadge: "用途：内部编制核对",
            expectedUsagePrefix: "当前用途：内部编制草稿");
        VerifyPlanPdfContent(
            externalSignResult.PdfBytes!,
            expectDraftWatermark: false,
            expectInternalSigners: false,
            expectedOrganization: "星河重工装备技术有限公司",
            expectedDocNo: "PLAN-2026-026-S",
            expectedDocRevision: "V1.0",
            expectedSecurityLevel: "受控外发",
            expectedUsageBadge: "用途：外部协作方签署",
            expectedUsagePrefix: "当前用途：发往外部协作方核对并手写签署（内部审批栏位暂留白）。");
        VerifyPlanPdfContent(
            internalApprovedResult.PdfBytes!,
            expectDraftWatermark: false,
            expectInternalSigners: true,
            expectedOrganization: "星河重工装备技术有限公司",
            expectedDocNo: "PLAN-2026-026-A",
            expectedDocRevision: "V1.2",
            expectedSecurityLevel: "受控归档",
            expectedUsageBadge: "用途：内部批准归档",
            expectedUsagePrefix: "当前用途：内部批准归档文本");
    }

    [Fact]
    public void Watermark_ValidationAndGlyphBlocking_Works()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        registry.RegisterFontFromFiles("latin-only", TestFontFixture.ResolveLatinOnlyFontPath());
        var renderer = new ReportRenderer(registry);

        var simpleTemplate = new ReportTemplate
        {
            TemplateKey = "wm-test",
            Name = "水印校验样板",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new TitleBlock { BlockId = "t1", Label = "标题", TextTemplate = "测试文档" }
            ]
        };
        var emptyData = JsonSerializer.SerializeToElement(new { });

        var invalidCases = new[]
        {
            new PageWatermarkOptions { Text = "   " },
            new PageWatermarkOptions { Text = "草稿", FontSizePt = 0f },
            new PageWatermarkOptions { Text = "草稿", Opacity = 0f },
            new PageWatermarkOptions { Text = "草稿", Opacity = 1.2f },
            new PageWatermarkOptions { Text = "草稿", AngleDegrees = float.NaN },
            new PageWatermarkOptions { Text = "草稿", ColorHex = "not-a-color" }
        };

        foreach (var bad in invalidCases)
        {
            var res = renderer.Render(new RenderRequest { Template = simpleTemplate, Data = emptyData, Watermark = bad });
            Assert.False(res.Success);
            Assert.Null(res.PdfBytes);
            Assert.Contains(res.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "page-watermark");
        }

        // 纯西文字体配置中文水印 → MISSING_FONT_GLYPH
        var latinTpl = simpleTemplate with
        {
            Page = new PageSettings { FontKey = "latin-only" },
            Blocks = [new TitleBlock { BlockId = "t1", Label = "Title", TextTemplate = "English Header" }]
        };
        var missingGlyphRes = renderer.Render(new RenderRequest
        {
            Template = latinTpl,
            Data = emptyData,
            Watermark = new PageWatermarkOptions { Text = "受控水印" }
        });
        Assert.False(missingGlyphRes.Success);
        Assert.Null(missingGlyphRes.PdfBytes);
        Assert.Contains(missingGlyphRes.Diagnostics, d => d.Code == DiagnosticCode.MISSING_FONT_GLYPH && d.BlockId == "page-watermark");

        // 仅出现在水印中的汉字也必须进入字体子集并可完整提取；RepeatTile=true 不改变页数
        var plainRes = renderer.Render(new RenderRequest { Template = simpleTemplate, Data = emptyData });
        var tiledRes = renderer.Render(new RenderRequest
        {
            Template = simpleTemplate,
            Data = emptyData,
            Watermark = new PageWatermarkOptions { Text = "内部审阅专用", RepeatTile = true, Opacity = 0.12f }
        });
        Assert.True(plainRes.Success);
        Assert.True(tiledRes.Success, FormatDiagnostics(tiledRes.Diagnostics));
        Assert.Equal(plainRes.PageCount, tiledRes.PageCount);

        using var pdf = PdfDocument.Open(tiledRes.PdfBytes!);
        var pageText = NormalizeText(pdf.GetPage(1).Text);
        var firstIdx = pageText.IndexOf("内部审阅专用", StringComparison.Ordinal);
        var secondIdx = firstIdx >= 0 ? pageText.IndexOf("内部审阅专用", firstIdx + 1, StringComparison.Ordinal) : -1;
        Assert.True(secondIdx > firstIdx, $"RepeatTile=true 应在单页多次提取到水印文本：{pageText}");
    }

    [Fact]
    public void CompositeSignature_MovesWholeBlockToNextPage_AndBlocksOverflow()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        // 先放 42 行段落（占约 208 mm，A4 有效高 267 mm 仅余约 59 mm），确保约 70 mm 的组合签署区放不下当前页后整体移到第 2 页
        var fillerLines = string.Join("\n", Enumerable.Range(1, 42).Select(i => $"正文占用行 {i:D2}：用于测试组合签署区空间不足时整体换页。"));
        var moveTemplate = new ReportTemplate
        {
            TemplateKey = "sig-move-test",
            Name = "组合签署区换页测试",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new ParagraphBlock { BlockId = "blk-filler", Label = "正文", TextTemplate = fillerLines },
                new SignatureGridBlock
                {
                    BlockId = "blk-composite-sign",
                    Label = "末页组合签署区",
                    LayoutMode = SignatureLayoutMode.SplitColumns,
                    KeepTogether = KeepTogetherMode.Required,
                    LeftColumnWeight = 6f,
                    RightColumnWeight = 4f,
                    LeftColumns = 2,
                    RightColumns = 1,
                    HeaderTextTemplate = "顶部签署声明：双方核对无误后签字确认。",
                    Slots =
                    [
                        new SignatureSlot { SlotId = "top-1", RoleTitle = "顶部手签", Placement = SignatureSlotPlacement.Top, BlankHint = "手签留白", MinHeightMm = 14f },
                        new SignatureSlot { SlotId = "l1", RoleTitle = "左栏-1", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "l2", RoleTitle = "左栏-2", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "l3", RoleTitle = "左栏-3", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "l4", RoleTitle = "左栏-4", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "l5", RoleTitle = "左栏-5", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "l6", RoleTitle = "左栏-6", Placement = SignatureSlotPlacement.Left, BlankHint = "留白", MinHeightMm = 16f },
                        new SignatureSlot { SlotId = "r1", RoleTitle = "右栏-1", Placement = SignatureSlotPlacement.Right, BlankHint = "留白", MinHeightMm = 24f },
                        new SignatureSlot { SlotId = "r2", RoleTitle = "右栏-2", Placement = SignatureSlotPlacement.Right, BlankHint = "留白", MinHeightMm = 24f }
                    ]
                }
            ]
        };

        var moveResult = renderer.Render(new RenderRequest
        {
            Template = moveTemplate,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.True(moveResult.Success, FormatDiagnostics(moveResult.Diagnostics));
        Assert.Equal(2, moveResult.PageCount);

        using (var pdf = PdfDocument.Open(moveResult.PdfBytes!))
        {
            var p1 = NormalizeText(pdf.GetPage(1).Text);
            var p2 = NormalizeText(pdf.GetPage(2).Text);
            Assert.DoesNotContain("顶部签署声明", p1);
            Assert.DoesNotContain("右栏-2", p1);
            foreach (var expected in new[] { "顶部签署声明", "顶部手签", "左栏-1", "左栏-6", "右栏-1", "右栏-2" })
            {
                Assert.Contains(expected, p2);
            }
        }

        // 超高组合签署区（左栏 6 个大高度格超过单页有效高度 267mm）必须返回 BLOCK_OVERFLOW_PAGE 并阻断，不可裁切或漏项
        var overflowTemplate = moveTemplate with
        {
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-composite-sign",
                    Label = "超高组合签署区",
                    LayoutMode = SignatureLayoutMode.SplitColumns,
                    KeepTogether = KeepTogetherMode.Required,
                    LeftColumnWeight = 6f,
                    RightColumnWeight = 4f,
                    LeftColumns = 1,
                    RightColumns = 1,
                    Slots = Enumerable.Range(1, 6).Select(i => new SignatureSlot
                    {
                        SlotId = $"ov-l{i}",
                        RoleTitle = $"左栏第{i}项",
                        Placement = SignatureSlotPlacement.Left,
                        MinHeightMm = 52f
                    }).Concat([
                        new SignatureSlot { SlotId = "ov-r1", RoleTitle = "右栏第1项", Placement = SignatureSlotPlacement.Right, MinHeightMm = 40f }
                    ]).ToList()
                }
            ]
        };

        var overflowRes = renderer.Render(new RenderRequest
        {
            Template = overflowTemplate,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.False(overflowRes.Success);
        Assert.Null(overflowRes.PdfBytes);
        Assert.Contains(overflowRes.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE &&
            d.BlockId == "blk-composite-sign");
    }

    [Fact]
    public void MultiSigner_ValidationAndEdgeCases()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var catalog = new DataCatalog
        {
            CatalogKey = "signer-check",
            Fields =
            [
                new FieldDescriptor { FieldKey = "singleName", Label = "单人姓名", DataType = FieldDataType.String },
                new FieldDescriptor
                {
                    FieldKey = "approvers",
                    Label = "审批集合",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "name", Label = "姓名", DataType = FieldDataType.String },
                        new FieldDescriptor { FieldKey = "department", Label = "部门", DataType = FieldDataType.String },
                        new FieldDescriptor { FieldKey = "date", Label = "日期", DataType = FieldDataType.Date }
                    ]
                }
            ]
        };

        // 1. 同时配置 EntriesFieldKey 与 NameFieldKey → INVALID_SCHEMA
        var conflictTpl = new ReportTemplate
        {
            TemplateKey = "conflict-sig",
            Name = "冲突绑定",
            Page = new PageSettings { FontKey = "cjk-main" },
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-s",
                    Label = "签署区",
                    Slots =
                    [
                        new SignatureSlot
                        {
                            SlotId = "slot-1",
                            RoleTitle = "审批",
                            NameFieldKey = "singleName",
                            EntriesFieldKey = "approvers"
                        }
                    ]
                }
            ]
        };
        Assert.Contains(ReportRenderer.ValidateTemplate(conflictTpl, catalog),
            d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-s" && d.ColumnId == "slot-1");

        // 2. 集合字段不存在 / 类型非集合 → 目录校验阻断
        var missingColTpl = conflictTpl with
        {
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-s",
                    Label = "签署区",
                    Slots = [new SignatureSlot { SlotId = "slot-1", RoleTitle = "审批", EntriesFieldKey = "nonExistent" }]
                }
            ]
        };
        Assert.Contains(ReportRenderer.ValidateTemplate(missingColTpl, catalog),
            d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD && d.BlockId == "blk-s" && d.ColumnId == "slot-1");

        var wrongTypeTpl = conflictTpl with
        {
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-s",
                    Label = "签署区",
                    Slots = [new SignatureSlot { SlotId = "slot-1", RoleTitle = "审批", EntriesFieldKey = "singleName" }]
                }
            ]
        };
        Assert.Contains(ReportRenderer.ValidateTemplate(wrongTypeTpl, catalog),
            d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.BlockId == "blk-s" && d.ColumnId == "slot-1");

        // 3. 运行时非数组阻断；缺失 / null / [] 均正常留白出件
        var validMultiTpl = conflictTpl with
        {
            Blocks =
            [
                new SignatureGridBlock
                {
                    BlockId = "blk-s",
                    Label = "签署区",
                    Columns = 1,
                    Slots =
                    [
                        new SignatureSlot
                        {
                            SlotId = "slot-1",
                            RoleTitle = "审批",
                            EntriesFieldKey = "approvers",
                            EntryDepartmentField = "department",
                            BlankHint = "（暂无签署节点）"
                        }
                    ]
                }
            ]
        };

        var badRuntime = renderer.Render(new RenderRequest
        {
            Template = validMultiTpl,
            Catalog = catalog,
            Data = JsonSerializer.SerializeToElement(new { approvers = "not-an-array" })
        });
        Assert.False(badRuntime.Success);
        Assert.Contains(badRuntime.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.BlockId == "blk-s" && d.ColumnId == "slot-1");

        foreach (var blankPayload in new[]
        {
            JsonSerializer.SerializeToElement(new { }),
            JsonSerializer.SerializeToElement(new { approvers = (object?)null }),
            JsonSerializer.SerializeToElement(new { approvers = Array.Empty<object>() })
        })
        {
            var blankRes = renderer.Render(new RenderRequest { Template = validMultiTpl, Catalog = catalog, Data = blankPayload });
            Assert.True(blankRes.Success, FormatDiagnostics(blankRes.Diagnostics));
            using var pdf = PdfDocument.Open(blankRes.PdfBytes!);
            Assert.Contains("（暂无签署节点）", NormalizeText(pdf.GetPage(1).Text));
        }
    }

    [Fact]
    public void LegacySignatureGridTemplate_DeserializesAndRendersUnchanged()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        // 仅含旧版属性（无 layoutMode / headerTextTemplate / entriesFieldKey / placement 等新字段）的 JSON
        const string legacyJson = """
            {
              "schemaVersion": "1.0",
              "templateKey": "legacy-sig-v1",
              "name": "旧版签字网格模板",
              "page": {
                "widthMm": 210,
                "heightMm": 297,
                "orientation": "portrait",
                "marginTopMm": 14,
                "marginRightMm": 14,
                "marginBottomMm": 16,
                "marginLeftMm": 14,
                "fontKey": "cjk-main"
              },
              "blocks": [
                {
                  "kind": "title",
                  "blockId": "blk-title",
                  "label": "标题",
                  "textTemplate": "旧版单据",
                  "fontSizePt": 16,
                  "bold": true,
                  "align": "center",
                  "keepWithNext": true
                },
                {
                  "kind": "signatureGrid",
                  "blockId": "blk-sign",
                  "label": "签字区",
                  "columns": 2,
                  "fontSizePt": 9.5,
                  "keepTogether": "required",
                  "slots": [
                    { "slotId": "s1", "roleTitle": "经办人", "nameFieldKey": "handler", "dateFieldKey": "signDate", "minHeightMm": 24 },
                    { "slotId": "s2", "roleTitle": "复核人", "nameFieldKey": "checker", "dateFieldKey": "signDate", "minHeightMm": 24 }
                  ]
                }
              ]
            }
            """;

        var restored = TenonJson.DeserializeTemplate(legacyJson);
        var sig = Assert.IsType<SignatureGridBlock>(restored.Blocks[1]);
        Assert.Equal(SignatureLayoutMode.Grid, sig.LayoutMode);
        Assert.All(sig.Slots, slot => Assert.Equal(SignatureSlotPlacement.Auto, slot.Placement));
        Assert.All(sig.Slots, slot => Assert.Null(slot.EntriesFieldKey));

        var payload = JsonSerializer.SerializeToElement(new
        {
            handler = "张经办",
            checker = "李复核",
            signDate = "2026-12-16"
        });
        var result = renderer.Render(new RenderRequest { Template = restored, Data = payload });
        Assert.True(result.Success, FormatDiagnostics(result.Diagnostics));

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        var text = NormalizeText(pdf.GetPage(1).Text);
        Assert.Contains("经办人签字：张经办日期：2026-12-16", text);
        Assert.Contains("复核人签字：李复核日期：2026-12-16", text);

        var reserialized = TenonJson.SerializeTemplate(restored);
        var roundTripped = TenonJson.DeserializeTemplate(reserialized);
        Assert.Equal(restored.Blocks.Count, roundTripped.Blocks.Count);
    }

    private static ReportTemplate CreatePlan26ChaptersTemplate()
    {
        return new ReportTemplate
        {
            SchemaVersion = "1.0",
            TemplateKey = "generic-plan-26-chapters",
            Name = "通用 26 章节计划与风险措施样板",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand
            {
                LeftText = "{{organizationName}}",
                CenterText = "{{usageBadge}}",
                RightText = "文件编号：{{docNo}}",
                FontSizePt = 8f,
                HeightMm = 8.5f
            },
            Footer = new HeaderFooterBand
            {
                LeftText = "密级：{{securityLevel}}",
                CenterText = "第 {page} 页，共 {totalPages} 页",
                RightText = "版本：{{docRevision}}",
                FontSizePt = 8f,
                HeightMm = 7.5f
            },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-plan-title", Label = "标题", TextTemplate = "{{planTitle}}" },
                new ParagraphBlock { BlockId = "blk-usage-notice", Label = "用途说明", TextTemplate = "{{usageNotice}}", FontSizePt = 9.5f, KeepWithNext = true },
                new FieldGridBlock
                {
                    BlockId = "blk-plan-meta",
                    Label = "文档基础信息",
                    Columns = 2,
                    Items =
                    [
                        new FieldGridItem { ItemId = "fg-doc-no", Label = "文档编号", FieldKey = "docNo", Required = true },
                        new FieldGridItem { ItemId = "fg-prep-date", Label = "编制日期", FieldKey = "preparedDate", Required = true }
                    ]
                },
                new GroupBlock
                {
                    BlockId = "blk-chapters-before",
                    Label = "第 1 至 15 章",
                    DatasetKey = "chaptersBeforeRisk",
                    GroupKeyField = "chapterNo",
                    HeaderTemplate = "第{{chapterNo}}章 · {{chapterTitle}}",
                    HeaderFontSizePt = 10.5f,
                    KeepHeaderWithFirstChild = true,
                    RepeatHeaderOnPages = true,
                    Children =
                    [
                        new ParagraphBlock { BlockId = "blk-ch-before-body", Label = "章节正文", TextTemplate = "{{chapterSummary}}", FontSizePt = 9.2f }
                    ]
                },
                new TitleBlock
                {
                    BlockId = "blk-risk-title",
                    Label = "风险清单章节标题",
                    TextTemplate = "{{riskChapterTitle}}",
                    FontSizePt = 12f,
                    Align = TextAlign.Left,
                    KeepWithNext = true
                },
                new TableBlock
                {
                    BlockId = "blk-risk-table",
                    Label = "91 条风险明细表",
                    DatasetKey = "riskItems",
                    RowKeyField = "itemCode",
                    ShowRowNumber = true,
                    RepeatHeaderOnPages = true,
                    KeepHeaderWithFirstRow = true,
                    FontSizePt = 8.5f,
                    HeaderFontSizePt = 8.5f,
                    Columns =
                    [
                        new TableColumn { ColumnId = "col-rk-seq", HeaderText = "序号", FieldKey = "@rowNumber", WidthWeight = 0.7f, Align = TextAlign.Center },
                        new TableColumn { ColumnId = "col-rk-code", HeaderText = "编号", FieldKey = "itemCode", WidthWeight = 1.2f, Required = true },
                        new TableColumn { ColumnId = "col-rk-source", HeaderText = "风险事项", FieldKey = "riskSource", WidthWeight = 2.0f, Required = true },
                        new TableColumn { ColumnId = "col-rk-level", HeaderText = "等级", FieldKey = "riskLevel", WidthWeight = 0.8f, Align = TextAlign.Center, Required = true },
                        new TableColumn
                        {
                            ColumnId = "col-rk-measure",
                            HeaderText = "分级防控措施",
                            FieldKey = "measure",
                            WidthWeight = 4.3f,
                            Required = true,
                            AllowRowSplit = true,
                            ContinuationPrefixTemplate = "（续 {rowKey}）"
                        }
                    ]
                },
                new GroupBlock
                {
                    BlockId = "blk-chapters-after",
                    Label = "第 17 至 26 章",
                    DatasetKey = "chaptersAfterRisk",
                    GroupKeyField = "chapterNo",
                    HeaderTemplate = "第{{chapterNo}}章 · {{chapterTitle}}",
                    HeaderFontSizePt = 10.5f,
                    KeepHeaderWithFirstChild = true,
                    RepeatHeaderOnPages = true,
                    Children =
                    [
                        new ParagraphBlock { BlockId = "blk-ch-after-body", Label = "章节正文", TextTemplate = "{{chapterSummary}}", FontSizePt = 9.2f }
                    ]
                },
                new SignatureGridBlock
                {
                    BlockId = "blk-composite-sign",
                    Label = "末页组合签署区",
                    LayoutMode = SignatureLayoutMode.SplitColumns,
                    KeepTogether = KeepTogetherMode.Required,
                    FontSizePt = 8.5f,
                    LeftColumnWeight = 62f,
                    RightColumnWeight = 38f,
                    LeftColumns = 1,
                    RightColumns = 1,
                    HeaderTextTemplate = "{{signNotice}}",
                    Slots =
                    [
                        new SignatureSlot { SlotId = "top-hand", RoleTitle = "顶部总签署手签栏", Placement = SignatureSlotPlacement.Top, BlankHint = "签署人手签位置（日期：____-__-__）", MinHeightMm = 14f },
                        new SignatureSlot { SlotId = "left-1", RoleTitle = "① 编制拟定", Placement = SignatureSlotPlacement.Left, NameFieldKey = "internalCreator", DateFieldKey = "internalCreatorDate", BlankHint = "编制拟定留白", MinHeightMm = 13f },
                        new SignatureSlot { SlotId = "left-2", RoleTitle = "② 专业会签", Placement = SignatureSlotPlacement.Left, EntriesFieldKey = "internalReviewers", EntryNameField = "name", EntryDepartmentField = "department", EntryDateField = "date", BlankHint = "专业会签留白", MinHeightMm = 14f },
                        new SignatureSlot { SlotId = "left-3", RoleTitle = "③ 安全复核", Placement = SignatureSlotPlacement.Left, EntriesFieldKey = "safetyReviewers", EntryNameField = "name", EntryDepartmentField = "department", EntryDateField = "date", BlankHint = "安全复核留白", MinHeightMm = 14f },
                        new SignatureSlot { SlotId = "left-4", RoleTitle = "④ 工程审批", Placement = SignatureSlotPlacement.Left, EntriesFieldKey = "engineeringApprovers", EntryNameField = "name", EntryDepartmentField = "department", EntryDateField = "date", BlankHint = "工程审批留白", MinHeightMm = 14f },
                        new SignatureSlot { SlotId = "left-5", RoleTitle = "⑤ 专项节点（可选）", Placement = SignatureSlotPlacement.Left, EntriesFieldKey = "optionalNodeReviewers", EntryNameField = "name", EntryDepartmentField = "department", EntryDateField = "date", BlankHint = "（本单据无此审批节点，留白）", MinHeightMm = 12f },
                        new SignatureSlot { SlotId = "left-6", RoleTitle = "⑥ 终审批准", Placement = SignatureSlotPlacement.Left, EntriesFieldKey = "committeeApprovers", EntryNameField = "name", EntryDepartmentField = null, EntryDateField = "date", BlankHint = "终审批准留白", MinHeightMm = 13f },
                        new SignatureSlot { SlotId = "right-1", RoleTitle = "⑦ 协作方经办（手签）", Placement = SignatureSlotPlacement.Right, BlankHint = "协作方手签位置：\n日期：", MinHeightMm = 26f },
                        new SignatureSlot { SlotId = "right-2", RoleTitle = "⑧ 协作方负责人（手签/盖章）", Placement = SignatureSlotPlacement.Right, BlankHint = "协作方负责人手签：\n盖章：\n日期：", MinHeightMm = 26f }
                    ]
                }
            ]
        };
    }

    private static DataCatalog CreatePlan26Catalog()
    {
        FieldDescriptor[] chapterChildren =
        [
            new FieldDescriptor { FieldKey = "chapterNo", Label = "章号", DataType = FieldDataType.String, Required = true },
            new FieldDescriptor { FieldKey = "chapterTitle", Label = "章标题", DataType = FieldDataType.String, Required = true },
            new FieldDescriptor { FieldKey = "chapterSummary", Label = "章正文", DataType = FieldDataType.String, Required = true }
        ];

        FieldDescriptor[] signerChildrenWithDept =
        [
            new FieldDescriptor { FieldKey = "name", Label = "姓名", DataType = FieldDataType.String },
            new FieldDescriptor { FieldKey = "department", Label = "部门", DataType = FieldDataType.String },
            new FieldDescriptor { FieldKey = "date", Label = "日期", DataType = FieldDataType.Date }
        ];

        return new DataCatalog
        {
            CatalogKey = "generic-plan-26",
            Fields =
            [
                new FieldDescriptor { FieldKey = "organizationName", Label = "编制单位", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "docNo", Label = "文档编号", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "docRevision", Label = "文件版本", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "securityLevel", Label = "密级", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "usageBadge", Label = "用途标识", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "planTitle", Label = "计划名称", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "usageNotice", Label = "用途说明", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "preparedDate", Label = "编制日期", DataType = FieldDataType.Date, Required = true },
                new FieldDescriptor { FieldKey = "riskChapterTitle", Label = "风险章标题", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "signNotice", Label = "签署声明", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "internalCreator", Label = "编制拟定人", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "internalCreatorDate", Label = "编制拟定日期", DataType = FieldDataType.Date },
                new FieldDescriptor { FieldKey = "internalReviewers", Label = "专业会签集", DataType = FieldDataType.Collection, Children = signerChildrenWithDept },
                new FieldDescriptor { FieldKey = "safetyReviewers", Label = "安全复核集", DataType = FieldDataType.Collection, Children = signerChildrenWithDept },
                new FieldDescriptor { FieldKey = "engineeringApprovers", Label = "工程审批集", DataType = FieldDataType.Collection, Children = signerChildrenWithDept },
                new FieldDescriptor { FieldKey = "optionalNodeReviewers", Label = "专项节点集", DataType = FieldDataType.Collection, Children = signerChildrenWithDept },
                new FieldDescriptor
                {
                    FieldKey = "committeeApprovers",
                    Label = "终审批准集",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "name", Label = "姓名", DataType = FieldDataType.String },
                        new FieldDescriptor { FieldKey = "date", Label = "日期", DataType = FieldDataType.Date }
                    ]
                },
                new FieldDescriptor { FieldKey = "chaptersBeforeRisk", Label = "前置章节", DataType = FieldDataType.Collection, Children = chapterChildren },
                new FieldDescriptor { FieldKey = "chaptersAfterRisk", Label = "后续章节", DataType = FieldDataType.Collection, Children = chapterChildren },
                new FieldDescriptor
                {
                    FieldKey = "riskItems",
                    Label = "风险明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "itemCode", Label = "编号", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "riskSource", Label = "风险事项", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "riskLevel", Label = "等级", DataType = FieldDataType.String, Required = true },
                        new FieldDescriptor { FieldKey = "measure", Label = "分级防控措施", DataType = FieldDataType.String, Required = true }
                    ]
                }
            ]
        };
    }

    private static JsonElement CreatePlan26Data(
        string organizationName,
        string docNo,
        string docRevision,
        string securityLevel,
        string usageBadge,
        string usageNotice,
        string signNotice,
        bool includeInternalSigners)
    {
        var chaptersBefore = Enumerable.Range(1, 15).Select(i => new
        {
            chapterNo = i.ToString(),
            chapterTitle = $"通用前置控制章节标题（第 {i:D2} 部分）",
            chapterSummary = $"本章节说明虚构通用计划第 {i:D2} 部分的适用范围、组织职责、前置确认项与关键运行记录要求。"
        }).ToList();

        var longClauseLines = string.Join("\n", Enumerable.Range(1, 90).Select(n =>
            $"〔措施条款{n:D2}〕在作业启动前与作业期间持续检查受控隔离、联锁监测仪表校准状态、异常工况应急退守与阶段复核记录，确认连续运行指标处于安全区间。"));
        var overOnePageMeasure = $"【长措施首段-RK-045】针对核心工艺切换及受控区域联动场景，执行跨页全流程分级控制措施：\n{longClauseLines}\n【长措施末段-RK-045】以上 90 条条款全部落实并双人复核无误后方可转入下一阶段。";

        var riskItems = Enumerable.Range(1, 91).Select(i => new
        {
            itemCode = $"RK-{i:D3}",
            riskSource = $"虚构管控风险源 #{i:D3}",
            riskLevel = i % 3 == 0 ? "高" : (i % 2 == 0 ? "中" : "低"),
            measure = i == 45
                ? overOnePageMeasure
                : $"第 {i:D3} 项标准管控措施：按作业指导规范执行核对、记录与阶段复核。"
        }).ToList();

        var chaptersAfter = Enumerable.Range(17, 10).Select(i => new
        {
            chapterNo = i.ToString(),
            chapterTitle = $"通用后续验收与归档章节（第 {i:D2} 部分）",
            chapterSummary = $"本章节明确第 {i:D2} 部分的阶段验收依据、偏差处置闭环原则以及档案留存责任说明。"
        }).ToList();

        return JsonSerializer.SerializeToElement(new
        {
            organizationName,
            docNo,
            docRevision,
            securityLevel,
            usageBadge,
            planTitle = "跨系统通用预防控制计划（26 章节综合样板）",
            usageNotice,
            preparedDate = "2026-12-16",
            riskChapterTitle = "第16章 · 风险点清单与长措施对照（共 91 项）",
            signNotice,
            internalCreator = includeInternalSigners ? "林编制" : null,
            internalCreatorDate = includeInternalSigners ? "2026-12-16" : null,
            internalReviewers = includeInternalSigners
                ? new[]
                {
                    new { name = "张明", department = "质量工程部", date = "2026-12-16" },
                    new { name = "李华", department = "设备运行部", date = "2026-12-16" }
                }
                : null,
            safetyReviewers = includeInternalSigners
                ? new[]
                {
                    new { name = "王磊", department = "安全环保部", date = "2026-12-16" }
                }
                : null,
            engineeringApprovers = includeInternalSigners
                ? new[]
                {
                    new { name = "陈静", department = "生产技术部", date = "2026-12-16" },
                    new { name = "刘洋", department = "运行支持部", date = "2026-12-16" }
                }
                : null,
            optionalNodeReviewers = Array.Empty<object>(),
            committeeApprovers = includeInternalSigners
                ? new[]
                {
                    new { name = "赵敏", date = "2026-12-16" }
                }
                : null,
            chaptersBeforeRisk = chaptersBefore,
            riskItems,
            chaptersAfterRisk = chaptersAfter
        });
    }

    private static void AssertSameBodyTextAcrossWatermarkToggle(byte[] withoutWmBytes, byte[] withWmBytes, string normalizedWatermarkText)
    {
        using var plainPdf = PdfDocument.Open(withoutWmBytes);
        using var wmPdf = PdfDocument.Open(withWmBytes);
        Assert.Equal(plainPdf.NumberOfPages, wmPdf.NumberOfPages);

        for (var p = 1; p <= plainPdf.NumberOfPages; p++)
        {
            var plainText = NormalizeText(plainPdf.GetPage(p).Text);
            var wmText = NormalizeText(wmPdf.GetPage(p).Text);
            Assert.Contains(normalizedWatermarkText, wmText);
            var stripped = wmText.Replace(normalizedWatermarkText, string.Empty, StringComparison.Ordinal);
            Assert.Equal(plainText, stripped);
        }
    }

    private static void VerifyPlanPdfContent(
        byte[] pdfBytes,
        bool expectDraftWatermark,
        bool expectInternalSigners,
        string expectedOrganization,
        string expectedDocNo,
        string expectedDocRevision,
        string expectedSecurityLevel,
        string expectedUsageBadge,
        string expectedUsagePrefix)
    {
        using var pdf = PdfDocument.Open(pdfBytes);
        var totalPages = pdf.NumberOfPages;
        var pageTexts = Enumerable.Range(1, totalPages).Select(p => NormalizeText(pdf.GetPage(p).Text)).ToList();

        Assert.Contains(NormalizeText(expectedUsagePrefix), pageTexts[0]);

        for (var p = 0; p < totalPages; p++)
        {
            var text = pageTexts[p];
            Assert.Contains(NormalizeText(expectedOrganization), text);
            Assert.Contains(NormalizeText(expectedUsageBadge), text);
            Assert.Contains(NormalizeText($"文件编号：{expectedDocNo}"), text);
            Assert.Contains(NormalizeText($"密级：{expectedSecurityLevel}"), text);
            Assert.Contains($"第{p + 1}页，共{totalPages}页", text);
            Assert.Contains(NormalizeText($"版本：{expectedDocRevision}"), text);

            if (expectDraftWatermark)
            {
                Assert.Contains("草稿·仅供内部核对", text);
            }
            else
            {
                Assert.DoesNotContain("草稿·仅供内部核对", text);
            }

            // 凡出现风险编号行（RK-xxx）的页面都应包含表头
            if (RiskCodeRegex().IsMatch(text))
            {
                Assert.Contains("序号", text);
                Assert.Contains("分级防控措施", text);
            }
        }

        var fullText = string.Concat(pageTexts);
        Assert.DoesNotContain("{{", fullText);

        // 第 1 章 .. 第 26 章顺序完整（跳过第 16 章在正文 group 中没有的第 16 章按 riskChapterTitle 检索）
        var chCursor = 0;
        for (var c = 1; c <= 26; c++)
        {
            var token = $"第{c}章";
            var idx = fullText.IndexOf(token, chCursor, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"缺少章节 '{token}' 或顺序错乱。");
            chCursor = idx + token.Length;
        }

        // RK-001 .. RK-091 顺序出现（RK-045 允许通过续页标记重复）
        var rkCursor = 0;
        for (var i = 1; i <= 91; i++)
        {
            var token = $"RK-{i:D3}";
            var idx = fullText.IndexOf(token, rkCursor, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"缺少明细编号 '{token}' 或顺序错乱。");
            rkCursor = idx + token.Length;
        }

        // 长措施（RK-045）必须跨越至少 3 页，含续页标识与首尾及全部 90 条条款顺序完整
        var rk45Pages = pageTexts.Count(t => t.Contains("RK-045", StringComparison.Ordinal));
        Assert.True(rk45Pages >= 3, $"跨单页长措施 RK-045 至少应跨越 3 页，实际仅 {rk45Pages} 页。");
        Assert.Contains("（续RK-045）", fullText);

        var clauseCursor = fullText.IndexOf("【长措施首段-RK-045】", StringComparison.Ordinal);
        Assert.True(clauseCursor >= 0, "缺失长措施首段标记。");
        for (var n = 1; n <= 90; n++)
        {
            var clauseToken = $"〔措施条款{n:D2}〕";
            var idx = fullText.IndexOf(clauseToken, clauseCursor, StringComparison.Ordinal);
            Assert.True(idx >= 0, $"长措施条款顺序错乱或缺失：{clauseToken}");
            clauseCursor = idx + clauseToken.Length;
        }
        var endClauseIdx = fullText.IndexOf("【长措施末段-RK-045】", clauseCursor, StringComparison.Ordinal);
        Assert.True(endClauseIdx > clauseCursor, "长措施末段未出现在第 90 条条款之后。");

        // 末页组合签署区核对
        var lastPageText = pageTexts[^1];
        foreach (var required in new[]
        {
            "签署声明：",
            "顶部总签署手签栏",
            "①编制拟定",
            "②专业会签",
            "③安全复核",
            "④工程审批",
            "⑤专项节点（可选）",
            "⑥终审批准",
            "⑦协作方经办（手签）",
            "⑧协作方负责人（手签/盖章）",
            "（本单据无此审批节点，留白）",
            "协作方手签位置：",
            "协作方负责人手签："
        })
        {
            Assert.Contains(required, lastPageText);
        }

        if (expectInternalSigners)
        {
            foreach (var pair in new[]
            {
                "签字：林编制日期：2026-12-16",
                "张明（质量工程部）2026-12-16",
                "李华（设备运行部）2026-12-16",
                "王磊（安全环保部）2026-12-16",
                "陈静（生产技术部）2026-12-16",
                "刘洋（运行支持部）2026-12-16",
                "赵敏2026-12-16"
            })
            {
                Assert.Contains(pair, lastPageText);
            }
        }
        else
        {
            Assert.Contains("编制拟定留白", lastPageText);
            Assert.Contains("专业会签留白", lastPageText);
            Assert.DoesNotContain("张明（质量工程部）", lastPageText);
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
        string.Join("; ", diagnostics.Select(d => $"[{d.Severity}/{d.Code}/{d.Stage}] {d.BlockId}:{d.ColumnId}:{d.FieldKey} - {d.Message}"));

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"RK-\d{3}", RegexOptions.Compiled)]
    private static partial Regex RiskCodeRegex();
}
