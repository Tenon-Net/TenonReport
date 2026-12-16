using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using TenonReport.Sample.Host;
using UglyToad.PdfPig;
using Xunit;

namespace TenonReport.Engine.Tests;

/// <summary>阶段 2 巡检报告样板、group/image/checkGroup 边界与公共模块零业务分支测试。</summary>
public sealed partial class Phase2InspectionTests
{
    private static readonly JsonSerializerOptions Json = TenonJson.DefaultOptions;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private static ReportRenderer CreateRenderer(ReportFontRegistry registry, bool latinOnly = false)
    {
        if (latinOnly)
        {
            registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveLatinOnlyFontPath());
        }
        else
        {
            registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        }

        return new ReportRenderer(registry);
    }

    private static string PageText(byte[] pdf, int page)
    {
        using var doc = PdfDocument.Open(pdf);
        return Whitespace().Replace(doc.GetPage(page).Text, string.Empty);
    }

    private static string AllText(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Concat(Enumerable.Range(1, doc.NumberOfPages).Select(p => Whitespace().Replace(doc.GetPage(p).Text, string.Empty)));
    }

    [Fact]
    public void InspectionReport_ShortAndLongChineseMultiPage_RendersGroupImageCheckGroupAndRepeatedHeaders()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var template = SampleDomainData.CreateSeedInspectionReportTemplate();
        var catalog = SampleDomainData.CreateInspectionCatalog();
        var resources = SampleDomainData.CreateAuthorizedResources();

        // 模板序列化往返无损
        var roundTrip = TenonJson.DeserializeTemplate(TenonJson.SerializeTemplate(template));
        Assert.Equal(template.Blocks.Count, roundTrip.Blocks.Count);

        // 1. 短巡检样张（2 分区 + 受控示意图 + 勾选组 + 3 栏必不拆复核签字区）
        var shortData = SampleDomainData.BuildInspectionData("INSP-TEST-SHORT", zoneCount: 2, longNarrative: false);
        var shortResult = renderer.Render(new RenderRequest
        {
            Template = roundTrip,
            Data = shortData,
            Catalog = catalog,
            Resources = resources
        });
        Assert.True(shortResult.Success, string.Join("; ", shortResult.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(shortResult.PdfBytes);
        Assert.True(shortResult.PageCount >= 1);

        var shortText = AllText(shortResult.PdfBytes!);
        Assert.Contains("设施安全巡检报告", shortText);
        Assert.Contains("INSP-TEST-SHORT", shortText);
        Assert.Contains("例行巡检", shortText);
        Assert.Contains("个人防护装备到位", shortText);
        Assert.Contains("分区1·Z-01配电与应急电源区", shortText);
        Assert.Contains("分区2·Z-02消防给水与喷淋泵房", shortText);
        Assert.Contains("图1·星桥综合园区2号楼", shortText);
        Assert.Contains("主检工程师", shortText);
        Assert.Contains("赵主检", shortText);
        Assert.Contains("37.05", shortText); // 36.25 + 0 + 0.80，保留 2 位小数

        using (var shortPdf = PdfDocument.Open(shortResult.PdfBytes!))
        {
            var totalImages = Enumerable.Range(1, shortPdf.NumberOfPages).Sum(p => shortPdf.GetPage(p).GetImages().Count());
            Assert.True(totalImages >= 1, "巡检报告 PDF 应至少包含 1 个内嵌位图对象。");
        }

        // 2. 长中文跨页巡检样张（4 分区 + 52 行可拆中文记录 + 重复分组头（续）+ 重复表头 + 跨页续标）
        var longData = SampleDomainData.BuildInspectionData("INSP-TEST-LONG", zoneCount: 4, longNarrative: true);
        var longResult = renderer.Render(new RenderRequest
        {
            Template = roundTrip,
            Data = longData,
            Catalog = catalog,
            Resources = resources
        });
        Assert.True(longResult.Success, string.Join("; ", longResult.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(longResult.PdfBytes);
        Assert.True(longResult.PageCount >= 4, $"长中文巡检报告预期多页，实际 {longResult.PageCount} 页");

        var longText = AllText(longResult.PdfBytes!);
        Assert.Contains("（续）", longText);
        Assert.Contains("（续CHK-0202）", longText);
        Assert.Contains("第01段", longText);
        Assert.Contains("第52段", longText);
        Assert.Contains("分区4·Z-04屋面防雷与外围护结构", longText);
        Assert.Contains("安全负责人", longText);

        // 输出到忽略目录供 PyMuPDF 双独立提取器交叉核验
        var outDir = TestFontFixture.ResolveSampleOutputDirectory();
        File.WriteAllBytes(Path.Combine(outDir, "inspection-report-short.pdf"), shortResult.PdfBytes!);
        File.WriteAllBytes(Path.Combine(outDir, "inspection-report-long.pdf"), longResult.PdfBytes!);
    }

    [Fact]
    public void ImageBlock_EnforcesResourceAuthorization_BitmapValidity_Dimensions_AndOptionalKeepWithNext()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var validResources = SampleDomainData.CreateAuthorizedResources();

        // 1. 未授权资源键 → RESOURCE_NOT_AUTHORIZED
        var unauthTemplate = new ReportTemplate
        {
            TemplateKey = "img-unauth",
            Name = "未授权图片",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks = [new ImageBlock { BlockId = "blk-img", Label = "示意图", ResourceKey = "evil-unregistered-key", WidthMm = 40f, HeightMm = 20f }]
        };
        var unauth = renderer.Render(new RenderRequest { Template = unauthTemplate, Data = JsonSerializer.SerializeToElement(new { }), Resources = validResources });
        Assert.False(unauth.Success);
        Assert.Null(unauth.PdfBytes);
        Assert.Contains(unauth.Diagnostics, d => d.Code == DiagnosticCode.RESOURCE_NOT_AUTHORIZED && d.BlockId == "blk-img");

        // 2. 损坏的非位图字节 → INVALID_SCHEMA（不抛异常）
        var corruptResources = new Dictionary<string, byte[]> { ["bad-img"] = Encoding.UTF8.GetBytes("not-a-valid-png") };
        var corruptTemplate = unauthTemplate with
        {
            Blocks = [new ImageBlock { BlockId = "blk-img", Label = "坏图", ResourceKey = "bad-img", WidthMm = 40f, HeightMm = 20f }]
        };
        var corrupt = renderer.Render(new RenderRequest { Template = corruptTemplate, Data = JsonSerializer.SerializeToElement(new { }), Resources = corruptResources });
        Assert.False(corrupt.Success);
        Assert.Contains(corrupt.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-img");

        // 3. 图片宽度超出页面有效宽度 → BLOCK_OVERFLOW_PAGE
        var tooWide = unauthTemplate with
        {
            Blocks = [new ImageBlock { BlockId = "blk-wide-img", Label = "超宽图", ResourceKey = "insp-site-diagram", WidthMm = 200f, HeightMm = 20f }]
        };
        var wideResult = renderer.Render(new RenderRequest { Template = tooWide, Data = JsonSerializer.SerializeToElement(new { }), Resources = validResources });
        Assert.False(wideResult.Success);
        Assert.Contains(wideResult.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-wide-img");

        // 4. 同时设置 ResourceKey 与 ResourceKeyField → INVALID_SCHEMA
        var ambiguous = unauthTemplate with
        {
            Blocks = [new ImageBlock { BlockId = "blk-amb", Label = "二义图", ResourceKey = "insp-site-diagram", ResourceKeyField = "diagramKey", WidthMm = 40f, HeightMm = 20f }]
        };
        var ambResult = renderer.Render(new RenderRequest { Template = ambiguous, Data = JsonSerializer.SerializeToElement(new { }), Resources = validResources });
        Assert.False(ambResult.Success);
        Assert.Contains(ambResult.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-amb");

        // 5. 非必填动态图片为空时跳过，且前序 KeepWithNext 标题跨过该空图片与后继正文同页
        var filler = new ParagraphBlock
        {
            BlockId = "blk-fill",
            Label = "填充",
            TextTemplate = string.Join("\n", Enumerable.Range(1, 51).Select(i => $"F{i:D2}"))
        };
        var optionalSkip = unauthTemplate with
        {
            Blocks =
            [
                filler,
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "TITLE_ACROSS_OPT_IMG", FontSizePt = 14f, KeepWithNext = true },
                new ImageBlock { BlockId = "blk-opt-img", Label = "可选图", ResourceKeyField = "optImg", Required = false, WidthMm = 40f, HeightMm = 20f },
                new ParagraphBlock { BlockId = "blk-next", Label = "后继", TextTemplate = "VISIBLE_AFTER_IMG", FontSizePt = 36f }
            ]
        };
        var skipResult = renderer.Render(new RenderRequest { Template = optionalSkip, Data = JsonSerializer.SerializeToElement(new { optImg = (string?)null }), Resources = validResources });
        Assert.True(skipResult.Success, string.Join("; ", skipResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, skipResult.PageCount);
        Assert.DoesNotContain("TITLE_ACROSS_OPT_IMG", PageText(skipResult.PdfBytes!, 1));
        Assert.Contains("TITLE_ACROSS_OPT_IMG", PageText(skipResult.PdfBytes!, 2));
        Assert.Contains("VISIBLE_AFTER_IMG", PageText(skipResult.PdfBytes!, 2));
    }

    [Fact]
    public void ImageBlock_RejectsTruncatedPngStreams()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 生成 64×64 高熵伪随机 PNG（确保体积 > 512 字节）与 64×64 纯色 PNG，分别验证截断切片拒收
        byte[] fullPng;
        using (var bitmap = new SKBitmap(64, 64))
        {
            var rng = new Random(20260401);
            for (var y = 0; y < 64; y++)
            {
                for (var x = 0; x < 64; x++)
                {
                    bitmap.SetPixel(x, y, new SKColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256)));
                }
            }

            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            fullPng = encoded.ToArray();
        }

        byte[] solidPng;
        using (var solid = new SKBitmap(64, 64))
        using (var canvas = new SKCanvas(solid))
        {
            canvas.Clear(SKColors.SteelBlue);
            using var image = SKImage.FromBitmap(solid);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            solidPng = encoded.ToArray();
        }

        Assert.True(fullPng.Length > 512, $"测试 PNG 应大于 512 字节，实际 {fullPng.Length} 字节。");
        Assert.True(solidPng.Length > 64, $"纯色测试 PNG 应大于 64 字节，实际 {solidPng.Length} 字节。");

        var template = new ReportTemplate
        {
            TemplateKey = "img-trunc",
            Name = "截断图片校验",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks = [new ImageBlock { BlockId = "blk-trunc-img", Label = "测试图", ResourceKey = "sample-png", WidthMm = 30f, HeightMm = 30f }]
        };

        var fullResult = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = JsonSerializer.SerializeToElement(new { }),
            Resources = new Dictionary<string, byte[]> { ["sample-png"] = fullPng }
        });
        Assert.True(fullResult.Success, string.Join("; ", fullResult.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(fullResult.PdfBytes);

        var sliceLengths = new[] { 64, 128, 512, fullPng.Length / 2, fullPng.Length - 4 }
            .Where(len => len > 0 && len < fullPng.Length)
            .Distinct()
            .ToArray();

        foreach (var len in sliceLengths)
        {
            var truncated = fullPng[..len];
            var result = renderer.Render(new RenderRequest
            {
                Template = template,
                Data = JsonSerializer.SerializeToElement(new { }),
                Resources = new Dictionary<string, byte[]> { ["sample-png"] = truncated }
            });
            Assert.False(result.Success, $"截断至 {len} 字节的 PNG 不应通过渲染。");
            Assert.Null(result.PdfBytes);
            Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-trunc-img");
        }

        var solidTruncated = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = JsonSerializer.SerializeToElement(new { }),
            Resources = new Dictionary<string, byte[]> { ["sample-png"] = solidPng[..64] }
        });
        Assert.False(solidTruncated.Success, "截断至 64 字节的纯色 64×64 PNG 不应通过渲染。");
        Assert.Null(solidTruncated.PdfBytes);
        Assert.Contains(solidTruncated.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-trunc-img");

        // IEND 之后存在尾随垃圾字节也应拒收
        byte[] trailingBytes = [.. fullPng, 0x00, 0xFF, 0x42];
        var trailingResult = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = JsonSerializer.SerializeToElement(new { }),
            Resources = new Dictionary<string, byte[]> { ["sample-png"] = trailingBytes }
        });
        Assert.False(trailingResult.Success, "IEND 之后包含尾随字节的 PNG 不应通过渲染。");
        Assert.Null(trailingResult.PdfBytes);
        Assert.Contains(trailingResult.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-trunc-img");
    }

    [Fact]
    public void GroupBlock_UnusedOversizedContinuationHeader_SucceedsOnSinglePage_AndBlocksWhenBroken()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var hugeContinuation = "\n" + string.Join("\n", Enumerable.Repeat("CONT", 60));

        ReportTemplate BuildTemplate(string childText) => new()
        {
            TemplateKey = "grp-lazy-cont",
            Name = "惰性续页分组头测试",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new GroupBlock
                {
                    BlockId = "blk-grp-cont",
                    Label = "测试分组",
                    DatasetKey = "zones",
                    HeaderTemplate = "HEAD",
                    RepeatHeaderOnPages = true,
                    ContinuationSuffix = hugeContinuation,
                    Children = [new ParagraphBlock { BlockId = "blk-grp-body", Label = "正文", TextTemplate = childText }]
                }
            ]
        };

        // 1. 单页即可放完：未触发续页分组头，不应被未使用的 60 行 ContinuationSuffix 误拒
        var singlePage = renderer.Render(new RenderRequest
        {
            Template = BuildTemplate("BODY"),
            Data = JsonSerializer.SerializeToElement(new { zones = new[] { new { id = "1" } } })
        });
        Assert.True(singlePage.Success, string.Join("; ", singlePage.Diagnostics.Select(d => d.Message)));
        Assert.Equal(1, singlePage.PageCount);
        var text = AllText(singlePage.PdfBytes!);
        Assert.Contains("HEAD", text);
        Assert.Contains("BODY", text);
        Assert.DoesNotContain("CONT", text);

        // 2. 实际跨页：触发续页分组头绘制时，60 行 ContinuationSuffix 必须明确报 BLOCK_OVERFLOW_PAGE
        var longBody = string.Join("\n", Enumerable.Range(1, 60).Select(i => $"LINE-{i:D2}"));
        var multiPage = renderer.Render(new RenderRequest
        {
            Template = BuildTemplate(longBody),
            Data = JsonSerializer.SerializeToElement(new { zones = new[] { new { id = "1" } } })
        });
        Assert.False(multiPage.Success);
        Assert.Null(multiPage.PdfBytes);
        Assert.Contains(multiPage.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-grp-cont");
    }

    [Fact]
    public void CheckGroupBlock_ValidatesOptions_RequiredState_AndUnknownValues()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var template = new ReportTemplate
        {
            TemplateKey = "check-test",
            Name = "勾选测试",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new CheckGroupBlock
                {
                    BlockId = "blk-check",
                    Label = "类别",
                    FieldKey = "cat",
                    Columns = 2,
                    Required = true,
                    Options =
                    [
                        new CheckOption { OptionKey = "a", Label = "甲类" },
                        new CheckOption { OptionKey = "b", Label = "乙类" }
                    ]
                }
            ]
        };

        // 1. 缺必填报 MISSING_REQUIRED_FIELD
        var missing = renderer.Render(new RenderRequest { Template = template, Data = JsonSerializer.SerializeToElement(new { }) });
        Assert.False(missing.Success);
        Assert.Contains(missing.Diagnostics, d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD && d.BlockId == "blk-check");

        // 2. 未声明选项值报 FIELD_TYPE_MISMATCH（杜绝拼写错误静默未勾）
        var unknown = renderer.Render(new RenderRequest { Template = template, Data = JsonSerializer.SerializeToElement(new { cat = "typo" }) });
        Assert.False(unknown.Success);
        Assert.Contains(unknown.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.BlockId == "blk-check");

        // 3. 字符串数组多选合法通过
        var arrayOk = renderer.Render(new RenderRequest { Template = template, Data = JsonSerializer.SerializeToElement(new { cat = new[] { "a", "b" } }) });
        Assert.True(arrayOk.Success, string.Join("; ", arrayOk.Diagnostics.Select(d => d.Message)));
        Assert.Contains("甲类", AllText(arrayOk.PdfBytes!));
        Assert.Contains("乙类", AllText(arrayOk.PdfBytes!));

        // 4. 重复 OptionKey 报 INVALID_SCHEMA
        var dupOpt = template with
        {
            Blocks =
            [
                new CheckGroupBlock
                {
                    BlockId = "blk-dup",
                    Label = "重复",
                    FieldKey = "cat",
                    Options =
                    [
                        new CheckOption { OptionKey = "a", Label = "一" },
                        new CheckOption { OptionKey = "a", Label = "二" }
                    ]
                }
            ]
        };
        var dupResult = renderer.Render(new RenderRequest { Template = dupOpt, Data = JsonSerializer.SerializeToElement(new { cat = "a" }) });
        Assert.False(dupResult.Success);
        Assert.Contains(dupResult.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "blk-dup" && d.ColumnId == "a");
    }

    [Fact]
    public void GroupBlock_HandlesEmptyCollection_PreventsOrphanHeader_AndEnforcesNestedValidationAndNegativeCases()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var seed = SampleDomainData.CreateSeedInspectionReportTemplate();
        var catalog = SampleDomainData.CreateInspectionCatalog();
        var resources = SampleDomainData.CreateAuthorizedResources();

        // 1. 空分组集合渲染 EmptyText，不静默消失
        var emptyZonesData = SampleDomainData.BuildInspectionData("INSP-EMPTY", zoneCount: 0, longNarrative: false);
        var emptyResult = renderer.Render(new RenderRequest { Template = seed, Data = emptyZonesData, Catalog = catalog, Resources = resources });
        Assert.True(emptyResult.Success, string.Join("; ", emptyResult.Diagnostics.Select(d => d.Message)));
        Assert.Contains("本次巡检暂无分区记录", AllText(emptyResult.PdfBytes!));

        // 2. KeepHeaderWithFirstChild 防止页底出现孤立分组头
        var orphanProbe = new ReportTemplate
        {
            TemplateKey = "grp-orphan",
            Name = "防孤分组头",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-fill",
                    Label = "填充",
                    TextTemplate = string.Join("\n", Enumerable.Range(1, 50).Select(i => $"G{i:D2}"))
                },
                new GroupBlock
                {
                    BlockId = "blk-grp",
                    Label = "分组",
                    DatasetKey = "zones",
                    HeaderTemplate = "GROUP_HEADER_ANCHOR",
                    KeepHeaderWithFirstChild = true,
                    Children = [new ParagraphBlock { BlockId = "blk-child", Label = "内容", TextTemplate = "GROUP_CHILD_BODY", FontSizePt = 36f }]
                }
            ]
        };
        var orphanResult = renderer.Render(new RenderRequest
        {
            Template = orphanProbe,
            Data = JsonSerializer.SerializeToElement(new { zones = new[] { new { id = "1" } } })
        });
        Assert.True(orphanResult.Success, string.Join("; ", orphanResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, orphanResult.PageCount);
        Assert.DoesNotContain("GROUP_HEADER_ANCHOR", PageText(orphanResult.PdfBytes!, 1));
        Assert.Contains("GROUP_HEADER_ANCHOR", PageText(orphanResult.PdfBytes!, 2));
        Assert.Contains("GROUP_CHILD_BODY", PageText(orphanResult.PdfBytes!, 2));

        // 3. 目录 Children=null 集合不得绕过分组内子区块校验；且分组内标量路径不得穿过子集合 items
        var nullChildrenCatalog = new DataCatalog
        {
            CatalogKey = "null-grp",
            Fields = [new FieldDescriptor { FieldKey = "zones", Label = "分区", DataType = FieldDataType.Collection, Children = null }]
        };
        var nullChildResult = renderer.Render(new RenderRequest
        {
            Template = new ReportTemplate
            {
                TemplateKey = "grp-null-cat",
                Name = "空子目录",
                Page = new PageSettings { FontKey = "default-cjk" },
                Blocks =
                [
                    new GroupBlock
                    {
                        BlockId = "blk-grp",
                        Label = "分组",
                        DatasetKey = "zones",
                        HeaderTemplate = "{{zoneName}}",
                        Children = [new ParagraphBlock { BlockId = "blk-p", Label = "段", TextTemplate = "内容" }]
                    }
                ]
            },
            Data = JsonSerializer.SerializeToElement(new { zones = Array.Empty<object>() }),
            Catalog = nullChildrenCatalog
        });
        Assert.False(nullChildResult.Success);
        Assert.Contains(nullChildResult.Diagnostics, d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD && d.FieldKey == "zoneName");

        var traverseNested = new ReportTemplate
        {
            TemplateKey = "grp-traverse",
            Name = "穿过子集合",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new GroupBlock
                {
                    BlockId = "blk-grp",
                    Label = "分组",
                    DatasetKey = "zones",
                    HeaderTemplate = "{{items.checkPoint}}",
                    Children = [new ParagraphBlock { BlockId = "blk-p", Label = "段", TextTemplate = "内容" }]
                }
            ]
        };
        var traverseResult = renderer.Render(new RenderRequest
        {
            Template = traverseNested,
            Data = SampleDomainData.BuildInspectionData("INSP-T", 1, false),
            Catalog = catalog
        });
        Assert.False(traverseResult.Success);
        Assert.Contains(traverseResult.Diagnostics, d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.FieldKey == "items.checkPoint");

        // 4. 分组内子块与外层 blockId 重复 → INVALID_SCHEMA
        var dupBlockId = new ReportTemplate
        {
            TemplateKey = "grp-dup-id",
            Name = "重复块ID",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new TitleBlock { BlockId = "same-id", Label = "外层", TextTemplate = "外层" },
                new GroupBlock
                {
                    BlockId = "blk-grp",
                    Label = "分组",
                    DatasetKey = "zones",
                    Children = [new ParagraphBlock { BlockId = "same-id", Label = "内层", TextTemplate = "内层" }]
                }
            ]
        };
        var dupIdResult = renderer.Render(new RenderRequest
        {
            Template = dupBlockId,
            Data = JsonSerializer.SerializeToElement(new { zones = Array.Empty<object>() })
        });
        Assert.False(dupIdResult.Success);
        Assert.Contains(dupIdResult.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.BlockId == "same-id");

        // 5. 巡检报告复核签字区 320mm 超高 → BLOCK_OVERFLOW_PAGE 秒级阻断
        var tallSigTemplate = seed with
        {
            Blocks = seed.Blocks.Select(b => b is SignatureGridBlock sig
                ? sig with { Slots = sig.Slots.Select(s => s with { MinHeightMm = 320f }).ToList() }
                : b).ToList()
        };
        var tallSigResult = renderer.Render(new RenderRequest
        {
            Template = tallSigTemplate,
            Data = SampleDomainData.BuildInspectionData("INSP-SIG", 1, false),
            Catalog = catalog,
            Resources = resources
        });
        Assert.False(tallSigResult.Success);
        Assert.Null(tallSigResult.PdfBytes);
        Assert.Contains(tallSigResult.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-insp-signature");

        // 6. 纯西文字体渲染中文巡检报告 → MISSING_FONT_GLYPH 阻断
        using var latinRegistry = new ReportFontRegistry();
        var latinRenderer = CreateRenderer(latinRegistry, latinOnly: true);
        var missingGlyph = latinRenderer.Render(new RenderRequest
        {
            Template = seed,
            Data = SampleDomainData.BuildInspectionData("INSP-GLYPH", 1, false),
            Catalog = catalog,
            Resources = resources
        });
        Assert.False(missingGlyph.Success);
        Assert.Null(missingGlyph.PdfBytes);
        Assert.Contains(missingGlyph.Diagnostics, d => d.Code == DiagnosticCode.MISSING_FONT_GLYPH);
    }

    [Fact]
    public async Task SampleHost_InspectionEndpoints_EnforceAuthFiltering_ArchiveImmutability_AndCatalogSupport()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, string role, object? body = null, string? idemKey = null)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add(Roles.Header, role);
            if (idemKey is not null)
            {
                req.Headers.Add("Idempotency-Key", idemKey);
            }

            if (body is not null)
            {
                req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(req);
        }

        // 1. 巡检目录支持按 catalogKey 读取与改名
        var catResp = await Send(HttpMethod.Get, "/api/catalog?catalogKey=inspection-report", Roles.TemplateEditor);
        Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
        var inspCatalog = (await catResp.Content.ReadFromJsonAsync<DataCatalog>(Json))!;
        Assert.Equal("inspection-report", inspCatalog.CatalogKey);
        Assert.Contains(inspCatalog.Fields, f => f.FieldKey == "zones" && f.DataType == FieldDataType.Collection);

        // 2. 业务用户巡检列表过滤掉受限巡检单 INSP-RESTRICTED-900，直接请求返回 403
        var bizListJson = await (await Send(HttpMethod.Get, "/api/inspections", Roles.BusinessUser)).Content.ReadAsStringAsync();
        Assert.Contains("INSP-2026-0208", bizListJson);
        Assert.DoesNotContain("INSP-RESTRICTED-900", bizListJson);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/inspections/INSP-RESTRICTED-900/render", Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultInspectionTemplateKey, 1, null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/inspections/INSP-RESTRICTED-900/archives", Roles.BusinessUser)).StatusCode);

        // 3. 业务用户渲染 4 分区长中文巡检报告、归档、发 v2 后历史归档字节哈希不变
        var v1 = (await (await Send(HttpMethod.Post, "/api/inspections/INSP-2026-0208/render", Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultInspectionTemplateKey, 1, "季度复核"))).Content.ReadFromJsonAsync<RenderResponse>(Json))!;
        Assert.True(v1.Success, string.Join("; ", v1.Diagnostics.Select(d => d.Message)));
        Assert.True(v1.Artifact!.PageCount >= 4);

        var archivedResp = await Send(HttpMethod.Post, "/api/inspections/INSP-2026-0208/archives", Roles.BusinessUser,
            new ArchiveRequest(v1.Artifact.ArtifactId, "snap-v1"), "insp-key-1");
        Assert.Equal(HttpStatusCode.Created, archivedResp.StatusCode);
        var archived = (await archivedResp.Content.ReadFromJsonAsync<ArchiveRecord>(Json))!;

        var draft = (await (await Send(HttpMethod.Get, $"/api/templates/{SampleDomainData.DefaultInspectionTemplateKey}", Roles.TemplateEditor))
            .Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        var updatedTpl = draft.Template with
        {
            Blocks = draft.Template.Blocks.Select(b => b is TitleBlock t ? t with { TextTemplate = "设施安全巡检报告（第二版）" } : b).ToList()
        };
        var saved = (await (await Send(HttpMethod.Put, $"/api/templates/{SampleDomainData.DefaultInspectionTemplateKey}/draft", Roles.TemplateEditor,
            new SaveDraftRequest(draft.Revision, updatedTpl))).Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(HttpStatusCode.Created, (await Send(HttpMethod.Post, $"/api/templates/{SampleDomainData.DefaultInspectionTemplateKey}/publish",
            Roles.TemplateEditor, new PublishTemplateRequest(saved.Revision))).StatusCode);

        var v2 = (await (await Send(HttpMethod.Post, "/api/inspections/INSP-2026-0208/render", Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultInspectionTemplateKey, null, "季度复核"))).Content.ReadFromJsonAsync<RenderResponse>(Json))!;
        Assert.True(v2.Success);
        Assert.Equal("v2", v2.Artifact!.TemplateVersionLabel);
        Assert.NotEqual(v1.Artifact.PdfSha256, v2.Artifact.PdfSha256);

        var historicalResp = await Send(HttpMethod.Get, $"/api/archives/{archived.ArchiveId}/file", Roles.BusinessUser);
        Assert.Equal(HttpStatusCode.OK, historicalResp.StatusCode);
        var historicalSha = Convert.ToHexString(SHA256.HashData(await historicalResp.Content.ReadAsByteArrayAsync())).ToLowerInvariant();
        Assert.Equal(v1.Artifact.PdfSha256, historicalSha);
    }

    [Fact]
    public async Task SampleHost_TemplateCatalogKey_PersistsForStaticTemplates_FiltersPublished_AndBlocksCrossCatalogRender()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, string role, object? body = null)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add(Roles.Header, role);
            if (body is not null)
            {
                req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(req);
        }

        // 1. 在巡检目录下创建无任何字段绑定的纯静态模板，保存并发布
        var createResp = await Send(
            HttpMethod.Post,
            "/api/templates",
            Roles.TemplateEditor,
            new CreateTemplateRequest("static-insp-cover", "纯静态巡检封皮", null, SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(SampleDomainData.InspectionCatalogKey, created.CatalogKey);

        var staticTpl = created.Template with
        {
            Blocks = [new TitleBlock { BlockId = "blk-cover", Label = "封皮", TextTemplate = "设施巡检静态封皮" }]
        };
        var saveResp = await Send(
            HttpMethod.Put,
            "/api/templates/static-insp-cover/draft",
            Roles.TemplateEditor,
            new SaveDraftRequest(created.Revision, staticTpl, SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);
        var saved = (await saveResp.Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(SampleDomainData.InspectionCatalogKey, saved.CatalogKey);

        var pubResp = await Send(
            HttpMethod.Post,
            "/api/templates/static-insp-cover/publish",
            Roles.TemplateEditor,
            new PublishTemplateRequest(saved.Revision));
        Assert.Equal(HttpStatusCode.Created, pubResp.StatusCode);

        // 2. 重新读取模板详情仍返回持久化的 inspection-report 目录，而非靠块内容猜错
        var detail = (await (await Send(HttpMethod.Get, "/api/templates/static-insp-cover", Roles.TemplateEditor))
            .Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(SampleDomainData.InspectionCatalogKey, detail.CatalogKey);

        // 3. /api/published-templates 按 catalogKey 过滤
        var inspPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=inspection-report", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains("static-insp-cover", inspPubJson);
        Assert.Contains(SampleDomainData.DefaultInspectionTemplateKey, inspPubJson);
        Assert.DoesNotContain(SampleDomainData.DefaultTemplateKey, inspPubJson);

        var orderPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=purchase-order", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains(SampleDomainData.DefaultTemplateKey, orderPubJson);
        Assert.DoesNotContain("static-insp-cover", orderPubJson);
        Assert.DoesNotContain(SampleDomainData.DefaultInspectionTemplateKey, orderPubJson);

        // 4. 跨目录正式出件与跨目录样例预览均返回 422 明确阻断
        var crossOrderResp = await Send(
            HttpMethod.Post,
            "/api/orders/PO-2026-0005/render",
            Roles.BusinessUser,
            new OrderRenderRequest("static-insp-cover", 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, crossOrderResp.StatusCode);
        Assert.Contains("TEMPLATE_CATALOG_MISMATCH", await crossOrderResp.Content.ReadAsStringAsync());

        var crossInspResp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0101/render",
            Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, crossInspResp.StatusCode);
        Assert.Contains("TEMPLATE_CATALOG_MISMATCH", await crossInspResp.Content.ReadAsStringAsync());

        var validInspResp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0101/render",
            Roles.BusinessUser,
            new OrderRenderRequest("static-insp-cover", 1, null));
        Assert.Equal(HttpStatusCode.OK, validInspResp.StatusCode);
        var validRender = (await validInspResp.Content.ReadFromJsonAsync<RenderResponse>(Json))!;
        Assert.True(validRender.Success);

        var crossPreviewResp = await Send(
            HttpMethod.Post,
            "/api/designer/preview",
            Roles.TemplateEditor,
            new PreviewRequest("static-insp-cover", saved.Revision, staticTpl, "sample-5", SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, crossPreviewResp.StatusCode);
        Assert.Contains("SAMPLE_CATALOG_MISMATCH", await crossPreviewResp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SampleHost_LegacyTemplatesWithoutCatalogKey_RestoreSeedAndFieldBoundCatalogs_PreservePublishedAndArchives_AndRequireExplicitMigrationForAmbiguousCustom()
    {
        var storageRoot = Path.GetFullPath(Path.Combine(
            TestFontFixture.ResolveSampleOutputDirectory(), "..", "host-tests", $"legacy-upgrade-{Guid.NewGuid():N}"));

        static string WriteLegacyTemplate(string root, string key, ReportTemplate template)
        {
            var dir = Path.Combine(root, "templates", key);
            Directory.CreateDirectory(dir);
            var now = DateTimeOffset.Parse("2026-04-01T08:00:00Z");

            // 模拟第一轮格式：draft.json 与 v1.json 中完全不包含 catalogKey 字段
            var legacyDraft = JsonSerializer.Serialize(new { revision = 1, updatedAt = now, template }, Json);
            var legacyV1 = JsonSerializer.Serialize(new { version = 1, draftRevision = 1, publishedAt = now, template }, Json);
            Assert.DoesNotContain("catalogKey", legacyDraft);
            Assert.DoesNotContain("catalogKey", legacyV1);

            File.WriteAllText(Path.Combine(dir, "draft.json"), legacyDraft, Encoding.UTF8);
            var v1Path = Path.Combine(dir, "v1.json");
            File.WriteAllText(v1Path, legacyV1, Encoding.UTF8);
            return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(v1Path))).ToLowerInvariant();
        }

        // 1. 构造升级前（第一轮无 catalogKey 格式）的既有目录：2 个预置模板 + 1 个绑定巡检字段的自定义模板 + 1 个纯静态无法识别的自定义模板 + 1 条历史归档
        var inspSeedHash = WriteLegacyTemplate(storageRoot, SampleDomainData.DefaultInspectionTemplateKey, SampleDomainData.CreateSeedInspectionReportTemplate());
        var poSeedHash = WriteLegacyTemplate(storageRoot, SampleDomainData.DefaultTemplateKey, SampleDomainData.CreateSeedPurchaseOrderTemplate());

        var customInspTemplate = new ReportTemplate
        {
            TemplateKey = "legacy-custom-insp",
            Name = "旧版自定义巡检模板",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "旧版巡检 {{reportNo}}" },
                new GroupBlock
                {
                    BlockId = "blk-g",
                    Label = "分区",
                    DatasetKey = "zones",
                    HeaderTemplate = "{{zoneName}}",
                    Children = [new ParagraphBlock { BlockId = "blk-p", Label = "结论", TextTemplate = "{{zoneConclusion}}" }]
                }
            ]
        };
        var customInspHash = WriteLegacyTemplate(storageRoot, "legacy-custom-insp", customInspTemplate);

        var ambiguousStaticTemplate = new ReportTemplate
        {
            TemplateKey = "legacy-static-unknown",
            Name = "旧版静态封皮",
            Page = new PageSettings { FontKey = "default-cjk" },
            Blocks = [new TitleBlock { BlockId = "blk-cover", Label = "封皮", TextTemplate = "旧版无字段静态封皮" }]
        };
        var ambiguousStaticHash = WriteLegacyTemplate(storageRoot, "legacy-static-unknown", ambiguousStaticTemplate);

        // 预置历史归档文件，验证升级不破坏既有归档
        var archiveId = "arc-0123456789abcdef0123456789abcdef";
        var archiveDir = Path.Combine(storageRoot, "archives");
        Directory.CreateDirectory(archiveDir);
        var legacyArchivePdf = Encoding.UTF8.GetBytes("%PDF-1.4\n%legacy-archive-placeholder\n");
        var legacyArchiveSha = Convert.ToHexString(SHA256.HashData(legacyArchivePdf)).ToLowerInvariant();
        File.WriteAllBytes(Path.Combine(archiveDir, $"{archiveId}.pdf"), legacyArchivePdf);
        var legacyArchiveRecord = new ArchiveRecord(
            archiveId,
            "INSP-2026-0208",
            "art-0123456789abcdef0123456789abcdef",
            "snap-v1",
            SampleDomainData.DefaultInspectionTemplateKey,
            "v1",
            8,
            legacyArchiveSha,
            "INSP-2026-0208-inspection-report-default-v1.pdf",
            Roles.BusinessUser,
            DateTimeOffset.Parse("2026-04-01T09:00:00Z"),
            "历史复核");
        File.WriteAllText(Path.Combine(archiveDir, $"{archiveId}.json"), JsonSerializer.Serialize(legacyArchiveRecord, Json), Encoding.UTF8);

        // 2. 启动新版宿主（自动调用 SeedDefaultTemplate）
        using var factory = new HostFactory(storageRoot);
        var client = factory.CreateClient();

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, string role, object? body = null)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Add(Roles.Header, role);
            if (body is not null)
            {
                req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(req);
        }

        static string Sha256File(string path) =>
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

        // 3. 验证既有 v1.json 字节完全未改动，且历史归档仍可按原哈希下载
        Assert.Equal(inspSeedHash, Sha256File(Path.Combine(storageRoot, "templates", SampleDomainData.DefaultInspectionTemplateKey, "v1.json")));
        Assert.Equal(poSeedHash, Sha256File(Path.Combine(storageRoot, "templates", SampleDomainData.DefaultTemplateKey, "v1.json")));
        Assert.Equal(customInspHash, Sha256File(Path.Combine(storageRoot, "templates", "legacy-custom-insp", "v1.json")));
        Assert.Equal(ambiguousStaticHash, Sha256File(Path.Combine(storageRoot, "templates", "legacy-static-unknown", "v1.json")));

        var archiveResp = await Send(HttpMethod.Get, $"/api/archives/{archiveId}/file", Roles.BusinessUser);
        Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
        Assert.Equal(legacyArchiveSha, Convert.ToHexString(SHA256.HashData(await archiveResp.Content.ReadAsByteArrayAsync())).ToLowerInvariant());

        // 4. 预置巡检模板与绑定巡检字段的旧自定义模板正确恢复为 inspection-report；无法识别的纯静态旧模板不静默落入采购目录
        var inspDetail = (await (await Send(HttpMethod.Get, $"/api/templates/{SampleDomainData.DefaultInspectionTemplateKey}", Roles.TemplateEditor))
            .Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(SampleDomainData.InspectionCatalogKey, inspDetail.CatalogKey);

        var inspPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=inspection-report", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains(SampleDomainData.DefaultInspectionTemplateKey, inspPubJson);
        Assert.Contains("legacy-custom-insp", inspPubJson);
        Assert.DoesNotContain(SampleDomainData.DefaultTemplateKey, inspPubJson);
        Assert.DoesNotContain("legacy-static-unknown", inspPubJson);

        var poPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=purchase-order", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains(SampleDomainData.DefaultTemplateKey, poPubJson);
        Assert.DoesNotContain(SampleDomainData.DefaultInspectionTemplateKey, poPubJson);
        Assert.DoesNotContain("legacy-custom-insp", poPubJson);
        Assert.DoesNotContain("legacy-static-unknown", poPubJson);

        // 5. 旧巡检预置 v1 与旧巡检自定义 v1 均可正常正式出件
        var renderSeedInsp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0208/render",
            Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultInspectionTemplateKey, 1, null));
        Assert.Equal(HttpStatusCode.OK, renderSeedInsp.StatusCode);
        Assert.True((await renderSeedInsp.Content.ReadFromJsonAsync<RenderResponse>(Json))!.Success);

        var renderCustomInsp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0208/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-custom-insp", 1, null));
        Assert.Equal(HttpStatusCode.OK, renderCustomInsp.StatusCode);
        Assert.True((await renderCustomInsp.Content.ReadFromJsonAsync<RenderResponse>(Json))!.Success);

        // 6. 无法识别的纯静态旧模板返回 null catalogKey，出件时明确返回 422 LEGACY_CATALOG_MIGRATION_REQUIRED
        var unknownDetail = (await (await Send(HttpMethod.Get, "/api/templates/legacy-static-unknown", Roles.TemplateEditor))
            .Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Null(unknownDetail.CatalogKey);

        var unknownOrderResp = await Send(
            HttpMethod.Post,
            "/api/orders/PO-2026-0005/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknownOrderResp.StatusCode);
        Assert.Contains("LEGACY_CATALOG_MIGRATION_REQUIRED", await unknownOrderResp.Content.ReadAsStringAsync());

        var unknownInspResp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0101/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknownInspResp.StatusCode);
        Assert.Contains("LEGACY_CATALOG_MIGRATION_REQUIRED", await unknownInspResp.Content.ReadAsStringAsync());

        // 7. 显式执行旧版目录迁移后，v1.json 依然原封不动，但该模板立刻归入巡检目录并可正常出件
        var migrateResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-static-unknown/catalog-migration",
            Roles.TemplateEditor,
            new MigrateTemplateCatalogRequest(SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.OK, migrateResp.StatusCode);
        Assert.Equal(ambiguousStaticHash, Sha256File(Path.Combine(storageRoot, "templates", "legacy-static-unknown", "v1.json")));

        var migratedPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=inspection-report", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains("legacy-static-unknown", migratedPubJson);

        var renderMigratedResp = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0101/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.OK, renderMigratedResp.StatusCode);
        Assert.True((await renderMigratedResp.Content.ReadFromJsonAsync<RenderResponse>(Json))!.Success);

        // 8. 保存草稿后，同目录重复迁移保持幂等 200，异目录重复迁移与改绑已识别旧模板均返回 409 CATALOG_ALREADY_ASSIGNED，且列表与 v1 保持稳定
        var saveAfterMigrateResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-static-unknown/draft",
            Roles.TemplateEditor,
            new SaveDraftRequest(1, ambiguousStaticTemplate, SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.OK, saveAfterMigrateResp.StatusCode);
        var savedAfterMigrate = (await saveAfterMigrateResp.Content.ReadFromJsonAsync<TemplateDetail>(Json))!;

        var idempotentMigrateResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-static-unknown/catalog-migration",
            Roles.TemplateEditor,
            new MigrateTemplateCatalogRequest(SampleDomainData.InspectionCatalogKey));
        Assert.Equal(HttpStatusCode.OK, idempotentMigrateResp.StatusCode);

        var conflictMigrateResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-static-unknown/catalog-migration",
            Roles.TemplateEditor,
            new MigrateTemplateCatalogRequest(SampleDomainData.CatalogKey));
        Assert.Equal(HttpStatusCode.Conflict, conflictMigrateResp.StatusCode);
        Assert.Contains("CATALOG_ALREADY_ASSIGNED", await conflictMigrateResp.Content.ReadAsStringAsync());

        var conflictInferredResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-custom-insp/catalog-migration",
            Roles.TemplateEditor,
            new MigrateTemplateCatalogRequest(SampleDomainData.CatalogKey));
        Assert.Equal(HttpStatusCode.Conflict, conflictInferredResp.StatusCode);
        Assert.Contains("CATALOG_ALREADY_ASSIGNED", await conflictInferredResp.Content.ReadAsStringAsync());

        // 列表与 v1 绑定保持稳定，未被改绑到采购目录
        var stableInspPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=inspection-report", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.Contains("legacy-static-unknown", stableInspPubJson);
        Assert.Contains("legacy-custom-insp", stableInspPubJson);

        var stablePoPubJson = await (await Send(HttpMethod.Get, "/api/published-templates?catalogKey=purchase-order", Roles.BusinessUser))
            .Content.ReadAsStringAsync();
        Assert.DoesNotContain("legacy-static-unknown", stablePoPubJson);
        Assert.DoesNotContain("legacy-custom-insp", stablePoPubJson);

        var crossOrderV1Resp = await Send(
            HttpMethod.Post,
            "/api/orders/PO-2026-0005/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, crossOrderV1Resp.StatusCode);
        Assert.Contains("TEMPLATE_CATALOG_MISMATCH", await crossOrderV1Resp.Content.ReadAsStringAsync());
        Assert.Equal(ambiguousStaticHash, Sha256File(Path.Combine(storageRoot, "templates", "legacy-static-unknown", "v1.json")));

        // 9. 如需业务重分类，应通过保存草稿并发布新版本 v2；旧版本 v1 永久保留在巡检目录，新版本 v2 归属采购目录
        var reclassifyDraftResp = await Send(
            HttpMethod.Put,
            "/api/templates/legacy-static-unknown/draft",
            Roles.TemplateEditor,
            new SaveDraftRequest(savedAfterMigrate.Revision, ambiguousStaticTemplate, SampleDomainData.CatalogKey));
        Assert.Equal(HttpStatusCode.OK, reclassifyDraftResp.StatusCode);
        var reclassifiedDraft = (await reclassifyDraftResp.Content.ReadFromJsonAsync<TemplateDetail>(Json))!;

        var publishV2Resp = await Send(
            HttpMethod.Post,
            "/api/templates/legacy-static-unknown/publish",
            Roles.TemplateEditor,
            new PublishTemplateRequest(reclassifiedDraft.Revision));
        Assert.Equal(HttpStatusCode.Created, publishV2Resp.StatusCode);

        var renderV1InspStillOk = await Send(
            HttpMethod.Post,
            "/api/inspections/INSP-2026-0101/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.OK, renderV1InspStillOk.StatusCode);
        Assert.True((await renderV1InspStillOk.Content.ReadFromJsonAsync<RenderResponse>(Json))!.Success);

        var renderV1PoStillBlocked = await Send(
            HttpMethod.Post,
            "/api/orders/PO-2026-0005/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 1, null));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, renderV1PoStillBlocked.StatusCode);
        Assert.Contains("TEMPLATE_CATALOG_MISMATCH", await renderV1PoStillBlocked.Content.ReadAsStringAsync());

        var renderV2PoOk = await Send(
            HttpMethod.Post,
            "/api/orders/PO-2026-0005/render",
            Roles.BusinessUser,
            new OrderRenderRequest("legacy-static-unknown", 2, null));
        Assert.Equal(HttpStatusCode.OK, renderV2PoOk.StatusCode);
        Assert.True((await renderV2PoOk.Content.ReadFromJsonAsync<RenderResponse>(Json))!.Success);
    }

    [Fact]
    public void ZeroBusinessBranchingInCommonModules()
    {
        var repoRoot = FindRepoRoot();
        var commonDirs = new[]
        {
            Path.Combine(repoRoot, "src", "dotnet", "TenonReport.Contracts"),
            Path.Combine(repoRoot, "src", "dotnet", "TenonReport.Engine"),
            Path.Combine(repoRoot, "src", "web", "packages", "tenon-report-vue", "src")
        };

        var forbiddenTerms = new[]
        {
            "purchase-order", "purchaseOrder", "采购单", "采购订单",
            "inspection-report", "inspectionReport", "巡检",
            "orderNo", "vendorName", "facilityName", "PO-2026", "INSP-2026",
            "X-Demo-Role", "business-user", "template-editor"
        };

        var violations = new List<string>();
        foreach (var dir in commonDirs)
        {
            Assert.True(Directory.Exists(dir), $"找不到公共模块目录: {dir}");
            foreach (var file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains($"{Path.DirectorySeparatorChar}__tests__{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var ext = Path.GetExtension(file);
                if (ext is not (".cs" or ".ts" or ".vue"))
                {
                    continue;
                }

                var content = File.ReadAllText(file);
                foreach (var term in forbiddenTerms)
                {
                    if (content.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{Path.GetRelativePath(repoRoot, file)} 包含业务专用词 '{term}'");
                    }
                }
            }
        }

        Assert.Empty(violations);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TenonReport.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("未找到仓库根目录（TenonReport.sln）。");
    }
}
