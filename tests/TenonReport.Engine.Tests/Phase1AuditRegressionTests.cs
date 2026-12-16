using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine.Fonts;
using TenonReport.Sample.Host;
using UglyToad.PdfPig;
using Xunit;

namespace TenonReport.Engine.Tests;

/// <summary>Codex 阶段 1 复核指出的 P0/P1 问题的针对性回归测试。</summary>
public sealed partial class Phase1AuditRegressionTests
{
    private static readonly JsonSerializerOptions Json = TenonJson.DefaultOptions;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"N(\d{2})")]
    private static partial Regex NonSplitMarker();

    [GeneratedRegex(@"S(\d{2})")]
    private static partial Regex SplitMarker();

    [GeneratedRegex(@"SUMMARY(\d{2})")]
    private static partial Regex SummaryMarker();

    private static ReportRenderer CreateRenderer(ReportFontRegistry registry)
    {
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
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

    private static int PageCount(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.NumberOfPages;
    }

    /// <summary>用若干行文字的段落把当前页填到只剩指定空间（每行 14pt，块间距 8pt，页内容高约 756.85pt）。</summary>
    private static ParagraphBlock Filler(int lines) => new()
    {
        BlockId = "blk-filler",
        Label = "填充",
        TextTemplate = string.Join("\n", Enumerable.Range(1, lines).Select(i => $"G{i:D2}"))
    };

    private static string Lines(string prefix, int count) =>
        string.Join("\n", Enumerable.Range(1, count).Select(i => $"{prefix}{i:D2}"));

    private static ReportTemplate TableTemplate(IReadOnlyList<ReportBlock> blocks) => new()
    {
        TemplateKey = "regression",
        Name = "回归",
        Page = new PageSettings { FontKey = "cjk-main" },
        Blocks = blocks
    };

    private static TableBlock TwoColumnTable(string emptyText = "暂无", bool splitSecondColumn = true) => new()
    {
        BlockId = "blk-table",
        Label = "明细",
        DatasetKey = "items",
        EmptyText = emptyText,
        Columns =
        [
            new TableColumn { ColumnId = "col-a", HeaderText = "表头甲", FieldKey = "a", WidthWeight = 1f },
            new TableColumn { ColumnId = "col-b", HeaderText = "表头乙", FieldKey = "b", WidthWeight = 9f, AllowRowSplit = splitSecondColumn }
        ]
    };

    [Fact]
    public void MixedSplittableRow_NeverTruncatesNonSplittableColumn_AndFailsWhenNonSplittableExceedsPage()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 填充后第 1 页只剩“表头 + 约 3 行”的空间：旧实现会画出表头并把 5 行不可拆列截成 3 行
        var template = TableTemplate([Filler(49), TwoColumnTable()]);
        var data = JsonSerializer.SerializeToElement(new
        {
            items = new[] { new { a = Lines("N", 5), b = Lines("S", 35) } }
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        var text = AllText(result.PdfBytes!);

        Assert.Equal(Enumerable.Range(1, 5), NonSplitMarker().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).Order());
        Assert.Equal(Enumerable.Range(1, 35), SplitMarker().Matches(text).Select(m => int.Parse(m.Groups[1].Value)).Order());

        // 不可拆列超过整页有效高度时必须明确失败，而不是静默丢字
        var tooTall = JsonSerializer.SerializeToElement(new
        {
            items = new[] { new { a = Lines("N", 95), b = Lines("S", 35) } }
        });
        var failed = renderer.Render(new RenderRequest { Template = TableTemplate([TwoColumnTable()]), Data = tooTall });
        Assert.False(failed.Success);
        Assert.Null(failed.PdfBytes);
        Assert.Contains(failed.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-table");
    }

    [Fact]
    public void KeepWithNextTitle_AndTableHeader_NeverStrandedOnPreviousPage_AndEmptyTableOverflowFails()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 子断言 1：标题不能孤零零留在第 1 页（旧实现只预留 24pt，未测量后继表头与首行）
        var titled = TableTemplate(
        [
            Filler(49),
            new TitleBlock { BlockId = "blk-title", Label = "标题", TextTemplate = "孤标题检测", KeepWithNext = true },
            TwoColumnTable(splitSecondColumn: false)
        ]);
        var oneRow = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "行一甲", b = "行一乙" } } });
        var titledResult = renderer.Render(new RenderRequest { Template = titled, Data = oneRow });
        Assert.True(titledResult.Success, string.Join("; ", titledResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(titledResult.PdfBytes!));
        Assert.DoesNotContain("孤标题检测", PageText(titledResult.PdfBytes!, 1));
        var titledPage2 = PageText(titledResult.PdfBytes!, 2);
        Assert.Contains("孤标题检测", titledPage2);
        Assert.Contains("表头甲", titledPage2);
        Assert.Contains("行一甲", titledPage2);

        // 子断言 2：页底只够“表头 + 1 行”，而首行是可拆长文本（首段至少 2 行）：表头不能留在第 1 页
        var splitTemplate = TableTemplate([Filler(50), TwoColumnTable()]);
        var splitData = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "单行", b = Lines("S", 10) } } });
        var splitResult = renderer.Render(new RenderRequest { Template = splitTemplate, Data = splitData });
        Assert.True(splitResult.Success, string.Join("; ", splitResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(splitResult.PdfBytes!));
        Assert.DoesNotContain("表头甲", PageText(splitResult.PdfBytes!, 1));
        var splitPage2 = PageText(splitResult.PdfBytes!, 2);
        Assert.Contains("表头甲", splitPage2);
        Assert.Contains("S01", splitPage2);

        // 子断言 3：空集合提示行过高，表头 + 提示行单页放不下 → 明确失败
        var hugeEmpty = TableTemplate([TwoColumnTable(emptyText: string.Join("\n", Enumerable.Range(1, 100).Select(i => $"空{i}")))]);
        var emptyResult = renderer.Render(new RenderRequest
        {
            Template = hugeEmpty,
            Data = JsonSerializer.SerializeToElement(new { items = Array.Empty<object>() })
        });
        Assert.False(emptyResult.Success);
        Assert.Null(emptyResult.PdfBytes);
        Assert.Contains(emptyResult.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE);
    }

    [Fact]
    public void TemplateValidator_ReportsAllCatalogErrorsWithoutEarlyExit_AndHandlesDuplicateCatalogKeys()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var template = TableTemplate(
        [
            new TableBlock
            {
                BlockId = "blk-bad-table",
                Label = "明细",
                DatasetKey = "missingSet",
                Columns = [new TableColumn { ColumnId = "col-a", HeaderText = "甲", FieldKey = "a" }],
                SummaryCells = [new TableSummaryCell { ColumnId = "col-a", FieldKey = "badSummaryField" }]
            },
            new FieldGridBlock
            {
                BlockId = "blk-bad-grid",
                Label = "主表",
                Items = [new FieldGridItem { ItemId = "fg-bad", Label = "坏", FieldKey = "badGridField" }]
            }
        ]);
        var catalog = new DataCatalog
        {
            CatalogKey = "c",
            Fields = [new FieldDescriptor { FieldKey = "orderNo", Label = "单号", DataType = FieldDataType.String }]
        };

        var result = renderer.Render(new RenderRequest
        {
            Template = template,
            Data = JsonSerializer.SerializeToElement(new { }),
            Catalog = catalog
        });

        Assert.False(result.Success);
        var missing = result.Diagnostics.Where(d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD).Select(d => d.FieldKey).Order().ToList();
        Assert.Equal(["badGridField", "badSummaryField", "missingSet"], missing);

        // 目录自身含重复 fieldKey：返回 INVALID_SCHEMA，不抛异常
        var duplicated = new DataCatalog
        {
            CatalogKey = "dup",
            Fields =
            [
                new FieldDescriptor { FieldKey = "dup", Label = "甲", DataType = FieldDataType.String },
                new FieldDescriptor { FieldKey = "dup", Label = "乙", DataType = FieldDataType.String }
            ]
        };
        var dupResult = renderer.Render(new RenderRequest
        {
            Template = TableTemplate([new TitleBlock { BlockId = "blk-t", Label = "标题", TextTemplate = "标题" }]),
            Data = JsonSerializer.SerializeToElement(new { }),
            Catalog = duplicated
        });
        Assert.False(dupResult.Success);
        Assert.Contains(dupResult.Diagnostics, d => d.Code == DiagnosticCode.INVALID_SCHEMA && d.FieldKey == "dup");
    }

    [Fact]
    public async Task HostAuth_MissingRoleHeaderIsForbidden_ExceptHealth()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        foreach (var url in new[] { "/api/templates", "/api/orders", "/api/published-templates", "/api/catalog" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task HostPublish_EnforcesExpectedRevision()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Add(Roles.Header, Roles.TemplateEditor);
            if (body is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(request);
        }

        var created = await Send(HttpMethod.Post, "/api/templates", new CreateTemplateRequest("rev-check", "版本校验", null));
        var detail = (await created.Content.ReadFromJsonAsync<TemplateDetail>(Json))!;
        Assert.Equal(1, detail.Revision);

        var saved = await Send(HttpMethod.Put, "/api/templates/rev-check/draft", new SaveDraftRequest(1, detail.Template));
        Assert.Equal(2, (await saved.Content.ReadFromJsonAsync<TemplateDetail>(Json))!.Revision);

        var stale = await Send(HttpMethod.Post, "/api/templates/rev-check/publish", new PublishTemplateRequest(1));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("REVISION_CONFLICT", await stale.Content.ReadAsStringAsync());

        var ok = await Send(HttpMethod.Post, "/api/templates/rev-check/publish", new PublishTemplateRequest(2));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    [Fact]
    public async Task HostArchiveIdempotency_RecoversFromInterruptedCommitWithoutDuplicateArchives()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        const string orderId = "PO-2026-0005";
        const string idempotencyKey = "crash-key-1";

        async Task<HttpResponseMessage> Send(HttpMethod method, string url, object? body = null, string? key = null)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Add(Roles.Header, Roles.BusinessUser);
            if (key is not null)
            {
                request.Headers.Add("Idempotency-Key", key);
            }

            if (body is not null)
            {
                request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
            }

            return await client.SendAsync(request);
        }

        var render = (await (await Send(HttpMethod.Post, $"/api/orders/{orderId}/render",
            new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, 1, "崩溃恢复"))).Content.ReadFromJsonAsync<RenderResponse>(Json))!;
        Assert.True(render.Success);
        var artifact = render.Artifact!;

        // 模拟：宿主写完幂等意图后进程崩溃，归档 PDF 与元数据都没来得及落盘
        string Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        var archiveId = $"arc-{Guid.NewGuid():N}";
        var record = new ArchiveRecord(archiveId, orderId, artifact.ArtifactId, "snap-v1", artifact.TemplateKey,
            artifact.TemplateVersionLabel, artifact.PageCount, artifact.PdfSha256, artifact.FileName,
            Roles.BusinessUser, DateTimeOffset.UtcNow, artifact.PurposeNote);
        var entry = new IdempotencyEntry(Hex($"{orderId}|{artifact.ArtifactId}|snap-v1"), record);
        var idemPath = Path.Combine(factory.StorageRoot, "idempotency", $"{Hex(idempotencyKey)}.json");
        await File.WriteAllTextAsync(idemPath, JsonSerializer.Serialize(entry, Json));
        Assert.False(File.Exists(Path.Combine(factory.StorageRoot, "archives", $"{archiveId}.json")));

        var retry = await Send(HttpMethod.Post, $"/api/orders/{orderId}/archives",
            new ArchiveRequest(artifact.ArtifactId, "snap-v1"), idempotencyKey);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(archiveId, (await retry.Content.ReadFromJsonAsync<ArchiveRecord>(Json))!.ArchiveId);

        var file = await Send(HttpMethod.Get, $"/api/archives/{archiveId}/file");
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(artifact.PdfSha256, Hex2(await file.Content.ReadAsByteArrayAsync()));

        var list = (await (await Send(HttpMethod.Get, $"/api/orders/{orderId}/archives")).Content.ReadFromJsonAsync<List<ArchiveRecord>>(Json))!;
        Assert.Single(list);
    }

    [Fact]
    public void SummaryRow_PreservesAllLinesAcrossPageBreak_AndFailsWhenSummaryExceedsSinglePage()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        static TableBlock TableWithSummary() => new()
        {
            BlockId = "blk-table",
            Label = "带汇总明细",
            DatasetKey = "items",
            Columns =
            [
                new TableColumn { ColumnId = "col-a", HeaderText = "列甲", FieldKey = "a", WidthWeight = 1f },
                new TableColumn { ColumnId = "col-b", HeaderText = "列乙", FieldKey = "b", WidthWeight = 9f }
            ],
            SummaryCells =
            [
                new TableSummaryCell { ColumnId = "col-a", Label = "合计" },
                new TableSummaryCell { ColumnId = "col-b", FieldKey = "summaryText" }
            ]
        };

        // 20 行汇总在首页放不下时移至第 2 页并 100% 保真输出
        var fitTemplate = TableTemplate([Filler(42), TableWithSummary()]);
        var fitData = JsonSerializer.SerializeToElement(new
        {
            items = new[] { new { a = "行1", b = "内容1" } },
            summaryText = Lines("SUMMARY", 20)
        });
        var fitResult = renderer.Render(new RenderRequest { Template = fitTemplate, Data = fitData });
        Assert.True(fitResult.Success, string.Join("; ", fitResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(fitResult.PdfBytes!));
        var summaryPageText = PageText(fitResult.PdfBytes!, 2);
        Assert.Equal(
            Enumerable.Range(1, 20),
            SummaryMarker().Matches(summaryPageText).Select(m => int.Parse(m.Groups[1].Value)).Order());

        // 100 行汇总超过单页有效高度：必须返回 BLOCK_OVERFLOW_PAGE，不得静默丢行
        var overflowTemplate = TableTemplate([TableWithSummary()]);
        var overflowData = JsonSerializer.SerializeToElement(new
        {
            items = new[] { new { a = "行1", b = "内容1" } },
            summaryText = Lines("SUMMARY", 100)
        });
        var overflowResult = renderer.Render(new RenderRequest { Template = overflowTemplate, Data = overflowData });
        Assert.False(overflowResult.Success);
        Assert.Null(overflowResult.PdfBytes);
        Assert.Contains(overflowResult.Diagnostics, d => d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-table");
    }

    [Fact]
    public void DuplicateSummaryColumn_ReturnsInvalidSchema_WithoutThrowing()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var template = TableTemplate(
        [
            new TableBlock
            {
                BlockId = "blk-table",
                Label = "重复汇总列",
                DatasetKey = "items",
                Columns = [new TableColumn { ColumnId = "col-a", HeaderText = "列甲", FieldKey = "a", WidthWeight = 1f }],
                SummaryCells =
                [
                    new TableSummaryCell { ColumnId = "col-a", Label = "汇总一" },
                    new TableSummaryCell { ColumnId = "col-a", Label = "汇总二" }
                ]
            }
        ]);
        var data = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "值" } } });

        // 不传目录与传目录两种调用均在 Schema 阶段返回 INVALID_SCHEMA 并带列定位
        foreach (var catalog in new DataCatalog?[]
                 {
                     null,
                     new DataCatalog
                     {
                         CatalogKey = "c",
                         Fields =
                         [
                             new FieldDescriptor
                             {
                                 FieldKey = "items",
                                 Label = "明细",
                                 DataType = FieldDataType.Collection,
                                 Children = [new FieldDescriptor { FieldKey = "a", Label = "甲", DataType = FieldDataType.String }]
                             }
                         ]
                     }
                 })
        {
            var result = renderer.Render(new RenderRequest { Template = template, Data = data, Catalog = catalog });
            Assert.False(result.Success);
            Assert.Null(result.PdfBytes);
            Assert.Contains(result.Diagnostics, d =>
                d.Code == DiagnosticCode.INVALID_SCHEMA &&
                d.Stage == RenderStage.Schema &&
                d.BlockId == "blk-table" &&
                d.ColumnId == "col-a");
        }
    }

    [Fact]
    public void KeepWithNext_FailsWhenUnsatisfiableOnSinglePage_AndRespectsChainedNextBlockThreshold()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 1. 30 行 18pt 标题 + 36pt 后继段落超单页：必须报 BLOCK_OVERFLOW_PAGE，不得把 TITLE30 留在第 1 页
        var tallTitleTemplate = TableTemplate(
        [
            new TitleBlock
            {
                BlockId = "blk-tall-title",
                Label = "超高标题",
                TextTemplate = Lines("TITLE", 30),
                FontSizePt = 18f,
                KeepWithNext = true
            },
            new ParagraphBlock
            {
                BlockId = "blk-after",
                Label = "后继段",
                TextTemplate = "后继正文",
                FontSizePt = 36f
            }
        ]);
        var tallTitleResult = renderer.Render(new RenderRequest
        {
            Template = tallTitleTemplate,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.False(tallTitleResult.Success);
        Assert.Null(tallTitleResult.PdfBytes);
        Assert.Contains(tallTitleResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-tall-title");

        // 2. 链式 KeepWithNext：标题 → 2 行 KeepWithNext 段落 → 表格，页底仅够“标题 + 1 行段落”时标题不得孤立留在第 1 页
        var chainedTemplate = TableTemplate(
        [
            Filler(48),
            new TitleBlock { BlockId = "blk-chain-title", Label = "链式标题", TextTemplate = "链式标题锚点", KeepWithNext = true },
            new ParagraphBlock { BlockId = "blk-chain-para", Label = "链式段落", TextTemplate = "链段一\n链段二", KeepWithNext = true },
            TwoColumnTable(splitSecondColumn: false)
        ]);
        var chainedData = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "行一甲", b = "行一乙" } } });
        var chainedResult = renderer.Render(new RenderRequest { Template = chainedTemplate, Data = chainedData });
        Assert.True(chainedResult.Success, string.Join("; ", chainedResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(chainedResult.PdfBytes!));
        Assert.DoesNotContain("链式标题锚点", PageText(chainedResult.PdfBytes!, 1));
        var chainPage2 = PageText(chainedResult.PdfBytes!, 2);
        Assert.Contains("链式标题锚点", chainPage2);
        Assert.Contains("链段一", chainPage2);
        Assert.Contains("链段二", chainPage2);
        Assert.Contains("表头甲", chainPage2);
        Assert.Contains("行一甲", chainPage2);

        // 3. 段落开启 KeepWithNext，末行 + 后继首段单页放不下 → 明确报 BLOCK_OVERFLOW_PAGE
        var hugeParaTemplate = TableTemplate(
        [
            new ParagraphBlock
            {
                BlockId = "blk-huge-para",
                Label = "超大段落",
                TextTemplate = "超大段",
                FontSizePt = 350f,
                KeepWithNext = true
            },
            new TitleBlock
            {
                BlockId = "blk-next-title",
                Label = "超大后继",
                TextTemplate = "后继",
                FontSizePt = 350f
            }
        ]);
        var hugeParaResult = renderer.Render(new RenderRequest
        {
            Template = hugeParaTemplate,
            Data = JsonSerializer.SerializeToElement(new { })
        });
        Assert.False(hugeParaResult.Success);
        Assert.Null(hugeParaResult.PdfBytes);
        Assert.Contains(hugeParaResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-huge-para");
    }

    [Fact]
    public void TableWithHeaderBindingAndRepeatDisabled_AllowsSplittableRowToAdvanceToFreshPage()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        var table = new TableBlock
        {
            BlockId = "blk-table",
            Label = "关闭表头开关",
            DatasetKey = "items",
            KeepHeaderWithFirstRow = false,
            RepeatHeaderOnPages = false,
            Columns =
            [
                new TableColumn { ColumnId = "col-a", HeaderText = "表头甲", FieldKey = "a", WidthWeight = 1f },
                new TableColumn { ColumnId = "col-b", HeaderText = "表头乙", FieldKey = "b", WidthWeight = 9f, AllowRowSplit = true }
            ]
        };

        // 51 行前置段落 + 关闭首行绑定与续页表头 + 75 行可拆正文：允许换到后续空白页，不误报 BLOCK_OVERFLOW_PAGE
        var template = TableTemplate([Filler(51), table]);
        var data = JsonSerializer.SerializeToElement(new
        {
            items = new[] { new { a = "甲", b = Lines("S", 75) } }
        });

        var result = renderer.Render(new RenderRequest { Template = template, Data = data });
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.True(PageCount(result.PdfBytes!) >= 3);
        Assert.Contains("表头甲", PageText(result.PdfBytes!, 1));

        var allText = AllText(result.PdfBytes!);
        Assert.Equal(
            Enumerable.Range(1, 75),
            SplitMarker().Matches(allText).Select(m => int.Parse(m.Groups[1].Value)).Order());
        Assert.Contains("（续", allText);
    }

    [Fact]
    public void CatalogValidation_RejectsNullChildrenBypass_AndForbidsScalarPathThroughCollection()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);

        // 1. 集合 Children=null 时按空目录校验，表格引用未声明列 a 必须被拒绝
        var nullChildrenCatalog = new DataCatalog
        {
            CatalogKey = "null-children",
            Fields =
            [
                new FieldDescriptor { FieldKey = "items", Label = "明细", DataType = FieldDataType.Collection, Children = null }
            ]
        };
        var tableTemplate = TableTemplate(
        [
            new TableBlock
            {
                BlockId = "blk-table",
                Label = "明细",
                DatasetKey = "items",
                Columns = [new TableColumn { ColumnId = "col-a", HeaderText = "甲", FieldKey = "a" }]
            }
        ]);
        var nullChildrenResult = renderer.Render(new RenderRequest
        {
            Template = tableTemplate,
            Data = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "值" } } }),
            Catalog = nullChildrenCatalog
        });
        Assert.False(nullChildrenResult.Success);
        Assert.Contains(nullChildrenResult.Diagnostics, d =>
            d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD &&
            d.Stage == RenderStage.Schema &&
            d.BlockId == "blk-table" &&
            d.ColumnId == "col-a" &&
            d.FieldKey == "a");

        // 2. 标量路径不得穿过集合访问子字段（标题占位、主表字段网格、表尾汇总均应报 FIELD_TYPE_MISMATCH）
        var collectionCatalog = new DataCatalog
        {
            CatalogKey = "with-children",
            Fields =
            [
                new FieldDescriptor
                {
                    FieldKey = "items",
                    Label = "明细",
                    DataType = FieldDataType.Collection,
                    Children =
                    [
                        new FieldDescriptor { FieldKey = "unitPrice", Label = "单价", DataType = FieldDataType.Number }
                    ]
                }
            ]
        };
        var traverseTemplate = TableTemplate(
        [
            new TitleBlock { BlockId = "blk-title", Label = "标题", TextTemplate = "价格 {{items.unitPrice}}" },
            new FieldGridBlock
            {
                BlockId = "blk-grid",
                Label = "主表",
                Items = [new FieldGridItem { ItemId = "fg-1", Label = "错绑", FieldKey = "items.unitPrice" }]
            },
            new TableBlock
            {
                BlockId = "blk-table",
                Label = "明细",
                DatasetKey = "items",
                Columns = [new TableColumn { ColumnId = "col-p", HeaderText = "单价", FieldKey = "unitPrice" }],
                SummaryCells = [new TableSummaryCell { ColumnId = "col-p", FieldKey = "items.unitPrice" }]
            }
        ]);
        var traverseResult = renderer.Render(new RenderRequest
        {
            Template = traverseTemplate,
            Data = JsonSerializer.SerializeToElement(new { items = new[] { new { unitPrice = 10m } } }),
            Catalog = collectionCatalog
        });
        Assert.False(traverseResult.Success);
        var mismatchBlocks = traverseResult.Diagnostics
            .Where(d => d.Code == DiagnosticCode.FIELD_TYPE_MISMATCH && d.Stage == RenderStage.Schema && d.FieldKey == "items.unitPrice")
            .Select(d => d.BlockId)
            .Order()
            .ToList();
        Assert.Equal(["blk-grid", "blk-table", "blk-title"], mismatchBlocks);
    }

    [Fact]
    public async Task HostOrdersList_FiltersRestrictedOrderMetadataForBusinessUser()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();

        async Task<string> GetOrdersRaw(string role)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, "/api/orders");
            req.Headers.Add(Roles.Header, role);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            return await resp.Content.ReadAsStringAsync();
        }

        var businessJson = await GetOrdersRaw(Roles.BusinessUser);
        Assert.Contains("PO-2026-0005", businessJson);
        Assert.Contains("PO-2026-0091", businessJson);
        Assert.DoesNotContain("PO-RESTRICTED-999", businessJson);
        Assert.DoesNotContain("受限采购单", businessJson);

        var adminJson = await GetOrdersRaw(Roles.Admin);
        Assert.Contains("PO-RESTRICTED-999", adminJson);
    }

    [Fact]
    public void HeaderAndFooterBands_RenderAllConfiguredLines_AndFailOnVerticalOverflowOrHorizontalOverlap()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var body = new ParagraphBlock { BlockId = "blk-body", Label = "正文", TextTemplate = "常规正文内容" };
        var emptyData = JsonSerializer.SerializeToElement(new { });

        // 1. 15mm 页脚包含两行左段文本：两行均应完整输出且可提取
        var multiLineFooter = new ReportTemplate
        {
            TemplateKey = "footer-multiline",
            Name = "多行页脚",
            Page = new PageSettings { FontKey = "cjk-main" },
            Footer = new HeaderFooterBand
            {
                LeftText = "FOOTER_FIRST\nFOOTER_SECOND",
                RightText = "第 {page} / {totalPages} 页",
                FontSizePt = 8.5f,
                HeightMm = 15f
            },
            Blocks = [body]
        };
        var okResult = renderer.Render(new RenderRequest { Template = multiLineFooter, Data = emptyData });
        Assert.True(okResult.Success, string.Join("; ", okResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(1, PageCount(okResult.PdfBytes!));
        var page1 = PageText(okResult.PdfBytes!, 1);
        Assert.Contains("FOOTER_FIRST", page1);
        Assert.Contains("FOOTER_SECOND", page1);

        // 2. 页脚高度 7mm 放不下 3 行文本 → 阻断报 BLOCK_OVERFLOW_PAGE，不得静默舍弃后续行
        var overflowFooter = new ReportTemplate
        {
            TemplateKey = "footer-overflow",
            Name = "超高页脚",
            Page = new PageSettings { FontKey = "cjk-main" },
            Footer = new HeaderFooterBand
            {
                LeftText = "LINE1\nLINE2\nLINE3",
                FontSizePt = 8.5f,
                HeightMm = 7f
            },
            Blocks = [body]
        };
        var overflowResult = renderer.Render(new RenderRequest { Template = overflowFooter, Data = emptyData });
        Assert.False(overflowResult.Success);
        Assert.Null(overflowResult.PdfBytes);
        Assert.Contains(overflowResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "page-footer");

        // 3. 页眉左段与右段在同一行横向重叠 → 阻断报 BLOCK_OVERFLOW_PAGE
        var overlapHeader = new ReportTemplate
        {
            TemplateKey = "header-overlap",
            Name = "重叠页眉",
            Page = new PageSettings { FontKey = "cjk-main" },
            Header = new HeaderFooterBand
            {
                LeftText = new string('左', 42),
                RightText = new string('右', 42),
                FontSizePt = 8.5f,
                HeightMm = 12f
            },
            Blocks = [body]
        };
        var overlapResult = renderer.Render(new RenderRequest { Template = overlapHeader, Data = emptyData });
        Assert.False(overlapResult.Success);
        Assert.Null(overlapResult.PdfBytes);
        Assert.Contains(overlapResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "page-header");
    }

    [Fact]
    public void KeepWithNext_LooksAcrossEmptyBlocks_ForBothTitleAndParagraphLastLine()
    {
        using var registry = new ReportFontRegistry();
        var renderer = CreateRenderer(registry);
        var emptyData = JsonSerializer.SerializeToElement(new { });

        // 1. 复现探针：51 行前置段落 + 14pt KeepWithNext 标题 + 空字段网格 + 空签字区 + 36pt 后继可见段落
        var titleAcrossEmpty = TableTemplate(
        [
            Filler(51),
            new TitleBlock { BlockId = "blk-orphan", Label = "标题", TextTemplate = "ORPHAN_TITLE", FontSizePt = 14f, KeepWithNext = true },
            new FieldGridBlock { BlockId = "blk-empty-grid", Label = "空网格", Items = [] },
            new SignatureGridBlock { BlockId = "blk-empty-sig", Label = "空签字", Slots = [] },
            new ParagraphBlock { BlockId = "blk-next", Label = "后继可见", TextTemplate = "NEXT_VISIBLE", FontSizePt = 36f }
        ]);
        var titleResult = renderer.Render(new RenderRequest { Template = titleAcrossEmpty, Data = emptyData });
        Assert.True(titleResult.Success, string.Join("; ", titleResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(titleResult.PdfBytes!));
        Assert.DoesNotContain("ORPHAN_TITLE", PageText(titleResult.PdfBytes!, 1));
        var titlePage2 = PageText(titleResult.PdfBytes!, 2);
        Assert.Contains("ORPHAN_TITLE", titlePage2);
        Assert.Contains("NEXT_VISIBLE", titlePage2);

        // 2. 段落末行跨过空区块与后继可见区块保持同页
        var paraAcrossEmpty = TableTemplate(
        [
            Filler(48),
            new ParagraphBlock
            {
                BlockId = "blk-keep-para",
                Label = "连段",
                TextTemplate = "PARA_1\nPARA_2\nPARA_3\nPARA_LAST",
                FontSizePt = 10f,
                KeepWithNext = true
            },
            new FieldGridBlock { BlockId = "blk-empty-grid", Label = "空网格", Items = [] },
            new ParagraphBlock { BlockId = "blk-next", Label = "后继可见", TextTemplate = "NEXT_AFTER_PARA", FontSizePt = 36f }
        ]);
        var paraResult = renderer.Render(new RenderRequest { Template = paraAcrossEmpty, Data = emptyData });
        Assert.True(paraResult.Success, string.Join("; ", paraResult.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, PageCount(paraResult.PdfBytes!));
        Assert.DoesNotContain("PARA_LAST", PageText(paraResult.PdfBytes!, 1));
        var paraPage2 = PageText(paraResult.PdfBytes!, 2);
        Assert.Contains("PARA_LAST", paraPage2);
        Assert.Contains("NEXT_AFTER_PARA", paraPage2);
    }

    [Fact]
    public void SingleGlyphHorizontalOverflow_FailsInHeaderFooterAndBlocks_AndJustFittingGlyphStaysInsideContentBounds()
    {
        using var registry = new ReportFontRegistry();
        registry.RegisterFontFromFiles("latin-main", TestFontFixture.ResolveLatinOnlyFontPath());
        registry.RegisterFontFromFiles("cjk-main", TestFontFixture.ResolveCjkStaticFontPath());
        var renderer = new ReportRenderer(registry);

        var narrowPage = new PageSettings
        {
            WidthMm = 55f,
            HeightMm = 297f,
            MarginTopMm = 14f,
            MarginRightMm = 10f,
            MarginBottomMm = 16f,
            MarginLeftMm = 10f,
            FontKey = "latin-main"
        };
        var body = new ParagraphBlock { BlockId = "blk-body", Label = "Body", TextTemplate = "BODY" };
        var emptyData = JsonSerializer.SerializeToElement(new { });

        // 1. 复现第四轮探针：55mm 窄纸、左右边距 10mm（有效宽约 99.21pt），页脚 180pt Arial 'W'（宽约 170pt）必须报 BLOCK_OVERFLOW_PAGE
        var wideFooter = new ReportTemplate
        {
            TemplateKey = "wide-footer",
            Name = "Wide Footer",
            Page = narrowPage,
            Footer = new HeaderFooterBand { LeftText = "W", FontSizePt = 180f, HeightMm = 100f },
            Blocks = [body]
        };
        var wideFooterResult = renderer.Render(new RenderRequest { Template = wideFooter, Data = emptyData });
        Assert.False(wideFooterResult.Success);
        Assert.Null(wideFooterResult.PdfBytes);
        Assert.Contains(wideFooterResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "page-footer");

        // 2. 页眉右侧 180pt 'W' 同样阻断并指向 page-header
        var wideHeader = new ReportTemplate
        {
            TemplateKey = "wide-header",
            Name = "Wide Header",
            Page = narrowPage,
            Header = new HeaderFooterBand { RightText = "W", FontSizePt = 180f, HeightMm = 100f },
            Blocks = [body]
        };
        var wideHeaderResult = renderer.Render(new RenderRequest { Template = wideHeader, Data = emptyData });
        Assert.False(wideHeaderResult.Success);
        Assert.Null(wideHeaderResult.PdfBytes);
        Assert.Contains(wideHeaderResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "page-header");

        // 3. 正文标题 180pt 'W' 与超窄明细表列也应阻断，不得绘出边界
        var wideTitle = new ReportTemplate
        {
            TemplateKey = "wide-title",
            Name = "Wide Title",
            Page = narrowPage,
            Blocks = [new TitleBlock { BlockId = "blk-wide-title", Label = "Wide", TextTemplate = "W", FontSizePt = 180f }]
        };
        var wideTitleResult = renderer.Render(new RenderRequest { Template = wideTitle, Data = emptyData });
        Assert.False(wideTitleResult.Success);
        Assert.Null(wideTitleResult.PdfBytes);
        Assert.Contains(wideTitleResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE && d.BlockId == "blk-wide-title");

        var narrowColTable = new ReportTemplate
        {
            TemplateKey = "narrow-col",
            Name = "Narrow Col",
            Page = narrowPage with { FontKey = "cjk-main" },
            Blocks =
            [
                new TableBlock
                {
                    BlockId = "blk-narrow-table",
                    Label = "窄列",
                    DatasetKey = "items",
                    Columns =
                    [
                        new TableColumn { ColumnId = "col-tiny", HeaderText = "甲", FieldKey = "a", WidthWeight = 0.1f },
                        new TableColumn { ColumnId = "col-wide", HeaderText = "乙", FieldKey = "b", WidthWeight = 10f }
                    ]
                }
            ]
        };
        var narrowColResult = renderer.Render(new RenderRequest
        {
            Template = narrowColTable,
            Data = JsonSerializer.SerializeToElement(new { items = new[] { new { a = "字", b = "正常" } } })
        });
        Assert.False(narrowColResult.Success);
        Assert.Null(narrowColResult.PdfBytes);
        Assert.Contains(narrowColResult.Diagnostics, d =>
            d.Code == DiagnosticCode.BLOCK_OVERFLOW_PAGE &&
            d.BlockId == "blk-narrow-table" &&
            d.ColumnId == "col-tiny");

        // 4. 恰好可容纳的正例：55mm 窄纸、左右边距 10mm，页脚 100pt Arial 'W'（宽约 94.4pt <= 99.21pt），核验 PDF 字形几何框在有效内容区内
        var fitFooter = new ReportTemplate
        {
            TemplateKey = "fit-footer",
            Name = "Fit Footer",
            Page = narrowPage,
            Footer = new HeaderFooterBand { LeftText = "W", FontSizePt = 100f, HeightMm = 100f },
            Blocks = [body]
        };
        var fitResult = renderer.Render(new RenderRequest { Template = fitFooter, Data = emptyData });
        Assert.True(fitResult.Success, string.Join("; ", fitResult.Diagnostics.Select(d => d.Message)));
        Assert.NotNull(fitResult.PdfBytes);

        using var pdf = PdfDocument.Open(fitResult.PdfBytes!);
        var page = pdf.GetPage(1);
        var wLetter = Assert.Single(page.Letters, l => l.Value == "W");
        const double ptsPerMm = 72.0 / 25.4;
        var contentLeft = 10.0 * ptsPerMm;
        var contentRight = (55.0 - 10.0) * ptsPerMm;
        Assert.True(wLetter.BoundingBox.Left >= contentLeft - 1.0,
            $"Glyph left {wLetter.BoundingBox.Left:F2} < contentLeft {contentLeft:F2}");
        Assert.True(wLetter.BoundingBox.Right <= contentRight + 1.0,
            $"Glyph right {wLetter.BoundingBox.Right:F2} > contentRight {contentRight:F2}");
        Assert.True(wLetter.BoundingBox.Right <= page.Width,
            $"Glyph right {wLetter.BoundingBox.Right:F2} > pageWidth {page.Width:F2}");
        Assert.True(wLetter.BoundingBox.Bottom >= 0.0 && wLetter.BoundingBox.Top <= page.Height);
    }

    private static string Hex2(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
