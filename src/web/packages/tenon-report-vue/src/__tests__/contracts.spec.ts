import { describe, expect, it } from 'vitest';
import { HistoryManager } from '../history';
import {
  createBlankA4Template,
  createCheckGroupBlock,
  createGroupFromCollection,
  createImageBlock,
  findBlock,
  findBlockLocation,
  resolveScopedCatalogFields,
} from '../templateOps';
import {
  isReportTemplate,
  isViewerStateStale,
  type DataCatalog,
  type ReportTemplate,
  type ViewerArtifactState,
} from '../types';

describe('@tenon-report/vue contracts', () => {
  it('validates report template guard', () => {
    const template: ReportTemplate = {
      schemaVersion: '1.0',
      templateKey: 'demo-sheet',
      name: '示例报表',
      page: {
        widthMm: 210,
        heightMm: 297,
        orientation: 'portrait',
        marginTopMm: 14,
        marginRightMm: 14,
        marginBottomMm: 16,
        marginLeftMm: 14,
        fontKey: 'default-cjk',
      },
      blocks: [],
    };

    expect(isReportTemplate(template)).toBe(true);
    expect(isReportTemplate(null)).toBe(false);
    expect(isReportTemplate({ schemaVersion: '1.0' })).toBe(false);
  });

  it('detects stale viewer artifact when pending criteria changes', () => {
    const artifact: ViewerArtifactState = {
      artifactId: 'art-001',
      purpose: 'previewSample',
      pageCount: 3,
      pdfSha256: 'abc123',
      generatedAt: '2026-12-16T00:00:00Z',
      applied: {
        templateKey: 'demo-sheet',
        templateRevision: 'rev-1',
        criteriaHash: 'hash-a',
      },
    };

    expect(
      isViewerStateStale(artifact, {
        templateKey: 'demo-sheet',
        templateRevision: 'rev-1',
        criteriaHash: 'hash-a',
      }),
    ).toBe(false);

    expect(
      isViewerStateStale(artifact, {
        templateKey: 'demo-sheet',
        templateRevision: 'rev-2',
        criteriaHash: 'hash-a',
      }),
    ).toBe(true);
  });

  it('creates image, checkGroup, and nested group blocks with scoped catalog resolution and undo/redo', () => {
    const catalog: DataCatalog = {
      catalogKey: 'generic-doc',
      version: '1.0',
      fields: [
        { fieldKey: 'docNo', label: '编号', dataType: 'string', required: true, nullable: false },
        { fieldKey: 'category', label: '类别', dataType: 'string', required: false, nullable: true },
        {
          fieldKey: 'sections',
          label: '分段',
          dataType: 'collection',
          required: true,
          nullable: false,
          children: [
            { fieldKey: 'secName', label: '分段名', dataType: 'string', required: true, nullable: false },
            {
              fieldKey: 'rows',
              label: '分段明细',
              dataType: 'collection',
              required: true,
              nullable: false,
              children: [
                { fieldKey: 'code', label: '代码', dataType: 'string', required: true, nullable: false },
              ],
            },
          ],
        },
      ],
    };

    const base = createBlankA4Template('tpl-1', '通用模板');
    const history = new HistoryManager(base);
    const img = createImageBlock('res-banner');
    const check = createCheckGroupBlock('category');
    const group = createGroupFromCollection(catalog.fields[2]!);
    expect(group.kind).toBe('group');
    expect(group.children).toHaveLength(1);
    expect(group.children[0]!.kind).toBe('table');

    const updated: ReportTemplate = { ...base, blocks: [img, check, group] };
    history.push(updated);

    const nestedTableId = group.children[0]!.blockId;
    expect(findBlock(history.current, nestedTableId)?.kind).toBe('table');
    const loc = findBlockLocation(history.current.blocks, nestedTableId);
    expect(loc?.ancestorGroups.map((g) => g.blockId)).toEqual([group.blockId]);
    const scoped = resolveScopedCatalogFields(catalog, loc!.ancestorGroups);
    expect(scoped.map((f) => f.fieldKey)).toEqual(['secName', 'rows']);

    const undone = history.undo();
    expect(undone?.blocks).toHaveLength(0);
    const redone = history.redo();
    expect(redone?.blocks).toHaveLength(3);
  });
});
