using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using TenonReport.Contracts;
using TenonReport.Sample.Host;
using Xunit;

namespace TenonReport.Engine.Tests;

public sealed class HostFactory(string? storageRoot = null) : WebApplicationFactory<Program>
{
    public string StorageRoot { get; } = storageRoot ?? Path.Combine(
        TestFontFixture.ResolveSampleOutputDirectory(), "..", "host-tests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("SampleHost:StorageRoot", Path.GetFullPath(StorageRoot));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            if (Directory.Exists(StorageRoot))
            {
                Directory.Delete(StorageRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // 测试目录位于已忽略的 TestResults 下，清理失败不影响结果
        }
    }
}

public sealed class SampleHostIntegrationTests
{
    private static readonly JsonSerializerOptions Json = TenonJson.DefaultOptions;

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string url,
        string? role = null,
        object? body = null,
        string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (role is not null)
        {
            request.Headers.Add(Roles.Header, role);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(Json))!;

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static async Task<string> ReadErrorCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("error").GetProperty("code").GetString()!;
    }

    [Fact]
    public async Task TemplateLifecycle_SaveReopenRevisionConflictAndDuplicate()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        var seed = SampleDomainData.CreateSeedPurchaseOrderTemplate();

        var created = await SendAsync(client, HttpMethod.Post, "/api/templates", Roles.TemplateEditor,
            new CreateTemplateRequest("my-po", "我的采购单", null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var detail = await ReadAsync<TemplateDetail>(created);
        Assert.Equal(1, detail.Revision);
        Assert.Empty(detail.Template.Blocks);

        var saved = await SendAsync(client, HttpMethod.Put, "/api/templates/my-po/draft", Roles.TemplateEditor,
            new SaveDraftRequest(1, seed));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(2, (await ReadAsync<TemplateDetail>(saved)).Revision);

        var reopened = await ReadAsync<TemplateDetail>(
            await SendAsync(client, HttpMethod.Get, "/api/templates/my-po", Roles.TemplateEditor));
        Assert.Equal(2, reopened.Revision);
        Assert.Equal(seed.Blocks.Count, reopened.Template.Blocks.Count);
        Assert.Equal(
            JsonSerializer.Serialize(seed.Blocks, Json),
            JsonSerializer.Serialize(reopened.Template.Blocks, Json));

        var table = Assert.IsType<TableBlock>(reopened.Template.Blocks.Single(b => b is TableBlock));
        Assert.Equal(2, table.Columns.Single(c => c.ColumnId == "col-unitPrice").Format?.Decimals);
        Assert.Equal(
            seed.Blocks.OfType<TableBlock>().Single().Columns.Select(c => (c.ColumnId, c.WidthWeight)),
            table.Columns.Select(c => (c.ColumnId, c.WidthWeight)));

        var stale = await SendAsync(client, HttpMethod.Put, "/api/templates/my-po/draft", Roles.TemplateEditor,
            new SaveDraftRequest(1, seed));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("REVISION_CONFLICT", await ReadErrorCodeAsync(stale));

        var copy = await SendAsync(client, HttpMethod.Post, "/api/templates", Roles.TemplateEditor,
            new CreateTemplateRequest("my-po-copy", "我的采购单（副本）", "my-po"));
        Assert.Equal(HttpStatusCode.Created, copy.StatusCode);
        var copyDetail = await ReadAsync<TemplateDetail>(copy);
        Assert.Equal(seed.Blocks.Count, copyDetail.Template.Blocks.Count);
        Assert.Equal("my-po-copy", copyDetail.Template.TemplateKey);

        var invalidKey = await SendAsync(client, HttpMethod.Post, "/api/templates", Roles.TemplateEditor,
            new CreateTemplateRequest("../evil", "x", null));
        Assert.Equal(HttpStatusCode.BadRequest, invalidKey.StatusCode);
    }

    [Fact]
    public async Task DesignerPreview_ProducesImmutableArtifactsWithMatchingHashAndLocatesErrors()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        var seed = SampleDomainData.CreateSeedPurchaseOrderTemplate();

        async Task<RenderResponse> Preview(string sampleKey) =>
            await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, "/api/designer/preview", Roles.TemplateEditor,
                new PreviewRequest("purchase-order-default", 1, seed, sampleKey)));

        var five = await Preview("sample-5");
        Assert.True(five.Success);
        Assert.Equal(1, five.Artifact!.PageCount);
        var fiveFile = await SendAsync(client, HttpMethod.Get, $"/api/artifacts/{five.Artifact.ArtifactId}/file", Roles.TemplateEditor);
        Assert.Equal("application/pdf", fiveFile.Content.Headers.ContentType?.MediaType);
        Assert.Equal(five.Artifact.PdfSha256, Sha256(await fiveFile.Content.ReadAsByteArrayAsync()));

        var ninetyOne = await Preview("sample-91");
        Assert.True(ninetyOne.Success);
        Assert.True(ninetyOne.Artifact!.PageCount >= 3);
        var file91 = await SendAsync(client, HttpMethod.Get, $"/api/artifacts/{ninetyOne.Artifact.ArtifactId}/file", Roles.TemplateEditor);
        Assert.Equal(ninetyOne.Artifact.PdfSha256, Sha256(await file91.Content.ReadAsByteArrayAsync()));

        var empty = await Preview("sample-empty");
        Assert.True(empty.Success);

        var broken = await Preview("sample-missing-qty");
        Assert.False(broken.Success);
        Assert.Null(broken.Artifact);
        var diag = Assert.Single(broken.Diagnostics, d => d.Code == DiagnosticCode.MISSING_REQUIRED_FIELD);
        Assert.Equal("blk-detail-table", diag.BlockId);
        Assert.Equal("col-quantity", diag.ColumnId);
        Assert.Equal("quantity", diag.FieldKey);

        var unknown = await SendAsync(client, HttpMethod.Post, "/api/designer/preview", Roles.TemplateEditor,
            new PreviewRequest("purchase-order-default", 1, seed, "no-such-sample"));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task FormalArchive_IsIdempotentAndHistoricalBytesStayImmutableAfterRepublish()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        const string orderId = "PO-2026-0005";

        async Task<RenderResponse> RenderOrder(int? version) =>
            await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/render", Roles.BusinessUser,
                new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, version, "归档用途")));

        var v1 = await RenderOrder(1);
        Assert.True(v1.Success);
        Assert.Equal("formalCandidate", v1.Artifact!.Purpose);
        Assert.Equal("v1", v1.Artifact.TemplateVersionLabel);

        // 缺少 Idempotency-Key
        var noKey = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(v1.Artifact.ArtifactId, "snap-v1"));
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);

        // 样张不能归档
        var preview = await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, "/api/designer/preview", Roles.TemplateEditor,
            new PreviewRequest(SampleDomainData.DefaultTemplateKey, 1, SampleDomainData.CreateSeedPurchaseOrderTemplate(), "sample-5")));
        var previewArchive = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(preview.Artifact!.ArtifactId, "snap-v1"), "key-preview");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, previewArchive.StatusCode);
        Assert.Equal("INVALID_ARTIFACT_PURPOSE", await ReadErrorCodeAsync(previewArchive));

        // 版次不一致
        var staleSnapshot = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(v1.Artifact.ArtifactId, "snap-v0"), "key-stale");
        Assert.Equal(HttpStatusCode.Conflict, staleSnapshot.StatusCode);
        Assert.Equal("SNAPSHOT_CONFLICT", await ReadErrorCodeAsync(staleSnapshot));

        // 首次归档 201，同 key 同内容重放 200 且为同一条记录
        var first = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(v1.Artifact.ArtifactId, "snap-v1"), "key-1");
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var archive = await ReadAsync<ArchiveRecord>(first);

        var replay = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(v1.Artifact.ArtifactId, "snap-v1"), "key-1");
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(archive.ArchiveId, (await ReadAsync<ArchiveRecord>(replay)).ArchiveId);

        // 同 key 换内容 → 422
        var another = await RenderOrder(1);
        var reused = await SendAsync(client, HttpMethod.Post, $"/api/orders/{orderId}/archives", Roles.BusinessUser,
            new ArchiveRequest(another.Artifact!.ArtifactId, "snap-v1"), "key-1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", await ReadErrorCodeAsync(reused));
        Assert.Single(await ReadAsync<List<ArchiveRecord>>(
            await SendAsync(client, HttpMethod.Get, $"/api/orders/{orderId}/archives", Roles.BusinessUser)));

        // 修改草稿标题并发布 v2
        var draft = await ReadAsync<TemplateDetail>(await SendAsync(client, HttpMethod.Get,
            $"/api/templates/{SampleDomainData.DefaultTemplateKey}", Roles.TemplateEditor));
        var retitled = draft.Template with
        {
            Blocks = draft.Template.Blocks
                .Select(b => b is TitleBlock t ? t with { TextTemplate = "采购订单（第二版模板）" } : b)
                .ToList()
        };
        var saved = await SendAsync(client, HttpMethod.Put, $"/api/templates/{SampleDomainData.DefaultTemplateKey}/draft",
            Roles.TemplateEditor, new SaveDraftRequest(draft.Revision, retitled));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var savedDetail = await ReadAsync<TemplateDetail>(saved);
        var published = await SendAsync(client, HttpMethod.Post, $"/api/templates/{SampleDomainData.DefaultTemplateKey}/publish",
            Roles.TemplateEditor, new PublishTemplateRequest(savedDetail.Revision));
        Assert.Equal(HttpStatusCode.Created, published.StatusCode);

        var v2 = await RenderOrder(null);
        Assert.True(v2.Success);
        Assert.Equal("v2", v2.Artifact!.TemplateVersionLabel);
        Assert.NotEqual(v1.Artifact.PdfSha256, v2.Artifact.PdfSha256);

        // 历史归档字节与归档时指纹一致
        var historical = await SendAsync(client, HttpMethod.Get, $"/api/archives/{archive.ArchiveId}/file", Roles.BusinessUser);
        Assert.Equal(HttpStatusCode.OK, historical.StatusCode);
        Assert.Equal(archive.PdfSha256, Sha256(await historical.Content.ReadAsByteArrayAsync()));
        Assert.Equal(v1.Artifact.PdfSha256, archive.PdfSha256);
    }

    [Fact]
    public async Task Authorization_IsEnforcedOnEveryEndpointIncludingFileRetrieval()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        var seed = SampleDomainData.CreateSeedPurchaseOrderTemplate();

        // 业务用户不能编辑模板
        var businessSave = await SendAsync(client, HttpMethod.Put, "/api/templates/purchase-order-default/draft", Roles.BusinessUser,
            new SaveDraftRequest(1, seed));
        Assert.Equal(HttpStatusCode.Forbidden, businessSave.StatusCode);
        Assert.Equal("FORBIDDEN", await ReadErrorCodeAsync(businessSave));

        // 模板编辑者不能出业务单据
        var editorRender = await SendAsync(client, HttpMethod.Post, "/api/orders/PO-2026-0005/render", Roles.TemplateEditor,
            new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, 1, null));
        Assert.Equal(HttpStatusCode.Forbidden, editorRender.StatusCode);

        // guest 一律拒绝
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/api/orders", Roles.Guest)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(client, HttpMethod.Get, "/api/templates", Roles.Guest)).StatusCode);

        // 业务用户直接访问受限单据
        var businessRestricted = await SendAsync(client, HttpMethod.Post, "/api/orders/PO-RESTRICTED-999/render", Roles.BusinessUser,
            new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, 1, null));
        Assert.Equal(HttpStatusCode.Forbidden, businessRestricted.StatusCode);

        // admin 生成受限单据制品与归档，随后业务用户凭 id 领取文件必须被拒绝
        var adminRender = await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, "/api/orders/PO-RESTRICTED-999/render", Roles.Admin,
            new OrderRenderRequest(SampleDomainData.DefaultTemplateKey, 1, null)));
        Assert.True(adminRender.Success);
        var adminArchiveResponse = await SendAsync(client, HttpMethod.Post, "/api/orders/PO-RESTRICTED-999/archives", Roles.Admin,
            new ArchiveRequest(adminRender.Artifact!.ArtifactId, "snap-v1"), "restricted-1");
        Assert.Equal(HttpStatusCode.Created, adminArchiveResponse.StatusCode);
        var adminArchive = await ReadAsync<ArchiveRecord>(adminArchiveResponse);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(client, HttpMethod.Get, $"/api/artifacts/{adminRender.Artifact.ArtifactId}/file", Roles.BusinessUser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(client, HttpMethod.Get, $"/api/archives/{adminArchive.ArchiveId}/file", Roles.BusinessUser)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(client, HttpMethod.Get, "/api/orders/PO-RESTRICTED-999/archives", Roles.BusinessUser)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(client, HttpMethod.Get, $"/api/archives/{adminArchive.ArchiveId}/file", Roles.Admin)).StatusCode);

        // 设计样张只有模板编辑权可领取
        var preview = await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, "/api/designer/preview", Roles.TemplateEditor,
            new PreviewRequest(SampleDomainData.DefaultTemplateKey, 1, seed, "sample-5")));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(client, HttpMethod.Get, $"/api/artifacts/{preview.Artifact!.ArtifactId}/file", Roles.BusinessUser)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(client, HttpMethod.Get, $"/api/artifacts/{preview.Artifact.ArtifactId}/file", Roles.TemplateEditor)).StatusCode);

        // 非法 id 不得穿越目录
        Assert.Equal(HttpStatusCode.NotFound,
            (await SendAsync(client, HttpMethod.Get, "/api/artifacts/..%2F..%2Fsecret/file", Roles.Admin)).StatusCode);
    }

    [Fact]
    public void ExpiredCandidateArtifact_CannotBeArchived_ButReplayStillReturnsOriginalRecord()
    {
        var root = Path.Combine(TestFontFixture.ResolveSampleOutputDirectory(), "..", "host-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HostStorageService(root);
            var meta = store.SaveArtifact(
                new ArtifactMeta("art-" + Guid.NewGuid().ToString("N"), "formalCandidate", "PO-X", "snap-v1", "tpl", "v1", "hash",
                    1, string.Empty, "x.pdf", "ds", DateTimeOffset.UtcNow.AddHours(-30), "用途"),
                [37, 80, 68, 70]);

            var expired = Assert.Throws<HostRuleException>(() =>
                store.CreateArchive("k-expired", "payload", meta, "snap-v1", Roles.Admin, TimeSpan.FromHours(24)));
            Assert.Equal("ARTIFACT_EXPIRED", expired.Code);
            Assert.Equal(409, expired.StatusCode);

            var fresh = store.CreateArchive("k-ok", "payload", meta, "snap-v1", Roles.Admin, TimeSpan.FromDays(3));
            Assert.False(fresh.Replayed);
            Assert.Equal("用途", fresh.Record.PurposeNote);

            // 幂等重放不再受时效限制，返回原记录
            var replay = store.CreateArchive("k-ok", "payload", meta, "snap-v1", Roles.Admin, TimeSpan.Zero);
            Assert.True(replay.Replayed);
            Assert.Equal(fresh.Record.ArchiveId, replay.Record.ArchiveId);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CatalogRename_DoesNotBreakTemplateBindings()
    {
        using var factory = new HostFactory();
        var client = factory.CreateClient();
        var seed = SampleDomainData.CreateSeedPurchaseOrderTemplate();

        var rename = await SendAsync(client, HttpMethod.Patch, "/api/catalogs/purchase-order/fields/quantity", Roles.TemplateEditor,
            new RenameFieldRequest("实收数量"));
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        var catalog = await ReadAsync<DataCatalog>(await SendAsync(client, HttpMethod.Get, "/api/catalog", Roles.TemplateEditor));
        var items = catalog.Fields.Single(f => f.FieldKey == "items");
        Assert.Equal("实收数量", items.Children!.Single(c => c.FieldKey == "quantity").Label);

        var preview = await ReadAsync<RenderResponse>(await SendAsync(client, HttpMethod.Post, "/api/designer/preview", Roles.TemplateEditor,
            new PreviewRequest(SampleDomainData.DefaultTemplateKey, 1, seed, "sample-5")));
        Assert.True(preview.Success);
    }
}
