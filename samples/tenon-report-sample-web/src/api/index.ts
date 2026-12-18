import type {
  BindingMode,
  DataCatalog,
  RenderDiagnostic,
  ReportTemplate,
  ViewerArtifactState,
  ViewerCriteriaSnapshot,
} from '@tenon-report/vue';

export type DemoRole = 'admin' | 'template-editor' | 'business-user' | 'guest';

export interface HostBindingPolicy {
  designerPreviewMode: BindingMode;
  formalRenderMode: BindingMode;
}

export interface TemplateSummary {
  templateKey: string;
  name: string;
  revision: number;
  publishedVersions: number[];
  catalogKey: DemoCatalogKey | null;
}

export interface TemplateDetail {
  templateKey: string;
  revision: number;
  template: ReportTemplate;
  publishedVersions: number[];
  catalogKey: DemoCatalogKey | null;
}

export interface PublishedTemplateInfo {
  templateKey: string;
  name: string;
  latestVersion: number;
  versions: number[];
  catalogKey: DemoCatalogKey | null;
}

export interface DesignerSampleInfo {
  key: string;
  label: string;
  catalogKey: DemoCatalogKey;
}

export interface ArtifactMeta {
  artifactId: string;
  purpose: 'previewSample' | 'formalCandidate';
  orderId?: string;
  orderSnapshotVersion?: string;
  templateKey: string;
  templateVersionLabel: string;
  criteriaHash: string;
  pageCount: number;
  pdfSha256: string;
  fileName: string;
  datasetLabel: string;
  generatedAt: string;
}

export interface RenderResponse {
  success: boolean;
  artifact: ArtifactMeta | null;
  diagnostics: RenderDiagnostic[];
}

export interface OrderSummary {
  orderId: string;
  title: string;
  snapshotVersion: string;
  itemCount: number;
  restricted: boolean;
}

export interface ArchiveRecord {
  archiveId: string;
  orderId: string;
  artifactId: string;
  snapshotVersion: string;
  templateKey: string;
  templateVersionLabel: string;
  pageCount: number;
  pdfSha256: string;
  fileName: string;
  archivedBy: string;
  archivedAt: string;
}

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly details?: unknown,
  ) {
    super(message);
    this.name = 'ApiError';
  }

  get display(): string {
    return `[${this.status} ${this.code}] ${this.message}`;
  }
}

let currentRole: DemoRole = 'admin';

export function setCurrentRole(role: DemoRole): void {
  currentRole = role;
}

async function failure(response: Response): Promise<ApiError> {
  let code = 'HTTP_ERROR';
  let message = `请求失败（HTTP ${response.status}）`;
  let details: unknown;
  try {
    const body = (await response.json()) as { error?: { code?: string; message?: string } };
    code = body.error?.code ?? code;
    message = body.error?.message ?? message;
    details = body.error;
  } catch {
    // 响应体不是 JSON 时保留默认提示
  }

  return new ApiError(response.status, code, message, details);
}

async function request<T>(
  method: string,
  url: string,
  options: { body?: unknown; headers?: Record<string, string> } = {},
): Promise<T> {
  const response = await fetch(url, {
    method,
    headers: {
      'X-Demo-Role': currentRole,
      ...(options.body !== undefined ? { 'Content-Type': 'application/json' } : {}),
      ...options.headers,
    },
    body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
  });

  if (!response.ok) {
    throw await failure(response);
  }

  return (await response.json()) as T;
}

async function requestBytes(url: string): Promise<Uint8Array> {
  const response = await fetch(url, { headers: { 'X-Demo-Role': currentRole } });
  if (!response.ok) {
    throw await failure(response);
  }

  return new Uint8Array(await response.arrayBuffer());
}

// ───── 字段目录与设计样例 ─────

export type DemoCatalogKey = 'purchase-order' | 'inspection-report';

export const getCatalog = (catalogKey: DemoCatalogKey = 'purchase-order') =>
  request<DataCatalog>('GET', `/api/catalog?catalogKey=${encodeURIComponent(catalogKey)}`);

export const renameCatalogField = (fieldKey: string, label: string, catalogKey: DemoCatalogKey = 'purchase-order') =>
  request<DataCatalog>('PATCH', `/api/catalogs/${encodeURIComponent(catalogKey)}/fields/${encodeURIComponent(fieldKey)}`, {
    body: { label },
  });

export const getDesignerSamples = (catalogKey: DemoCatalogKey = 'purchase-order') =>
  request<DesignerSampleInfo[]>('GET', `/api/designer/samples?catalogKey=${encodeURIComponent(catalogKey)}`);

export const getHostBindingPolicy = () =>
  request<HostBindingPolicy>('GET', '/api/host/binding-policy');

export const updateHostBindingPolicy = (designerPreviewMode: BindingMode) =>
  request<HostBindingPolicy>('PUT', '/api/host/binding-policy', { body: { designerPreviewMode } });

// ───── 模板 ─────

export const listTemplates = () => request<TemplateSummary[]>('GET', '/api/templates');

export const getTemplate = (key: string) => request<TemplateDetail>('GET', `/api/templates/${encodeURIComponent(key)}`);

export const createTemplate = (name: string, sourceTemplateKey?: string, catalogKey?: DemoCatalogKey) =>
  request<TemplateDetail>('POST', '/api/templates', { body: { name, sourceTemplateKey, catalogKey } });

export const saveDraft = (key: string, expectedRevision: number, template: ReportTemplate, catalogKey?: DemoCatalogKey) =>
  request<TemplateDetail>('PUT', `/api/templates/${encodeURIComponent(key)}/draft`, {
    body: { expectedRevision, template, catalogKey },
  });

export const publishTemplate = (key: string, expectedRevision: number) =>
  request<{ templateKey: string; version: number }>('POST', `/api/templates/${encodeURIComponent(key)}/publish`, {
    body: { expectedRevision },
  });

export const previewDraft = (
  templateKey: string,
  revision: number,
  template: ReportTemplate,
  sampleKey: string,
  catalogKey?: DemoCatalogKey,
) => request<RenderResponse>('POST', '/api/designer/preview', { body: { templateKey, revision, template, sampleKey, catalogKey } });

// ───── 业务单据 ─────

export const listPublishedTemplates = (catalogKey?: DemoCatalogKey) =>
  request<PublishedTemplateInfo[]>(
    'GET',
    catalogKey ? `/api/published-templates?catalogKey=${encodeURIComponent(catalogKey)}` : '/api/published-templates',
  );

export const listOrders = () => request<OrderSummary[]>('GET', '/api/orders');

export const renderOrder = (orderId: string, templateKey: string, templateVersion?: number, purposeNote?: string) =>
  request<RenderResponse>('POST', `/api/orders/${encodeURIComponent(orderId)}/render`, {
    body: { templateKey, templateVersion, purposeNote },
  });

/** 幂等键来自“归档这份制品”的意图（制品 id 不可变），重试时保持不变。 */
export const archiveOrder = (orderId: string, artifactId: string, expectedSnapshotVersion: string, idempotencyKey: string) =>
  request<ArchiveRecord>('POST', `/api/orders/${encodeURIComponent(orderId)}/archives`, {
    body: { artifactId, expectedSnapshotVersion },
    headers: { 'Idempotency-Key': idempotencyKey },
  });

export const listArchives = (orderId: string) =>
  request<ArchiveRecord[]>('GET', `/api/orders/${encodeURIComponent(orderId)}/archives`);

// ───── 第二业务样板：巡检报告 ─────

export const listInspections = () => request<OrderSummary[]>('GET', '/api/inspections');

export const renderInspection = (inspectionId: string, templateKey: string, templateVersion?: number, purposeNote?: string) =>
  request<RenderResponse>('POST', `/api/inspections/${encodeURIComponent(inspectionId)}/render`, {
    body: { templateKey, templateVersion, purposeNote },
  });

export const archiveInspection = (
  inspectionId: string,
  artifactId: string,
  expectedSnapshotVersion: string,
  idempotencyKey: string,
) =>
  request<ArchiveRecord>('POST', `/api/inspections/${encodeURIComponent(inspectionId)}/archives`, {
    body: { artifactId, expectedSnapshotVersion },
    headers: { 'Idempotency-Key': idempotencyKey },
  });

export const listInspectionArchives = (inspectionId: string) =>
  request<ArchiveRecord[]>('GET', `/api/inspections/${encodeURIComponent(inspectionId)}/archives`);

export const downloadArtifactBytes = (artifactId: string) => requestBytes(`/api/artifacts/${encodeURIComponent(artifactId)}/file`);

export const downloadArchiveBytes = (archiveId: string) => requestBytes(`/api/archives/${encodeURIComponent(archiveId)}/file`);

// ───── 视图辅助 ─────

export function toViewerArtifact(meta: ArtifactMeta, applied: ViewerCriteriaSnapshot): ViewerArtifactState {
  return {
    artifactId: meta.artifactId,
    purpose: meta.purpose,
    pageCount: meta.pageCount,
    pdfSha256: meta.pdfSha256,
    generatedAt: meta.generatedAt,
    fileName: meta.fileName,
    templateVersionLabel: meta.templateVersionLabel,
    datasetLabel: meta.datasetLabel,
    applied,
  };
}

export function saveBytesAsFile(bytes: Uint8Array, fileName: string): void {
  const url = URL.createObjectURL(new Blob([bytes as BlobPart], { type: 'application/pdf' }));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName;
  document.body.appendChild(anchor);
  anchor.click();
  anchor.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
