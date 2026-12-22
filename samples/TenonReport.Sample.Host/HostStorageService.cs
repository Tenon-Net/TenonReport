using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TenonReport.Contracts;
using TenonReport.Engine;

namespace TenonReport.Sample.Host;

public sealed class RevisionConflictException(int currentRevision)
    : Exception($"草稿已被他人更新，当前版本为 r{currentRevision}。")
{
    public int CurrentRevision { get; } = currentRevision;
}

public sealed class HostRuleException(int statusCode, string code, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
}

public sealed record DraftFile(
    int Revision,
    DateTimeOffset UpdatedAt,
    ReportTemplate Template,
    string? CatalogKey = null);

public sealed record PublishedFile(
    int Version,
    int DraftRevision,
    DateTimeOffset PublishedAt,
    ReportTemplate Template,
    string? CatalogKey = null);

public sealed record TemplateSummary(
    string TemplateKey,
    string Name,
    int Revision,
    IReadOnlyList<int> PublishedVersions,
    string? CatalogKey = null);

public sealed record TemplateDetail(
    string TemplateKey,
    int Revision,
    ReportTemplate Template,
    IReadOnlyList<int> PublishedVersions,
    string? CatalogKey = null);

public sealed record PublishedTemplateSummary(
    string TemplateKey,
    string Name,
    int LatestVersion,
    IReadOnlyList<int> Versions,
    string? CatalogKey);

public sealed record ArtifactMeta(
    string ArtifactId,
    string Purpose,
    string? OrderId,
    string? OrderSnapshotVersion,
    string TemplateKey,
    string TemplateVersionLabel,
    string CriteriaHash,
    int PageCount,
    string PdfSha256,
    string FileName,
    string DatasetLabel,
    DateTimeOffset GeneratedAt,
    string? PurposeNote = null);

public sealed record ArchiveRecord(
    string ArchiveId,
    string OrderId,
    string ArtifactId,
    string SnapshotVersion,
    string TemplateKey,
    string TemplateVersionLabel,
    int PageCount,
    string PdfSha256,
    string FileName,
    string ArchivedBy,
    DateTimeOffset ArchivedAt,
    string? PurposeNote = null);

public sealed record IdempotencyEntry(string PayloadHash, ArchiveRecord Record);

public sealed record ArchiveResult(ArchiveRecord Record, bool Replayed);

public sealed record HostBindingPolicy(BindingMode DesignerPreviewMode, BindingMode FormalRenderMode = BindingMode.Strict);

/// <summary>
/// 示例宿主的文件持久化：模板草稿（带 revision 乐观并发）、不可变发布版本、不可变制品与正式归档。
/// 单进程内用锁串行化写入；多实例部署时应改用数据库唯一约束实现同样的原子性。
/// </summary>
public sealed partial class HostStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = TenonJson.DefaultOptions;

    [GeneratedRegex(@"^[a-z0-9][a-z0-9\-]{0,62}$")]
    private static partial Regex TemplateKeyRegex();

    [GeneratedRegex(@"^(art|arc)-[0-9a-f]{32}$")]
    private static partial Regex ObjectIdRegex();

    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.\-@]+)\s*\}\}")]
    private static partial Regex PlaceholderRegex();

    private readonly object _gate = new();
    private readonly string _root;

    public HostStorageService(string root)
    {
        _root = Path.GetFullPath(root);
        foreach (var sub in new[] { "templates", "artifacts", "archives", "idempotency", "catalogs" })
        {
            Directory.CreateDirectory(Path.Combine(_root, sub));
        }
    }

    public static bool IsValidTemplateKey(string key) => TemplateKeyRegex().IsMatch(key);

    public static bool IsValidObjectId(string id) => ObjectIdRegex().IsMatch(id);

    // ───────────── 字段目录 ─────────────

    public DataCatalog GetCatalog(string? catalogKey = null)
    {
        var key = string.IsNullOrWhiteSpace(catalogKey) ? SampleDomainData.CatalogKey : catalogKey.Trim();
        if (!IsValidTemplateKey(key))
        {
            throw new HostRuleException(400, "INVALID_CATALOG_KEY", "字段目录标识不合法。");
        }

        lock (_gate)
        {
            var path = Path.Combine(_root, "catalogs", $"{key}.json");
            if (!File.Exists(path))
            {
                var fresh = SampleDomainData.CreateCatalogByKey(key)
                    ?? throw new HostRuleException(404, "CATALOG_NOT_FOUND", $"找不到字段目录 '{key}'。");
                WriteAtomic(path, JsonSerializer.Serialize(fresh, JsonOptions));
                return fresh;
            }

            return JsonSerializer.Deserialize<DataCatalog>(File.ReadAllText(path), JsonOptions)!;
        }
    }

    public DataCatalog RenameCatalogField(string catalogKey, string fieldKey, string newLabel)
    {
        var key = string.IsNullOrWhiteSpace(catalogKey) ? SampleDomainData.CatalogKey : catalogKey.Trim();
        if (!IsValidTemplateKey(key))
        {
            throw new HostRuleException(400, "INVALID_CATALOG_KEY", "字段目录标识不合法。");
        }

        lock (_gate)
        {
            var catalog = GetCatalog(key);
            var found = false;

            FieldDescriptor Rename(FieldDescriptor field)
            {
                var children = field.Children?.Select(Rename).ToList();
                if (string.Equals(field.FieldKey, fieldKey, StringComparison.Ordinal))
                {
                    found = true;
                    return field with { Label = newLabel, Children = children };
                }

                return field with { Children = children };
            }

            var updated = catalog with { Fields = catalog.Fields.Select(Rename).ToList() };
            if (!found)
            {
                throw new HostRuleException(404, "FIELD_NOT_FOUND", $"字段目录中没有 '{fieldKey}'。");
            }

            WriteAtomic(Path.Combine(_root, "catalogs", $"{key}.json"), JsonSerializer.Serialize(updated, JsonOptions));
            return updated;
        }
    }

    // ───────────── 模板草稿与发布版本 ─────────────

    private string TemplateDir(string key) => Path.Combine(_root, "templates", key);

    private string LegacyMigrationsPath() => Path.Combine(_root, "templates", "catalog-migrations.json");

    private string ValidateCatalogKey(string catalogKey)
    {
        var key = catalogKey.Trim();
        GetCatalog(key);
        return key;
    }

    private Dictionary<string, string> ReadLegacyCatalogMigrations()
    {
        var path = LegacyMigrationsPath();
        if (!File.Exists(path))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path), JsonOptions)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private void WriteLegacyCatalogMigrations(Dictionary<string, string> migrations) =>
        WriteAtomic(LegacyMigrationsPath(), JsonSerializer.Serialize(migrations, JsonOptions));

    private static string? ResolveKnownPresetCatalog(string templateKey) => templateKey switch
    {
        SampleDomainData.DefaultTemplateKey => SampleDomainData.CatalogKey,
        SampleDomainData.DefaultInspectionTemplateKey => SampleDomainData.InspectionCatalogKey,
        _ => null
    };

    private string? ResolveCatalogKey(string templateKey, string? persistedCatalogKey, ReportTemplate template)
    {
        // 1. 显式持久化的 catalogKey 优先级最高
        if (!string.IsNullOrWhiteSpace(persistedCatalogKey))
        {
            return persistedCatalogKey.Trim();
        }

        // 2. 显式配置的旧版目录迁移映射（不改写不可变 v*.json）
        var migrations = ReadLegacyCatalogMigrations();
        if (migrations.TryGetValue(templateKey, out var migrated) && !string.IsNullOrWhiteSpace(migrated))
        {
            return migrated.Trim();
        }

        // 3. 稳定预置模板键恢复已知目录
        if (ResolveKnownPresetCatalog(templateKey) is { } presetCatalog)
        {
            return presetCatalog;
        }

        // 4. 仅对带数据字段绑定的旧版自定义模板尝试唯一目录兼容性识别；纯静态或存在二义性时返回 null，不静默归入采购目录
        return TryInferUniqueLegacyCatalog(template);
    }

    private string? TryInferUniqueLegacyCatalog(ReportTemplate template)
    {
        if (!HasAnyCatalogBinding(template))
        {
            return null;
        }

        var compatible = new List<string>();
        foreach (var catalog in EnumerateKnownCatalogsForInference())
        {
            var diagnostics = ReportRenderer.ValidateTemplate(template, catalog);
            if (diagnostics.All(d => d.Severity != DiagnosticSeverity.Error))
            {
                compatible.Add(catalog.CatalogKey);
            }
        }

        return compatible.Count == 1 ? compatible[0] : null;
    }

    private IReadOnlyList<DataCatalog> EnumerateKnownCatalogsForInference()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            SampleDomainData.CatalogKey,
            SampleDomainData.InspectionCatalogKey
        };

        var catalogsDir = Path.Combine(_root, "catalogs");
        if (Directory.Exists(catalogsDir))
        {
            foreach (var file in Directory.EnumerateFiles(catalogsDir, "*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (!string.IsNullOrWhiteSpace(name) && IsValidTemplateKey(name))
                {
                    keys.Add(name);
                }
            }
        }

        var list = new List<DataCatalog>();
        foreach (var key in keys.Order(StringComparer.Ordinal))
        {
            var path = Path.Combine(catalogsDir, $"{key}.json");
            DataCatalog? catalog = null;
            if (File.Exists(path))
            {
                catalog = JsonSerializer.Deserialize<DataCatalog>(File.ReadAllText(path), JsonOptions);
            }
            else
            {
                catalog = SampleDomainData.CreateCatalogByKey(key);
            }

            if (catalog is not null)
            {
                list.Add(catalog);
            }
        }

        return list;
    }

    private static bool HasAnyCatalogBinding(ReportTemplate template)
    {
        if (HasPlaceholderBinding(template.Header?.LeftText) ||
            HasPlaceholderBinding(template.Header?.CenterText) ||
            HasPlaceholderBinding(template.Header?.RightText) ||
            HasPlaceholderBinding(template.Footer?.LeftText) ||
            HasPlaceholderBinding(template.Footer?.CenterText) ||
            HasPlaceholderBinding(template.Footer?.RightText))
        {
            return true;
        }

        return HasAnyBlockBinding(template.Blocks);
    }

    private static bool HasAnyBlockBinding(IReadOnlyList<ReportBlock> blocks)
    {
        foreach (var block in blocks)
        {
            switch (block)
            {
                case TitleBlock title when HasPlaceholderBinding(title.TextTemplate):
                    return true;
                case ParagraphBlock paragraph when HasPlaceholderBinding(paragraph.TextTemplate):
                    return true;
                case FieldGridBlock grid when grid.Items.Any(i => !string.IsNullOrWhiteSpace(i.FieldKey) && !i.FieldKey.TrimStart().StartsWith('@')):
                    return true;
                case TableBlock table when !string.IsNullOrWhiteSpace(table.DatasetKey)
                    || !string.IsNullOrWhiteSpace(table.RowKeyField)
                    || table.Columns.Any(c => (!string.IsNullOrWhiteSpace(c.FieldKey) && !c.FieldKey.TrimStart().StartsWith('@')) || HasPlaceholderBinding(c.ContinuationPrefixTemplate))
                    || table.SummaryCells.Any(s => !string.IsNullOrWhiteSpace(s.FieldKey) && !s.FieldKey.TrimStart().StartsWith('@')):
                    return true;
                case SignatureGridBlock signature when HasPlaceholderBinding(signature.HeaderTextTemplate)
                    || signature.Slots.Any(s => !string.IsNullOrWhiteSpace(s.NameFieldKey) || !string.IsNullOrWhiteSpace(s.DateFieldKey) || !string.IsNullOrWhiteSpace(s.EntriesFieldKey)):
                    return true;
                case ImageBlock image when !string.IsNullOrWhiteSpace(image.ResourceKeyField) || HasPlaceholderBinding(image.CaptionTemplate):
                    return true;
                case CheckGroupBlock checkGroup when !string.IsNullOrWhiteSpace(checkGroup.FieldKey):
                    return true;
                case BarcodeBlock barcode when !string.IsNullOrWhiteSpace(barcode.FieldKey)
                    || HasPlaceholderBinding(barcode.ValueTemplate)
                    || HasPlaceholderBinding(barcode.CaptionTemplate):
                    return true;
                case GroupBlock group when !string.IsNullOrWhiteSpace(group.DatasetKey)
                    || !string.IsNullOrWhiteSpace(group.GroupKeyField)
                    || HasPlaceholderBinding(group.HeaderTemplate)
                    || HasPlaceholderBinding(group.FooterTemplate)
                    || HasPlaceholderBinding(group.ContinuationSuffix)
                    || HasAnyBlockBinding(group.Children):
                    return true;
            }
        }

        return false;
    }

    private static bool HasPlaceholderBinding(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (Match match in PlaceholderRegex().Matches(text))
        {
            var token = match.Groups[1].Value.Trim();
            if (string.IsNullOrEmpty(token))
            {
                continue;
            }

            if (string.Equals(token, "@rowNumber", StringComparison.Ordinal) ||
                string.Equals(token, "@groupNumber", StringComparison.Ordinal))
            {
                continue;
            }

            return true;
        }

        return false;
    }

    public IReadOnlyList<TemplateSummary> ListTemplates()
    {
        lock (_gate)
        {
            var result = new List<TemplateSummary>();
            foreach (var dir in Directory.EnumerateDirectories(Path.Combine(_root, "templates")))
            {
                var key = Path.GetFileName(dir);
                var draft = ReadDraft(key);
                if (draft is not null)
                {
                    result.Add(new TemplateSummary(
                        key,
                        draft.Template.Name,
                        draft.Revision,
                        ListVersions(key),
                        ResolveCatalogKey(key, draft.CatalogKey, draft.Template)));
                }
            }

            return result.OrderBy(t => t.TemplateKey, StringComparer.Ordinal).ToList();
        }
    }

    public IReadOnlyList<PublishedTemplateSummary> ListPublishedTemplates(string? catalogKey = null)
    {
        lock (_gate)
        {
            var filterKey = string.IsNullOrWhiteSpace(catalogKey) ? null : ValidateCatalogKey(catalogKey);
            var result = new List<PublishedTemplateSummary>();
            foreach (var dir in Directory.EnumerateDirectories(Path.Combine(_root, "templates")))
            {
                var key = Path.GetFileName(dir);
                var versions = ListVersions(key);
                if (versions.Count == 0)
                {
                    continue;
                }

                var latestVersion = versions[^1];
                var latest = GetPublished(key, latestVersion);
                if (latest is null)
                {
                    continue;
                }

                if (filterKey is not null && !string.Equals(latest.CatalogKey, filterKey, StringComparison.Ordinal))
                {
                    continue;
                }

                result.Add(new PublishedTemplateSummary(
                    key,
                    latest.Template.Name,
                    latestVersion,
                    versions,
                    latest.CatalogKey));
            }

            return result.OrderBy(t => t.TemplateKey, StringComparer.Ordinal).ToList();
        }
    }

    public TemplateDetail? GetTemplate(string key)
    {
        lock (_gate)
        {
            var draft = ReadDraft(key);
            return draft is null
                ? null
                : new TemplateDetail(key, draft.Revision, draft.Template, ListVersions(key), ResolveCatalogKey(key, draft.CatalogKey, draft.Template));
        }
    }

    public TemplateDetail CreateTemplate(string? requestedKey, string name, string? sourceKey, string? catalogKey = null)
    {
        lock (_gate)
        {
            var key = string.IsNullOrWhiteSpace(requestedKey) ? $"tpl-{Guid.NewGuid():N}"[..12] : requestedKey;
            if (!IsValidTemplateKey(key))
            {
                throw new HostRuleException(400, "INVALID_TEMPLATE_KEY", "模板标识只能包含小写字母、数字与连字符。");
            }

            if (ReadDraft(key) is not null)
            {
                throw new HostRuleException(409, "TEMPLATE_EXISTS", $"模板 '{key}' 已存在。");
            }

            ReportTemplate template;
            string effectiveCatalogKey;
            if (!string.IsNullOrWhiteSpace(sourceKey))
            {
                var source = IsValidTemplateKey(sourceKey) ? ReadDraft(sourceKey) : null;
                if (source is null)
                {
                    throw new HostRuleException(404, "TEMPLATE_NOT_FOUND", $"找不到要复制的模板 '{sourceKey}'。");
                }

                template = source.Template with { TemplateKey = key, Name = name };
                effectiveCatalogKey = !string.IsNullOrWhiteSpace(catalogKey)
                    ? ValidateCatalogKey(catalogKey)
                    : ResolveCatalogKey(sourceKey, source.CatalogKey, source.Template)
                        ?? throw new HostRuleException(
                            422,
                            "LEGACY_CATALOG_MIGRATION_REQUIRED",
                            $"源模板 '{sourceKey}' 缺少字段目录元数据且无法自动识别，复制时请显式指定 catalogKey 或先完成目录迁移。");
            }
            else
            {
                template = SampleDomainData.CreateBlankA4Template(key, name);
                effectiveCatalogKey = string.IsNullOrWhiteSpace(catalogKey)
                    ? SampleDomainData.CatalogKey
                    : ValidateCatalogKey(catalogKey);
            }

            Directory.CreateDirectory(TemplateDir(key));
            var draft = new DraftFile(1, DateTimeOffset.UtcNow, template, effectiveCatalogKey);
            WriteAtomic(Path.Combine(TemplateDir(key), "draft.json"), JsonSerializer.Serialize(draft, JsonOptions));
            return new TemplateDetail(key, 1, template, [], effectiveCatalogKey);
        }
    }

    public TemplateDetail SaveDraft(string key, int expectedRevision, ReportTemplate template, string? catalogKey = null)
    {
        lock (_gate)
        {
            var current = ReadDraft(key) ?? throw new HostRuleException(404, "TEMPLATE_NOT_FOUND", $"找不到模板 '{key}'。");
            if (current.Revision != expectedRevision)
            {
                throw new RevisionConflictException(current.Revision);
            }

            var resolvedCurrent = ResolveCatalogKey(key, current.CatalogKey, current.Template);
            var effectiveCatalogKey = !string.IsNullOrWhiteSpace(catalogKey)
                ? ValidateCatalogKey(catalogKey)
                : resolvedCurrent
                    ?? throw new HostRuleException(
                        422,
                        "LEGACY_CATALOG_MIGRATION_REQUIRED",
                        $"旧版模板 '{key}' 缺少字段目录元数据且无法自动识别，保存时请显式指定 catalogKey。");

            var next = new DraftFile(current.Revision + 1, DateTimeOffset.UtcNow, template with { TemplateKey = key }, effectiveCatalogKey);
            WriteAtomic(Path.Combine(TemplateDir(key), "draft.json"), JsonSerializer.Serialize(next, JsonOptions));

            // 若该模板为缺 catalogKey 的旧版草稿，且存在缺 catalogKey 的旧版已发布文件且无显式目录冲突，则同步写入兼容迁移映射（不改写不可变 v*.json）
            if (string.IsNullOrWhiteSpace(current.CatalogKey))
            {
                TryRecordLegacyMigrationIfCompatible(key, effectiveCatalogKey);
            }

            return new TemplateDetail(key, next.Revision, next.Template, ListVersions(key), effectiveCatalogKey);
        }
    }

    public string MigrateLegacyTemplateCatalog(string key, string catalogKey)
    {
        if (!IsValidTemplateKey(key))
        {
            throw new HostRuleException(400, "INVALID_TEMPLATE_KEY", "模板标识只能包含小写字母、数字与连字符。");
        }

        if (string.IsNullOrWhiteSpace(catalogKey))
        {
            throw new HostRuleException(400, "INVALID_CATALOG_KEY", "字段目录标识不能为空。");
        }

        lock (_gate)
        {
            var draft = ReadDraft(key);
            var versions = ListVersions(key);
            if (draft is null && versions.Count == 0)
            {
                throw new HostRuleException(404, "TEMPLATE_NOT_FOUND", $"找不到模板 '{key}'。");
            }

            var targetCatalog = ValidateCatalogKey(catalogKey);
            var migrations = ReadLegacyCatalogMigrations();
            if (migrations.TryGetValue(key, out var existingMapped) && !string.IsNullOrWhiteSpace(existingMapped))
            {
                var normalizedExisting = existingMapped.Trim();
                if (string.Equals(normalizedExisting, targetCatalog, StringComparison.Ordinal))
                {
                    return targetCatalog;
                }

                throw new HostRuleException(
                    409,
                    "CATALOG_ALREADY_ASSIGNED",
                    $"模板 '{key}' 的旧版目录迁移已固定为 '{normalizedExisting}'，不能改绑为 '{targetCatalog}'；如需切换目录请保存草稿并发布新版本。");
            }

            if (ResolveKnownPresetCatalog(key) is { } presetCatalog &&
                !string.Equals(presetCatalog, targetCatalog, StringComparison.Ordinal))
            {
                throw new HostRuleException(
                    409,
                    "CATALOG_ALREADY_ASSIGNED",
                    $"预置模板 '{key}' 固定属于字段目录 '{presetCatalog}'，不能迁移为 '{targetCatalog}'。");
            }

            var hasLegacyFile = false;
            foreach (var v in versions)
            {
                var raw = ReadRawPublished(key, v);
                if (raw is null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(raw.CatalogKey))
                {
                    hasLegacyFile = true;
                }

                var resolvedExisting = ResolveCatalogKey(key, raw.CatalogKey, raw.Template);
                if (!string.IsNullOrWhiteSpace(resolvedExisting) &&
                    !string.Equals(resolvedExisting, targetCatalog, StringComparison.Ordinal))
                {
                    throw new HostRuleException(
                        409,
                        "CATALOG_ALREADY_ASSIGNED",
                        $"模板 '{key}' 的已发布版本 v{v} 已归属字段目录 '{resolvedExisting}'，不能迁移为 '{targetCatalog}'。");
                }
            }

            if (draft is not null && string.IsNullOrWhiteSpace(draft.CatalogKey))
            {
                hasLegacyFile = true;
                if (versions.Count == 0)
                {
                    var resolvedDraft = ResolveCatalogKey(key, draft.CatalogKey, draft.Template);
                    if (!string.IsNullOrWhiteSpace(resolvedDraft) &&
                        !string.Equals(resolvedDraft, targetCatalog, StringComparison.Ordinal))
                    {
                        throw new HostRuleException(
                            409,
                            "CATALOG_ALREADY_ASSIGNED",
                            $"模板 '{key}' 的草稿已归属字段目录 '{resolvedDraft}'，不能迁移为 '{targetCatalog}'。");
                    }
                }
            }

            if (!hasLegacyFile)
            {
                throw new HostRuleException(
                    409,
                    "CATALOG_ALREADY_ASSIGNED",
                    $"模板 '{key}' 的草稿与已发布版本均已包含明确的字段目录，无需旧版目录迁移。");
            }

            migrations[key] = targetCatalog;
            WriteLegacyCatalogMigrations(migrations);
            return targetCatalog;
        }
    }

    private void TryRecordLegacyMigrationIfCompatible(string key, string targetCatalog)
    {
        if (ResolveKnownPresetCatalog(key) is { } presetCatalog &&
            !string.Equals(presetCatalog, targetCatalog, StringComparison.Ordinal))
        {
            return;
        }

        var migrations = ReadLegacyCatalogMigrations();
        if (migrations.ContainsKey(key))
        {
            return;
        }

        var versions = ListVersions(key);
        var hasLegacyPublished = false;
        foreach (var v in versions)
        {
            var raw = ReadRawPublished(key, v);
            if (raw is null)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(raw.CatalogKey))
            {
                hasLegacyPublished = true;
            }

            var resolvedExisting = ResolveCatalogKey(key, raw.CatalogKey, raw.Template);
            if (!string.IsNullOrWhiteSpace(resolvedExisting) &&
                !string.Equals(resolvedExisting, targetCatalog, StringComparison.Ordinal))
            {
                return;
            }
        }

        if (hasLegacyPublished)
        {
            migrations[key] = targetCatalog;
            WriteLegacyCatalogMigrations(migrations);
        }
    }

    public int Publish(string key, int expectedRevision)
    {
        lock (_gate)
        {
            var draft = ReadDraft(key) ?? throw new HostRuleException(404, "TEMPLATE_NOT_FOUND", $"找不到模板 '{key}'。");
            if (draft.Revision != expectedRevision)
            {
                // 发布只能冻结调用方确认过的那一版草稿，避免保存与发布之间被他人改动的草稿被误发布
                throw new RevisionConflictException(draft.Revision);
            }

            var resolvedCatalog = ResolveCatalogKey(key, draft.CatalogKey, draft.Template)
                ?? throw new HostRuleException(
                    422,
                    "LEGACY_CATALOG_MIGRATION_REQUIRED",
                    $"旧版模板 '{key}' 缺少字段目录元数据，请先指定字段目录保存或配置目录迁移后再发布。");

            var next = ListVersions(key).DefaultIfEmpty(0).Max() + 1;
            var file = new PublishedFile(next, draft.Revision, DateTimeOffset.UtcNow, draft.Template, resolvedCatalog);
            WriteImmutable(Path.Combine(TemplateDir(key), $"v{next}.json"), JsonSerializer.Serialize(file, JsonOptions));
            return next;
        }
    }

    public PublishedFile? GetPublished(string key, int? version)
    {
        lock (_gate)
        {
            if (!IsValidTemplateKey(key) || !Directory.Exists(TemplateDir(key)))
            {
                return null;
            }

            var versions = ListVersions(key);
            if (versions.Count == 0)
            {
                return null;
            }

            var target = version ?? versions.Max();
            var raw = ReadRawPublished(key, target);
            return raw is null
                ? null
                : raw with { CatalogKey = ResolveCatalogKey(key, raw.CatalogKey, raw.Template) };
        }
    }

    private PublishedFile? ReadRawPublished(string key, int version)
    {
        var path = Path.Combine(TemplateDir(key), $"v{version}.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<PublishedFile>(File.ReadAllText(path), JsonOptions) : null;
    }

    public void SeedDefaultTemplate()
    {
        lock (_gate)
        {
            SeedTemplateIfMissing(SampleDomainData.DefaultTemplateKey, SampleDomainData.CreateSeedPurchaseOrderTemplate(), SampleDomainData.CatalogKey);
            SeedTemplateIfMissing(SampleDomainData.DefaultInspectionTemplateKey, SampleDomainData.CreateSeedInspectionReportTemplate(), SampleDomainData.InspectionCatalogKey);
        }
    }

    private void SeedTemplateIfMissing(string key, ReportTemplate template, string catalogKey)
    {
        if (ReadDraft(key) is not null)
        {
            return;
        }

        Directory.CreateDirectory(TemplateDir(key));
        var draft = new DraftFile(1, DateTimeOffset.UtcNow, template, catalogKey);
        WriteAtomic(Path.Combine(TemplateDir(key), "draft.json"), JsonSerializer.Serialize(draft, JsonOptions));
        Publish(key, 1);
    }

    private DraftFile? ReadDraft(string key)
    {
        if (!IsValidTemplateKey(key))
        {
            return null;
        }

        var path = Path.Combine(TemplateDir(key), "draft.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<DraftFile>(File.ReadAllText(path), JsonOptions) : null;
    }

    private List<int> ListVersions(string key)
    {
        var dir = TemplateDir(key);
        if (!Directory.Exists(dir))
        {
            return [];
        }

        return Directory.EnumerateFiles(dir, "v*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Select(name => int.TryParse(name?[1..], out var v) ? v : -1)
            .Where(v => v > 0)
            .Order()
            .ToList();
    }

    // ───────────── 不可变制品 ─────────────

    public ArtifactMeta SaveArtifact(ArtifactMeta metaWithoutHash, byte[] pdfBytes)
    {
        var sha = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();
        var meta = metaWithoutHash with { PdfSha256 = sha };

        lock (_gate)
        {
            var pdfPath = Path.Combine(_root, "artifacts", $"{meta.ArtifactId}.pdf");
            WriteImmutableBytes(pdfPath, pdfBytes);

            var verify = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(pdfPath))).ToLowerInvariant();
            if (!string.Equals(verify, sha, StringComparison.Ordinal))
            {
                File.Delete(pdfPath);
                throw new HostRuleException(500, "ARTIFACT_WRITE_CORRUPT", "PDF 保存校验失败。");
            }

            // 元数据最后公开：没有 meta 的 PDF 不可被领取
            WriteImmutable(Path.Combine(_root, "artifacts", $"{meta.ArtifactId}.meta.json"), JsonSerializer.Serialize(meta, JsonOptions));
            return meta;
        }
    }

    public ArtifactMeta? GetArtifactMeta(string artifactId)
    {
        if (!IsValidObjectId(artifactId) || !artifactId.StartsWith("art-", StringComparison.Ordinal))
        {
            return null;
        }

        var path = Path.Combine(_root, "artifacts", $"{artifactId}.meta.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<ArtifactMeta>(File.ReadAllText(path), JsonOptions) : null;
    }

    public byte[]? ReadArtifactBytes(ArtifactMeta meta) =>
        ReadVerified(Path.Combine(_root, "artifacts", $"{meta.ArtifactId}.pdf"), meta.PdfSha256);

    // ───────────── 正式归档（幂等） ─────────────

    public ArchiveResult CreateArchive(
        string idempotencyKey,
        string payloadHash,
        ArtifactMeta artifact,
        string snapshotVersion,
        string archivedBy,
        TimeSpan maxArtifactAge)
    {
        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))).ToLowerInvariant();
        var idemPath = Path.Combine(_root, "idempotency", $"{keyHash}.json");

        lock (_gate)
        {
            if (File.Exists(idemPath))
            {
                var existing = JsonSerializer.Deserialize<IdempotencyEntry>(File.ReadAllText(idemPath), JsonOptions)!;
                if (!string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
                {
                    throw new HostRuleException(422, "IDEMPOTENCY_KEY_REUSED", "同一个 Idempotency-Key 不能用于不同的请求内容。");
                }

                // 幂等意图先于归档文件落盘：若上次在中途中断，这里用同一条记录补齐缺失的文件，不会产生第二条归档
                RestoreArchiveFiles(existing.Record, artifact);
                return new ArchiveResult(existing.Record, true);
            }

            if (DateTimeOffset.UtcNow - artifact.GeneratedAt > maxArtifactAge)
            {
                throw new HostRuleException(409, "ARTIFACT_EXPIRED", "该预览文件已过期，请重新生成后再归档。");
            }

            var sourceBytes = ReadArtifactBytes(artifact)
                ?? throw new HostRuleException(500, "ARTIFACT_MISSING", "PDF 文件缺失或校验失败。");

            var archiveId = $"arc-{Guid.NewGuid():N}";
            var record = new ArchiveRecord(
                archiveId,
                artifact.OrderId!,
                artifact.ArtifactId,
                snapshotVersion,
                artifact.TemplateKey,
                artifact.TemplateVersionLabel,
                artifact.PageCount,
                artifact.PdfSha256,
                artifact.FileName,
                archivedBy,
                DateTimeOffset.UtcNow,
                artifact.PurposeNote);

            // 提交顺序：先持久化幂等意图（含唯一的归档记录），再落盘 PDF，最后公开归档元数据。
            // 任何一步中断，用同一个 Idempotency-Key 重试都会补齐同一条归档，而不是再建一条。
            WriteImmutable(idemPath, JsonSerializer.Serialize(new IdempotencyEntry(payloadHash, record), JsonOptions));
            WriteImmutableBytes(Path.Combine(_root, "archives", $"{archiveId}.pdf"), sourceBytes);
            WriteImmutable(Path.Combine(_root, "archives", $"{archiveId}.json"), JsonSerializer.Serialize(record, JsonOptions));
            return new ArchiveResult(record, false);
        }
    }

    private void RestoreArchiveFiles(ArchiveRecord record, ArtifactMeta artifact)
    {
        var pdfPath = Path.Combine(_root, "archives", $"{record.ArchiveId}.pdf");
        var jsonPath = Path.Combine(_root, "archives", $"{record.ArchiveId}.json");
        if (File.Exists(pdfPath) && File.Exists(jsonPath))
        {
            return;
        }

        if (!string.Equals(artifact.ArtifactId, record.ArtifactId, StringComparison.Ordinal) ||
            !string.Equals(artifact.PdfSha256, record.PdfSha256, StringComparison.Ordinal))
        {
            throw new HostRuleException(409, "ARCHIVE_RECOVERY_MISMATCH", "归档记录与当前 PDF 不一致，无法补齐归档文件。");
        }

        var bytes = ReadArtifactBytes(artifact)
            ?? throw new HostRuleException(500, "ARTIFACT_MISSING", "PDF 文件缺失或校验失败，无法补齐归档。");
        if (!File.Exists(pdfPath))
        {
            WriteImmutableBytes(pdfPath, bytes);
        }

        if (!File.Exists(jsonPath))
        {
            WriteImmutable(jsonPath, JsonSerializer.Serialize(record, JsonOptions));
        }
    }

    public ArchiveRecord? ReadArchive(string archiveId)
    {
        if (!IsValidObjectId(archiveId) || !archiveId.StartsWith("arc-", StringComparison.Ordinal))
        {
            return null;
        }

        var path = Path.Combine(_root, "archives", $"{archiveId}.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<ArchiveRecord>(File.ReadAllText(path), JsonOptions) : null;
    }

    public byte[]? ReadArchiveBytes(ArchiveRecord record) =>
        ReadVerified(Path.Combine(_root, "archives", $"{record.ArchiveId}.pdf"), record.PdfSha256);

    public IReadOnlyList<ArchiveRecord> ListArchives(string orderId)
    {
        lock (_gate)
        {
            return Directory.EnumerateFiles(Path.Combine(_root, "archives"), "arc-*.json")
                .Select(p => JsonSerializer.Deserialize<ArchiveRecord>(File.ReadAllText(p), JsonOptions)!)
                .Where(r => string.Equals(r.OrderId, orderId, StringComparison.Ordinal))
                .OrderBy(r => r.ArchivedAt)
                .ToList();
        }
    }

    // ───────────── 宿主绑定校验策略（服务端受控） ─────────────

    public HostBindingPolicy GetBindingPolicy()
    {
        lock (_gate)
        {
            var path = Path.Combine(_root, "binding-policy.json");
            if (!File.Exists(path))
            {
                return new HostBindingPolicy(BindingMode.Compatible, BindingMode.Strict);
            }

            var stored = JsonSerializer.Deserialize<HostBindingPolicy>(File.ReadAllText(path), JsonOptions);
            return new HostBindingPolicy(stored?.DesignerPreviewMode ?? BindingMode.Compatible, BindingMode.Strict);
        }
    }

    public HostBindingPolicy SetDesignerPreviewBindingMode(BindingMode mode)
    {
        lock (_gate)
        {
            var updated = new HostBindingPolicy(mode, BindingMode.Strict);
            WriteAtomic(Path.Combine(_root, "binding-policy.json"), JsonSerializer.Serialize(updated, JsonOptions));
            return updated;
        }
    }

    // ───────────── 文件辅助 ─────────────

    private static byte[]? ReadVerified(string path, string expectedSha256)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = File.ReadAllBytes(path);
        var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return string.Equals(actual, expectedSha256, StringComparison.Ordinal) ? bytes : null;
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, content, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    private static void WriteImmutable(string path, string content) =>
        WriteImmutableBytes(path, Encoding.UTF8.GetBytes(content));

    private static void WriteImmutableBytes(string path, byte[] bytes)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllBytes(tmp, bytes);
        try
        {
            File.Move(tmp, path, overwrite: false);
        }
        catch
        {
            File.Delete(tmp);
            throw;
        }
    }
}
