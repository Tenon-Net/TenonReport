using System.Text.Json;
using SkiaSharp;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using UglyToad.PdfPig;
using Xunit;
using ZXing;
using ZXing.Common;

namespace TenonReport.Engine.Tests;

public sealed class PageSizeAndBarcodeTests
{
    private const float PointsPerMm = 72f / 25.4f;

    [Theory]
    [InlineData(0f, 297f, "widthMm")]
    [InlineData(-10f, 297f, "widthMm")]
    [InlineData(19.9f, 297f, "widthMm")]
    [InlineData(2001f, 297f, "widthMm")]
    [InlineData(float.NaN, 297f, "widthMm")]
    [InlineData(float.PositiveInfinity, 297f, "widthMm")]
    [InlineData(210f, 15f, "heightMm")]
    [InlineData(210f, 2500f, "heightMm")]
    [InlineData(210f, float.NegativeInfinity, "heightMm")]
    public void ValidateTemplate_InvalidPageDimensions_ReturnsPageSettingsSchemaError(
        float widthMm,
        float heightMm,
        string expectedColumnId)
    {
        var template = new ReportTemplate
        {
            TemplateKey = "tpl-invalid-dim",
            Name = "无效尺寸测试",
            Page = new PageSettings
            {
                WidthMm = widthMm,
                HeightMm = heightMm
            },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "测试" }
            ]
        };

        var diagnostics = ReportRenderer.ValidateTemplate(template);

        Assert.Contains(diagnostics, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.Code == DiagnosticCode.INVALID_SCHEMA &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "page-settings" &&
            d.ColumnId == expectedColumnId);
    }

    [Theory]
    [InlineData(-1f, 14f, 16f, 14f, "marginTopMm")]
    [InlineData(14f, -0.5f, 16f, 14f, "marginRightMm")]
    [InlineData(14f, 14f, float.NaN, 14f, "marginBottomMm")]
    [InlineData(14f, 14f, 16f, float.PositiveInfinity, "marginLeftMm")]
    public void ValidateTemplate_InvalidPageMargins_ReturnsPageSettingsSchemaError(
        float top,
        float right,
        float bottom,
        float left,
        string expectedColumnId)
    {
        var template = new ReportTemplate
        {
            TemplateKey = "tpl-invalid-margin",
            Name = "无效边距测试",
            Page = new PageSettings
            {
                MarginTopMm = top,
                MarginRightMm = right,
                MarginBottomMm = bottom,
                MarginLeftMm = left
            }
        };

        var diagnostics = ReportRenderer.ValidateTemplate(template);

        Assert.Contains(diagnostics, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.Code == DiagnosticCode.INVALID_SCHEMA &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "page-settings" &&
            d.ColumnId == expectedColumnId);
    }

    [Fact]
    public void ValidateTemplate_InsufficientEffectiveContentArea_FailsAtSchemaStageConsideringOrientationAndBands()
    {
        // 1. 100x100mm 页面，左右边距各 47mm -> 剩余宽度 6mm (< ~7.06mm / 20pt)，静态校验即阻断
        var narrowEffective = new ReportTemplate
        {
            TemplateKey = "tpl-tight-w",
            Name = "有效宽度不足",
            Page = new PageSettings
            {
                WidthMm = 100f,
                HeightMm = 100f,
                MarginLeftMm = 47f,
                MarginRightMm = 47f,
                MarginTopMm = 6f,
                MarginBottomMm = 6f
            }
        };
        var wDiags = ReportRenderer.ValidateTemplate(narrowEffective);
        Assert.Contains(wDiags, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.Code == DiagnosticCode.INVALID_SCHEMA &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "page-settings");

        // 2. 80x160mm 页面：纵向时高度 160mm 足够；切换为横向后生效高度变为 80mm，扣除上下边距 25+25 及页眉页脚 14+14 后仅剩 2mm，必须阻断
        var landscapeShort = new ReportTemplate
        {
            TemplateKey = "tpl-tight-landscape",
            Name = "横向高度不足",
            Page = new PageSettings
            {
                WidthMm = 80f,
                HeightMm = 160f,
                Orientation = PageOrientation.Landscape,
                MarginTopMm = 25f,
                MarginBottomMm = 25f,
                MarginLeftMm = 8f,
                MarginRightMm = 8f
            },
            Header = new HeaderFooterBand { CenterText = "页眉", HeightMm = 14f },
            Footer = new HeaderFooterBand { CenterText = "页脚", HeightMm = 14f }
        };
        var hDiags = ReportRenderer.ValidateTemplate(landscapeShort);
        Assert.Contains(hDiags, d =>
            d.Severity == DiagnosticSeverity.Error &&
            d.Code == DiagnosticCode.INVALID_SCHEMA &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "page-settings");
    }

    [Theory]
    [InlineData(148f, 210f, PageOrientation.Portrait, 10f, 148f, 210f)]
    [InlineData(176f, 250f, PageOrientation.Landscape, 12f, 250f, 176f)]
    [InlineData(100f, 100f, PageOrientation.Portrait, 6f, 100f, 100f)]
    public void CustomPageSizes_RenderExactPdfMediaBoxAndExtractableCjkText(
        float widthMm,
        float heightMm,
        PageOrientation orientation,
        float marginMm,
        float expectedPdfWidthMm,
        float expectedPdfHeightMm)
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var template = new ReportTemplate
        {
            TemplateKey = "tpl-custom-size",
            Name = "自定义纸张样张",
            Page = new PageSettings
            {
                WidthMm = widthMm,
                HeightMm = heightMm,
                Orientation = orientation,
                MarginTopMm = marginMm,
                MarginRightMm = marginMm,
                MarginBottomMm = marginMm,
                MarginLeftMm = marginMm
            },
            Blocks =
            [
                new TitleBlock { BlockId = "blk-title", Label = "标题", TextTemplate = "单据摘要 · {{docCode}}", FontSizePt = 13f },
                new ParagraphBlock { BlockId = "blk-note", Label = "说明", TextTemplate = "批次状态：{{statusText}}", FontSizePt = 9.5f }
            ]
        };

        Assert.Empty(ReportRenderer.ValidateTemplate(template));

        var data = JsonSerializer.SerializeToElement(new
        {
            docCode = "DOC-2026-088",
            statusText = "复核通过"
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.PdfBytes);
        Assert.Equal(1, result.PageCount);

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        var page = pdf.GetPage(1);
        Assert.InRange((float)page.Width, expectedPdfWidthMm * PointsPerMm - 0.6f, expectedPdfWidthMm * PointsPerMm + 0.6f);
        Assert.InRange((float)page.Height, expectedPdfHeightMm * PointsPerMm - 0.6f, expectedPdfHeightMm * PointsPerMm + 0.6f);
        Assert.Contains("DOC-2026-088", page.Text);
        Assert.Contains("复核通过", page.Text);
    }

    [Fact]
    public void BarcodeBlock_JsonRoundTrip_PreservesPolymorphicKindAndEnums()
    {
        var template = new ReportTemplate
        {
            TemplateKey = "tpl-barcode-rt",
            Name = "条码序列化测试",
            Blocks =
            [
                new BarcodeBlock
                {
                    BlockId = "blk-c128",
                    Label = "单据条码",
                    Symbology = BarcodeSymbology.Code128,
                    FieldKey = "docNo",
                    WidthMm = 64f,
                    HeightMm = 18f,
                    Align = TextAlign.Center,
                    ShowValueText = true,
                    QuietZoneModules = 10
                },
                new BarcodeBlock
                {
                    BlockId = "blk-qr",
                    Label = "追溯二维码",
                    Symbology = BarcodeSymbology.QrCode,
                    ValueTemplate = "DOC:{{docNo}}|REV:{{rev}}",
                    WidthMm = 28f,
                    HeightMm = 28f,
                    Align = TextAlign.Right,
                    ShowValueText = false,
                    QrEccLevel = QrErrorCorrectionLevel.Q,
                    QuietZoneModules = 4,
                    CaptionTemplate = "扫码核验 {{docNo}}"
                }
            ]
        };

        var json = TenonJson.SerializeTemplate(template);
        Assert.Contains("\"kind\":\"barcode\"", json);
        Assert.Contains("\"symbology\":\"code128\"", json);
        Assert.Contains("\"symbology\":\"qrCode\"", json);
        Assert.Contains("\"qrEccLevel\":\"q\"", json);

        var restored = TenonJson.DeserializeTemplate(json);
        Assert.Equal(2, restored.Blocks.Count);
        var c128 = Assert.IsType<BarcodeBlock>(restored.Blocks[0]);
        Assert.Equal(BarcodeSymbology.Code128, c128.Symbology);
        Assert.Equal("docNo", c128.FieldKey);
        Assert.Equal(10, c128.QuietZoneModules);

        var qr = Assert.IsType<BarcodeBlock>(restored.Blocks[1]);
        Assert.Equal(BarcodeSymbology.QrCode, qr.Symbology);
        Assert.Equal("DOC:{{docNo}}|REV:{{rev}}", qr.ValueTemplate);
        Assert.Equal(QrErrorCorrectionLevel.Q, qr.QrEccLevel);
    }

    [Fact]
    public void BarcodeBlock_SchemaAndCatalogValidation_CatchesInvalidSourcesDimensionsAndFieldTypes()
    {
        var catalog = new DataCatalog
        {
            CatalogKey = "barcode-cat",
            Version = "1.0",
            Fields =
            [
                new FieldDescriptor { FieldKey = "codeText", Label = "编码文本", DataType = FieldDataType.String, Required = true },
                new FieldDescriptor { FieldKey = "amount", Label = "数量", DataType = FieldDataType.Number, Required = false }
            ]
        };

        var invalidTemplate = new ReportTemplate
        {
            TemplateKey = "tpl-barcode-invalid",
            Name = "非法条码结构",
            Blocks =
            [
                // 1. 既无 FieldKey 也无 ValueTemplate
                new BarcodeBlock { BlockId = "bc-none", Label = "无来源条码" },
                // 2. 同时设置了 FieldKey 与 ValueTemplate
                new BarcodeBlock { BlockId = "bc-both", Label = "双来源条码", FieldKey = "codeText", ValueTemplate = "{{codeText}}" },
                // 3. 宽高非法
                new BarcodeBlock { BlockId = "bc-size", Label = "零宽条码", FieldKey = "codeText", WidthMm = 0f, HeightMm = -5f },
                // 4. 静区越界（Code128 静区 < 4）
                new BarcodeBlock { BlockId = "bc-qz", Label = "窄静区条码", FieldKey = "codeText", QuietZoneModules = 1 },
                // 5. FieldKey 绑定到了 Number 字段（应报 FIELD_TYPE_MISMATCH）
                new BarcodeBlock { BlockId = "bc-num", Label = "数值字段条码", FieldKey = "amount" }
            ]
        };

        var diags = ReportRenderer.ValidateTemplate(invalidTemplate, catalog, BindingMode.Strict);

        Assert.Contains(diags, d => d.BlockId == "bc-none" && d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Contains(diags, d => d.BlockId == "bc-both" && d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Contains(diags, d => d.BlockId == "bc-size" && d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Contains(diags, d => d.BlockId == "bc-qz" && d.Code == DiagnosticCode.INVALID_SCHEMA);
        Assert.Contains(diags, d => d.BlockId == "bc-num" && d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH);
    }

    [Fact]
    public void BarcodeBlock_RuntimeValidation_BlocksMissingRequiredNonAsciiCode128AndUnreadableTinyDimensions()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        // 1. Code128 传入非 ASCII 中文字符 -> 阻断并建议改用 qrCode
        var nonAsciiTemplate = new ReportTemplate
        {
            TemplateKey = "tpl-c128-cjk",
            Name = "一维码中文阻断",
            Blocks =
            [
                new BarcodeBlock
                {
                    BlockId = "bc-cjk",
                    Label = "批次一维码",
                    Symbology = BarcodeSymbology.Code128,
                    FieldKey = "lotCode"
                }
            ]
        };
        var nonAsciiResult = renderer.Render(new RenderRequest
        {
            Template = nonAsciiTemplate,
            Data = JsonSerializer.SerializeToElement(new { lotCode = "批次-20261218" })
        });
        Assert.False(nonAsciiResult.Success);
        Assert.Contains(nonAsciiResult.Diagnostics, d =>
            d.BlockId == "bc-cjk" &&
            d.Severity == DiagnosticSeverity.Error &&
            d.Suggestion == "qrCode");

        // 2. Code128 宽度过小导致单条模块低于 0.12mm 物理可读下限 -> 报 BLOCK_OVERFLOW_PAGE 阻断，绝不静默挤成黑块
        var tinyC128Template = new ReportTemplate
        {
            TemplateKey = "tpl-c128-tiny",
            Name = "过窄一维码阻断",
            Blocks =
            [
                new BarcodeBlock
                {
                    BlockId = "bc-tiny-1d",
                    Label = "过窄条码",
                    Symbology = BarcodeSymbology.Code128,
                    ValueTemplate = "LOT-20261218-LINE01-SHIFT-A-SEQ-00099",
                    WidthMm = 12f,
                    HeightMm = 15f
                }
            ]
        };
        var tinyC128Result = renderer.Render(new RenderRequest
        {
            Template = tinyC128Template,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.False(tinyC128Result.Success);
        Assert.Contains(tinyC128Result.Diagnostics, d =>
            d.BlockId == "bc-tiny-1d" &&
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE);

        // 3. QrCode 尺寸过小导致单模块低于 0.20mm 物理可读下限 -> 报 BLOCK_OVERFLOW_PAGE 阻断
        var tinyQrTemplate = new ReportTemplate
        {
            TemplateKey = "tpl-qr-tiny",
            Name = "过小二维码阻断",
            Blocks =
            [
                new BarcodeBlock
                {
                    BlockId = "bc-tiny-qr",
                    Label = "过小二维码",
                    Symbology = BarcodeSymbology.QrCode,
                    ValueTemplate = "https://trace.example.invalid/verify/20261218/batch-00088192-release-approved",
                    WidthMm = 5f,
                    HeightMm = 5f,
                    ShowValueText = false
                }
            ]
        };
        var tinyQrResult = renderer.Render(new RenderRequest
        {
            Template = tinyQrTemplate,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.False(tinyQrResult.Success);
        Assert.Contains(tinyQrResult.Diagnostics, d =>
            d.BlockId == "bc-tiny-qr" &&
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE);

        // 4. 必填条码纯空白阻断，非必填条码为空时优雅跳过
        var optionalAndRequired = new ReportTemplate
        {
            TemplateKey = "tpl-bc-req",
            Name = "条码必填测试",
            Blocks =
            [
                new BarcodeBlock { BlockId = "bc-opt", Label = "可选条码", FieldKey = "optCode", Required = false },
                new BarcodeBlock { BlockId = "bc-req", Label = "必填条码", FieldKey = "reqCode", Required = true }
            ]
        };
        var missingReq = renderer.Render(new RenderRequest
        {
            Template = optionalAndRequired,
            Data = JsonSerializer.SerializeToElement(new { optCode = "   ", reqCode = "   " })
        });
        Assert.False(missingReq.Success);
        Assert.DoesNotContain(missingReq.Diagnostics, d => d.BlockId == "bc-opt");
        Assert.Contains(missingReq.Diagnostics, d => d.BlockId == "bc-req" && d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD);
    }

    [Fact]
    public void BarcodeBlock_RendersPureVectorPdfPaths_AndDecodesAccuratelyAt203DpiForCode128AndUtf8ChineseQrCode()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        const string expectedCode128 = "BATCH-20261218-01";
        const string expectedQrPayload = "批次:LOT-20261218|状态:检验合格|数量:100";

        var template = new ReportTemplate
        {
            TemplateKey = "tpl-vector-barcode",
            Name = "矢量条码与二维码验证",
            Page = new PageSettings
            {
                WidthMm = 100f,
                HeightMm = 100f,
                MarginTopMm = 6f,
                MarginRightMm = 6f,
                MarginBottomMm = 6f,
                MarginLeftMm = 6f
            },
            Blocks =
            [
                new BarcodeBlock
                {
                    BlockId = "blk-1d",
                    Label = "批次一维码",
                    Symbology = BarcodeSymbology.Code128,
                    FieldKey = "batchBarcode",
                    WidthMm = 76f,
                    HeightMm = 18f,
                    Align = TextAlign.Center,
                    ShowValueText = true,
                    CaptionTemplate = "内部流转码"
                },
                new BarcodeBlock
                {
                    BlockId = "blk-2d",
                    Label = "追溯二维码",
                    Symbology = BarcodeSymbology.QrCode,
                    ValueTemplate = "批次:{{lotNo}}|状态:{{qcStatus}}|数量:{{qty}}",
                    WidthMm = 32f,
                    HeightMm = 32f,
                    Align = TextAlign.Center,
                    ShowValueText = false,
                    QrEccLevel = QrErrorCorrectionLevel.M,
                    CaptionTemplate = "扫码查验追溯记录"
                }
            ]
        };

        var data = JsonSerializer.SerializeToElement(new
        {
            batchBarcode = expectedCode128,
            lotNo = "LOT-20261218",
            qcStatus = "检验合格",
            qty = 100
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.PdfBytes);
        Assert.Equal(1, result.PageCount);

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        var page = pdf.GetPage(1);

        // 1. 严禁内嵌任何光栅位图（0 张图片，100% 纯矢量矩形路径）
        Assert.Empty(page.GetImages());

        // 2. 人眼可读文本与图注完整保留为可检索文字
        Assert.Contains(expectedCode128, page.Text);
        Assert.Contains("内部流转码", page.Text);
        Assert.Contains("扫码查验追溯记录", page.Text);

        // 3. 将 PDF 页面内所有纯黑填充矢量路径按 203 DPI（约 8 dots/mm，工业热敏打印典型分辨率）光栅化后用 ZXing 实测扫码解码！
        var dpi = 203f;
        var scale = dpi / 72f;
        var pxW = (int)MathF.Ceiling((float)page.Width * scale);
        var pxH = (int)MathF.Ceiling((float)page.Height * scale);

        using var bitmap = new SKBitmap(pxW, pxH, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var blackPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.Black, IsAntialias = false };

            foreach (var path in page.Paths)
            {
                if (!path.IsFilled || path.FillColor is null)
                {
                    continue;
                }

                var (r, g, b) = path.FillColor.ToRGBValues();
                if (r > 0.05 || g > 0.05 || b > 0.05)
                {
                    continue;
                }

                var bbox = path.GetBoundingRectangle();
                if (bbox is null)
                {
                    continue;
                }

                var rect = bbox.Value;
                var left = (float)rect.Left * scale;
                var top = ((float)page.Height - (float)rect.Top) * scale;
                var width = (float)rect.Width * scale;
                var height = (float)rect.Height * scale;
                canvas.DrawRect(SKRect.Create(left, top, width, height), blackPaint);
            }
        }

        // 上部条区（0..30mm）裁切扫 Code128，下部码区（30..100mm）裁切扫 QRCode
        var splitY = (int)MathF.Round(31f * PointsPerMm * scale);
        var decoded1D = DecodeSubBitmap(bitmap, 0, 0, pxW, splitY, BarcodeFormat.CODE_128);
        Assert.Equal(expectedCode128, decoded1D);

        var decoded2D = DecodeSubBitmap(bitmap, 0, splitY, pxW, pxH - splitY, BarcodeFormat.QR_CODE);
        Assert.Equal(expectedQrPayload, decoded2D);
    }

    [Fact]
    public void BarcodeBlock_InsideGroupAndWithKeepWithNextTitle_PaginatesAndResolvesRootScopeCorrectly()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("default-cjk", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var template = new ReportTemplate
        {
            TemplateKey = "tpl-barcode-group-page",
            Name = "分组条码与防孤标题分页测试",
            Page = new PageSettings
            {
                WidthMm = 120f,
                HeightMm = 95f,
                MarginTopMm = 8f,
                MarginRightMm = 8f,
                MarginBottomMm = 8f,
                MarginLeftMm = 8f
            },
            Blocks =
            [
                new ParagraphBlock
                {
                    BlockId = "blk-filler",
                    Label = "占位说明",
                    TextTemplate = "第一段说明\n第二段说明\n第三段说明\n第四段说明\n第五段说明\n第六段说明\n第七段说明\n第八段说明",
                    FontSizePt = 10f
                },
                new TitleBlock
                {
                    BlockId = "blk-keep-title",
                    Label = "核验码标题",
                    TextTemplate = "单据核验条码区",
                    FontSizePt = 12f,
                    KeepWithNext = true
                },
                new GroupBlock
                {
                    BlockId = "blk-grp",
                    Label = "容器分组",
                    DatasetKey = "containers",
                    HeaderTemplate = "容器 {{@groupNumber}}：{{containerNo}}",
                    Children =
                    [
                        new BarcodeBlock
                        {
                            BlockId = "blk-grp-bc",
                            Label = "容器条码",
                            Symbology = BarcodeSymbology.Code128,
                            ValueTemplate = "{{@root.batchNo}}-{{containerNo}}",
                            WidthMm = 72f,
                            HeightMm = 14f,
                            ShowValueText = true
                        }
                    ]
                }
            ]
        };

        var data = JsonSerializer.SerializeToElement(new
        {
            batchNo = "LOT2612",
            containers = new[]
            {
                new { containerNo = "TANK01" },
                new { containerNo = "TANK02" }
            }
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(result.PdfBytes);
        Assert.True(result.PageCount >= 2);

        using var pdf = PdfDocument.Open(result.PdfBytes!);
        var page1Text = pdf.GetPage(1).Text;
        var page2Text = pdf.GetPage(2).Text;

        // KeepWithNext=true 的标题应随其后的分组与条码一同换至第 2 页，不孤立留在第 1 页末尾
        Assert.DoesNotContain("单据核验条码区", page1Text);
        Assert.Contains("单据核验条码区", page2Text);

        var allText = string.Concat(Enumerable.Range(1, pdf.NumberOfPages).Select(i => pdf.GetPage(i).Text));
        Assert.Contains("LOT2612-TANK01", allText);
        Assert.Contains("LOT2612-TANK02", allText);
    }

    private static string? DecodeSubBitmap(SKBitmap source, int x, int y, int width, int height, BarcodeFormat format)
    {
        var clampedY = Math.Clamp(y, 0, source.Height - 1);
        var clampedH = Math.Min(height, source.Height - clampedY);
        var luminance = new byte[width * clampedH];

        for (var row = 0; row < clampedH; row++)
        {
            for (var col = 0; col < width; col++)
            {
                var c = source.GetPixel(col + x, row + clampedY);
                luminance[row * width + col] = (byte)((c.Red * 30 + c.Green * 59 + c.Blue * 11) / 100);
            }
        }

        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = false,
            Options = new DecodingOptions
            {
                TryHarder = true,
                PossibleFormats = [format],
                CharacterSet = "UTF-8"
            }
        };

        return reader.Decode(new RGBLuminanceSource(luminance, width, clampedH, RGBLuminanceSource.BitmapFormat.Gray8))?.Text;
    }
}
