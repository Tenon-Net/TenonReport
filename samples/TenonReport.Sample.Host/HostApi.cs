using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TenonReport.Contracts;
using TenonReport.Engine;

namespace TenonReport.Sample.Host;

public sealed record CreateTemplateRequest(string? TemplateKey, string Name, string? SourceTemplateKey, string? CatalogKey = null);
public sealed record SaveDraftRequest(int ExpectedRevision, ReportTemplate Template, string? CatalogKey = null);
public sealed record PreviewRequest(string TemplateKey, int Revision, ReportTemplate Template, string SampleKey, string? CatalogKey = null);
public sealed record RenameFieldRequest(string Label);
public sealed record OrderRenderRequest(string TemplateKey, int? TemplateVersion, string? PurposeNote);
public sealed record ArchiveRequest(string ArtifactId, string ExpectedSnapshotVersion);
public sealed record PublishTemplateRequest(int ExpectedRevision);
public sealed record MigrateTemplateCatalogRequest(string CatalogKey);
public sealed record UpdateBindingPolicyRequest(BindingMode DesignerPreviewMode);

public sealed record RenderResponse(bool Success, ArtifactMeta? Artifact, IReadOnlyList<RenderDiagnostic> Diagnostics);

public static class Roles
{
    public const string Header = "X-Demo-Role";
    public const string Admin = "admin";
    public const string TemplateEditor = "template-editor";
    public const string BusinessUser = "business-user";
    public const string Guest = "guest";

    public static string Get(HttpContext context)
    {
        var raw = context.Request.Headers[Header].FirstOrDefault()?.Trim().ToLowerInvariant();
        return raw switch
        {
            // 缺少角色头一律按无权限处理（fail-closed），示例前端会显式发送当前角色
            null or "" => Guest,
            Admin => Admin,
            TemplateEditor => TemplateEditor,
            BusinessUser => BusinessUser,
            _ => Guest
        };
    }

    public static bool CanEditTemplates(string role) => role is Admin or TemplateEditor;

    public static bool CanAccessOrder(string role, OrderSnapshot order) => order.AllowedRoles.Contains(role);
}

/// <summary>示例宿主 REST 接口：鉴权、取数、调用报表引擎、保存制品与归档均由宿主负责。</summary>
public static class HostApi
{
    private static readonly SemaphoreSlim RenderGate = new(1, 1);

    public static void MapHostApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/health", () => Results.Ok(new { service = "TenonReport.Sample.Host", status = "ok" }));

        api.MapGet("/host/binding-policy", (HttpContext ctx, HostStorageService store) =>
        {
            if (Roles.Get(ctx) == Roles.Guest)
            {
                return Forbidden("需要登录角色权限。");
            }

            return Results.Ok(store.GetBindingPolicy());
        });

        api.MapPut("/host/binding-policy", (HttpContext ctx, HostStorageService store, UpdateBindingPolicyRequest body) =>
            Guard(ctx, role => role == Roles.Admin, "仅宿主管理员可调整服务端设计预览校验策略。")
            ?? (!Enum.IsDefined(body.DesignerPreviewMode)
                ? Error(400, "INVALID_BINDING_MODE", "未知的绑定校验模式。")
                : Results.Ok(store.SetDesignerPreviewBindingMode(body.DesignerPreviewMode))));

        // ───── 模板设计（需模板编辑权）─────

        api.MapGet("/catalog", (HttpContext ctx, HostStorageService store, string? catalogKey) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() => Results.Ok(store.GetCatalog(catalogKey))));

        api.MapPatch("/catalogs/{catalogKey}/fields/{fieldKey}", (HttpContext ctx, HostStorageService store, string catalogKey, string fieldKey, RenameFieldRequest body) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() => Results.Ok(store.RenameCatalogField(catalogKey, fieldKey, body.Label))));

        api.MapGet("/designer/samples", (HttpContext ctx, string? catalogKey) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Results.Ok(SampleDomainData.CreateDesignerSamples(catalogKey).Select(s => new { key = s.Key, label = s.Label, catalogKey = s.CatalogKey })));

        api.MapGet("/templates", (HttpContext ctx, HostStorageService store) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。") ?? Results.Ok(store.ListTemplates()));

        api.MapGet("/templates/{key}", (HttpContext ctx, HostStorageService store, string key) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? (store.GetTemplate(key) is { } detail ? Results.Ok(detail) : Error(404, "TEMPLATE_NOT_FOUND", $"找不到模板 '{key}'。")));

        api.MapPost("/templates", (HttpContext ctx, HostStorageService store, CreateTemplateRequest body) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() => Results.Json(store.CreateTemplate(body.TemplateKey, body.Name, body.SourceTemplateKey, body.CatalogKey), statusCode: 201)));

        api.MapPut("/templates/{key}/draft", (HttpContext ctx, HostStorageService store, string key, SaveDraftRequest body) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() => Results.Ok(store.SaveDraft(key, body.ExpectedRevision, body.Template, body.CatalogKey))));

        api.MapPost("/templates/{key}/publish", (HttpContext ctx, HostStorageService store, string key, PublishTemplateRequest body) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() => Results.Json(new { templateKey = key, version = store.Publish(key, body.ExpectedRevision) }, statusCode: 201)));

        api.MapPut("/templates/{key}/catalog-migration", (HttpContext ctx, HostStorageService store, string key, MigrateTemplateCatalogRequest body) =>
            Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。")
            ?? Run(() =>
            {
                var migratedCatalog = store.MigrateLegacyTemplateCatalog(key, body.CatalogKey);
                return Results.Ok(new { templateKey = key, catalogKey = migratedCatalog, detail = store.GetTemplate(key) });
            }));

        api.MapPost("/designer/preview", async (HttpContext ctx, HostStorageService store, ReportRenderer renderer, PreviewRequest body) =>
        {
            var denied = Guard(ctx, Roles.CanEditTemplates, "需要模板编辑权限。");
            if (denied is not null)
            {
                return denied;
            }

            var sample = SampleDomainData.FindDesignerSample(body.SampleKey);
            if (sample is null)
            {
                return Error(404, "SAMPLE_NOT_FOUND", $"找不到样例数据 '{body.SampleKey}'。");
            }

            if (!HostStorageService.IsValidTemplateKey(body.TemplateKey))
            {
                return Error(400, "INVALID_TEMPLATE_KEY", "模板标识不合法。");
            }

            var catalogKey = string.IsNullOrWhiteSpace(body.CatalogKey) ? sample.CatalogKey : body.CatalogKey.Trim();
            if (!string.Equals(catalogKey, sample.CatalogKey, StringComparison.Ordinal))
            {
                return Error(
                    422,
                    "SAMPLE_CATALOG_MISMATCH",
                    $"样例 '{body.SampleKey}' 属于字段目录 '{sample.CatalogKey}'，与当前目录 '{catalogKey}' 不一致。");
            }

            DataCatalog catalog;
            try
            {
                catalog = store.GetCatalog(catalogKey);
            }
            catch (HostRuleException ex)
            {
                return Error(ex.StatusCode, ex.Code, ex.Message);
            }

            var previewMode = store.GetBindingPolicy().DesignerPreviewMode;
            var template = body.Template with { TemplateKey = body.TemplateKey };
            var criteriaHash = Sha256Hex($"{body.TemplateKey}|{body.Revision}|{body.SampleKey}|{catalogKey}|{previewMode}|{TenonJson.SerializeTemplate(template)}");
            var meta = new ArtifactMeta(
                NewId("art"), "previewSample", null, null, body.TemplateKey, $"draft-r{body.Revision}", criteriaHash,
                0, string.Empty, $"preview-{body.SampleKey}.pdf", sample.Label, DateTimeOffset.UtcNow);

            return Results.Ok(await RenderAndStoreAsync(renderer, store, template, sample.Data, catalog, meta, previewMode));
        });

        // ───── 业务单据（需单据访问权）─────

        api.MapGet("/published-templates", (HttpContext ctx, HostStorageService store, string? catalogKey) =>
        {
            var role = Roles.Get(ctx);
            if (role == Roles.Guest)
            {
                return Forbidden("需要业务或模板权限。");
            }

            return Run(() => Results.Ok(store.ListPublishedTemplates(catalogKey)
                .Select(t => new
                {
                    templateKey = t.TemplateKey,
                    name = t.Name,
                    latestVersion = t.LatestVersion,
                    versions = t.Versions,
                    catalogKey = t.CatalogKey
                })));
        });

        api.MapGet("/orders", (HttpContext ctx) =>
        {
            var role = Roles.Get(ctx);
            if (role is not (Roles.Admin or Roles.BusinessUser))
            {
                return Forbidden("需要业务用户权限。");
            }

            // 列表按当前角色权限过滤，不向无权角色泄露受限单据的标题、版次或条数等元数据
            return Results.Ok(SampleDomainData.CreateOrders()
                .Where(o => Roles.CanAccessOrder(role, o))
                .Select(o => new
                {
                    orderId = o.OrderId,
                    title = o.Title,
                    snapshotVersion = o.SnapshotVersion,
                    itemCount = o.ItemCount,
                    restricted = o.Restricted
                }));
        });

        api.MapPost("/orders/{orderId}/render", async (HttpContext ctx, HostStorageService store, ReportRenderer renderer, string orderId, OrderRenderRequest body) =>
        {
            var (order, denied) = ResolveOrder(ctx, orderId);
            if (denied is not null)
            {
                return denied;
            }

            var published = store.GetPublished(body.TemplateKey, body.TemplateVersion);
            if (published is null)
            {
                return Error(422, "TEMPLATE_NOT_PUBLISHED", $"模板 '{body.TemplateKey}' 尚无可用的已发布版本。");
            }

            if (string.IsNullOrWhiteSpace(published.CatalogKey))
            {
                return Error(
                    422,
                    "LEGACY_CATALOG_MIGRATION_REQUIRED",
                    $"模板 '{body.TemplateKey}' (v{published.Version}) 尚未关联业务数据源，请先确认数据源后再生成。");
            }

            if (!string.Equals(published.CatalogKey, SampleDomainData.CatalogKey, StringComparison.Ordinal))
            {
                return Error(
                    422,
                    "TEMPLATE_CATALOG_MISMATCH",
                    $"模板 '{body.TemplateKey}' 属于 '{published.CatalogKey}' 数据源，不能用于采购单生成。");
            }

            var label = $"v{published.Version}";
            var criteriaHash = Sha256Hex($"{orderId}|{order!.SnapshotVersion}|{body.TemplateKey}|{published.Version}|{body.PurposeNote}");
            var meta = new ArtifactMeta(
                NewId("art"), "formalCandidate", orderId, order.SnapshotVersion, body.TemplateKey, label, criteriaHash,
                0, string.Empty, $"{orderId}-{body.TemplateKey}-{label}.pdf", order.Title, DateTimeOffset.UtcNow, body.PurposeNote);

            return Results.Ok(await RenderAndStoreAsync(renderer, store, published.Template, order.Data, store.GetCatalog(SampleDomainData.CatalogKey), meta, BindingMode.Strict));
        });

        api.MapPost("/orders/{orderId}/archives", (HttpContext ctx, HostStorageService store, string orderId, ArchiveRequest body) =>
            ArchiveDocument(ctx, store, orderId, body, ResolveOrder));

        api.MapGet("/orders/{orderId}/archives", (HttpContext ctx, HostStorageService store, string orderId) =>
        {
            var (_, denied) = ResolveOrder(ctx, orderId);
            return denied ?? Results.Ok(store.ListArchives(orderId));
        });

        // ───── 第二业务样板：巡检报告（复用同一引擎与归档存储，验证公共模块零业务分支）─────

        api.MapGet("/inspections", (HttpContext ctx) =>
        {
            var role = Roles.Get(ctx);
            if (role is not (Roles.Admin or Roles.BusinessUser))
            {
                return Forbidden("需要业务用户权限。");
            }

            return Results.Ok(SampleDomainData.CreateInspections()
                .Where(o => Roles.CanAccessOrder(role, o))
                .Select(o => new
                {
                    orderId = o.OrderId,
                    title = o.Title,
                    snapshotVersion = o.SnapshotVersion,
                    itemCount = o.ItemCount,
                    restricted = o.Restricted
                }));
        });

        api.MapPost("/inspections/{inspectionId}/render", async (HttpContext ctx, HostStorageService store, ReportRenderer renderer, string inspectionId, OrderRenderRequest body) =>
        {
            var (inspection, denied) = ResolveInspection(ctx, inspectionId);
            if (denied is not null)
            {
                return denied;
            }

            var published = store.GetPublished(body.TemplateKey, body.TemplateVersion);
            if (published is null)
            {
                return Error(422, "TEMPLATE_NOT_PUBLISHED", $"模板 '{body.TemplateKey}' 尚无可用的已发布版本。");
            }

            if (string.IsNullOrWhiteSpace(published.CatalogKey))
            {
                return Error(
                    422,
                    "LEGACY_CATALOG_MIGRATION_REQUIRED",
                    $"模板 '{body.TemplateKey}' (v{published.Version}) 尚未关联业务数据源，请先确认数据源后再生成。");
            }

            if (!string.Equals(published.CatalogKey, SampleDomainData.InspectionCatalogKey, StringComparison.Ordinal))
            {
                return Error(
                    422,
                    "TEMPLATE_CATALOG_MISMATCH",
                    $"模板 '{body.TemplateKey}' 属于 '{published.CatalogKey}' 数据源，不能用于巡检报告生成。");
            }

            var label = $"v{published.Version}";
            var criteriaHash = Sha256Hex($"{inspectionId}|{inspection!.SnapshotVersion}|{body.TemplateKey}|{published.Version}|{body.PurposeNote}");
            var meta = new ArtifactMeta(
                NewId("art"), "formalCandidate", inspectionId, inspection.SnapshotVersion, body.TemplateKey, label, criteriaHash,
                0, string.Empty, $"{inspectionId}-{body.TemplateKey}-{label}.pdf", inspection.Title, DateTimeOffset.UtcNow, body.PurposeNote);

            return Results.Ok(await RenderAndStoreAsync(renderer, store, published.Template, inspection.Data, store.GetCatalog(SampleDomainData.InspectionCatalogKey), meta, BindingMode.Strict));
        });

        api.MapPost("/inspections/{inspectionId}/archives", (HttpContext ctx, HostStorageService store, string inspectionId, ArchiveRequest body) =>
            ArchiveDocument(ctx, store, inspectionId, body, ResolveInspection));

        api.MapGet("/inspections/{inspectionId}/archives", (HttpContext ctx, HostStorageService store, string inspectionId) =>
        {
            var (_, denied) = ResolveInspection(ctx, inspectionId);
            return denied ?? Results.Ok(store.ListArchives(inspectionId));
        });

        // ───── 文件领取：每次请求都重新核对权限 ─────

        api.MapGet("/artifacts/{artifactId}/file", (HttpContext ctx, HostStorageService store, string artifactId) =>
        {
            var meta = store.GetArtifactMeta(artifactId);
            if (meta is null)
            {
                return Error(404, "ARTIFACT_NOT_FOUND", "找不到该 PDF 文件。");
            }

            var role = Roles.Get(ctx);
            if (meta.Purpose == "previewSample")
            {
                if (!Roles.CanEditTemplates(role))
                {
                    return Forbidden("无权访问该预览文件。");
                }
            }
            else
            {
                var doc = meta.OrderId is not null ? SampleDomainData.FindDocumentById(meta.OrderId) : null;
                if (doc is null || !Roles.CanAccessOrder(role, doc))
                {
                    return Forbidden("无权访问该单据文件。");
                }
            }

            var bytes = store.ReadArtifactBytes(meta);
            return bytes is null ? Error(500, "ARTIFACT_CORRUPT", "文件缺失或校验失败。") : PdfFile(ctx, bytes, meta.PdfSha256, meta.FileName);
        });

        api.MapGet("/archives/{archiveId}/file", (HttpContext ctx, HostStorageService store, string archiveId) =>
        {
            var record = store.ReadArchive(archiveId);
            if (record is null)
            {
                return Error(404, "ARCHIVE_NOT_FOUND", "找不到归档文件。");
            }

            var doc = SampleDomainData.FindDocumentById(record.OrderId);
            if (doc is null || !Roles.CanAccessOrder(Roles.Get(ctx), doc))
            {
                return Forbidden("无权领取该归档文件。");
            }

            var bytes = store.ReadArchiveBytes(record);
            return bytes is null ? Error(500, "ARCHIVE_CORRUPT", "归档文件缺失或校验失败。") : PdfFile(ctx, bytes, record.PdfSha256, record.FileName);
        });
    }

    private static IResult ArchiveDocument(
        HttpContext ctx,
        HostStorageService store,
        string documentId,
        ArchiveRequest body,
        Func<HttpContext, string, (OrderSnapshot? Order, IResult? Denied)> resolver)
    {
        var (doc, denied) = resolver(ctx, documentId);
        if (denied is not null)
        {
            return denied;
        }

        var idempotencyKey = ctx.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(idempotencyKey) || idempotencyKey.Length > 200)
        {
            return Error(400, "MISSING_IDEMPOTENCY_KEY", "正式归档必须提供长度不超过 200 的 Idempotency-Key 请求头。");
        }

        var artifact = store.GetArtifactMeta(body.ArtifactId);
        if (artifact is null)
        {
            return Error(404, "ARTIFACT_NOT_FOUND", "找不到对应的 PDF 预览文件。");
        }

        if (artifact.Purpose != "formalCandidate")
        {
            return Error(422, "INVALID_ARTIFACT_PURPOSE", "请先使用已发布模板生成单据预览，再执行归档。");
        }

        if (!string.Equals(artifact.OrderId, documentId, StringComparison.Ordinal))
        {
            return Error(422, "ARTIFACT_ORDER_MISMATCH", "该 PDF 文件不属于当前单据。");
        }

        if (!string.Equals(body.ExpectedSnapshotVersion, doc!.SnapshotVersion, StringComparison.Ordinal) ||
            !string.Equals(artifact.OrderSnapshotVersion, doc.SnapshotVersion, StringComparison.Ordinal))
        {
            return Error(409, "SNAPSHOT_CONFLICT", "单据版次已变化，请重新生成后再归档。");
        }

        var payloadHash = Sha256Hex($"{documentId}|{body.ArtifactId}|{body.ExpectedSnapshotVersion}");
        return Run(() =>
        {
            var result = store.CreateArchive(idempotencyKey, payloadHash, artifact, doc.SnapshotVersion, Roles.Get(ctx), TimeSpan.FromHours(24));
            if (result.Replayed)
            {
                ctx.Response.Headers["Idempotent-Replayed"] = "true";
                return Results.Ok(result.Record);
            }

            return Results.Json(result.Record, statusCode: 201);
        });
    }

    private static async Task<RenderResponse> RenderAndStoreAsync(
        ReportRenderer renderer,
        HostStorageService store,
        ReportTemplate template,
        JsonElement data,
        DataCatalog catalog,
        ArtifactMeta meta,
        BindingMode bindingMode)
    {
        RenderResult result;
        await RenderGate.WaitAsync();
        try
        {
            // 示例宿主串行渲染，避免多个请求同时使用同一个 HarfBuzz 字体对象；由宿主注入受控资源表与服务端受控校验等级
            result = renderer.Render(new RenderRequest
            {
                Template = template,
                Data = data,
                Catalog = catalog,
                Resources = SampleDomainData.CreateAuthorizedResources(),
                Binding = new BindingOptions { Mode = bindingMode }
            });
        }
        finally
        {
            RenderGate.Release();
        }

        if (!result.Success || result.PdfBytes is null)
        {
            return new RenderResponse(false, null, result.Diagnostics);
        }

        var saved = store.SaveArtifact(meta with { PageCount = result.PageCount }, result.PdfBytes);
        return new RenderResponse(true, saved, result.Diagnostics);
    }

    private static (OrderSnapshot? Order, IResult? Denied) ResolveOrder(HttpContext ctx, string orderId) =>
        ResolveDocument(ctx, orderId, SampleDomainData.CreateOrders());

    private static (OrderSnapshot? Order, IResult? Denied) ResolveInspection(HttpContext ctx, string inspectionId) =>
        ResolveDocument(ctx, inspectionId, SampleDomainData.CreateInspections());

    private static (OrderSnapshot? Order, IResult? Denied) ResolveDocument(
        HttpContext ctx,
        string documentId,
        IReadOnlyList<OrderSnapshot> source)
    {
        var role = Roles.Get(ctx);
        if (role is not (Roles.Admin or Roles.BusinessUser))
        {
            return (null, Forbidden("需要业务用户权限。"));
        }

        var doc = source.FirstOrDefault(o => o.OrderId == documentId);
        if (doc is null)
        {
            return (null, Error(404, "ORDER_NOT_FOUND", $"找不到单据 '{documentId}'。"));
        }

        return Roles.CanAccessOrder(role, doc) ? (doc, null) : (null, Forbidden($"当前角色无权访问单据 '{documentId}'。"));
    }

    private static IResult? Guard(HttpContext ctx, Func<string, bool> allow, string message) =>
        allow(Roles.Get(ctx)) ? null : Forbidden(message);

    private static IResult Run(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (RevisionConflictException ex)
        {
            return Results.Json(
                new { error = new { code = "REVISION_CONFLICT", message = ex.Message, currentRevision = ex.CurrentRevision } },
                statusCode: 409);
        }
        catch (HostRuleException ex)
        {
            return Error(ex.StatusCode, ex.Code, ex.Message);
        }
    }

    private static IResult PdfFile(HttpContext ctx, byte[] bytes, string sha256, string fileName)
    {
        ctx.Response.Headers.ETag = $"\"{sha256}\"";
        ctx.Response.Headers["X-Pdf-Sha256"] = sha256;
        ctx.Response.Headers.CacheControl = "private, no-store";
        return Results.File(bytes, "application/pdf", fileName);
    }

    private static IResult Forbidden(string message) => Error(403, "FORBIDDEN", message);

    private static IResult Error(int status, string code, string message) =>
        Results.Json(new { error = new { code, message } }, statusCode: status);

    private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static string Sha256Hex(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
