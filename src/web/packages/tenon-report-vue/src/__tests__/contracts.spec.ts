import { describe, expect, it } from 'vitest';
import { HistoryManager } from '../history';
import {
  PAGE_SIZE_PRESETS,
  applyPageSizePreset,
  createBarcodeBlock,
  createBlankA4Template,
  createCheckGroupBlock,
  createGroupFromCollection,
  createImageBlock,
  createQrCodeBlock,
  createSplitSignatureGridBlock,
  detectPageSizePresetKey,
  findBlock,
  findBlockLocation,
  resolveScopedCatalogFields,
} from '../templateOps';
import {
  isReportTemplate,
  isViewerStateStale,
  type BarcodeBlock,
  type BindingMode,
  type BindingOptions,
  type DataCatalog,
  type RenderDiagnostic,
  type ReportTemplate,
  type SignatureGridBlock,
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

  it('supports split-column composite signature block, multi-signer bindings, and legacy compatibility', () => {
    const base = createBlankA4Template('tpl-sig', '组合签字测试');
    const splitSig = createSplitSignatureGridBlock();
    splitSig.slots[1] = {
      ...splitSig.slots[1]!,
      entriesFieldKey: 'reviewers',
      entryNameField: 'name',
      entryDepartmentField: 'department',
      entryDateField: 'date',
      blankHint: '暂无审批节点',
    };

    const history = new HistoryManager(base);
    history.push({ ...base, blocks: [splitSig] });

    const serialized = JSON.stringify(history.current);
    const parsed = JSON.parse(serialized) as ReportTemplate;
    expect(isReportTemplate(parsed)).toBe(true);
    const restoredSig = parsed.blocks[0] as SignatureGridBlock;
    expect(restoredSig.layoutMode).toBe('splitColumns');
    expect(restoredSig.leftColumnWeight).toBe(6);
    expect(restoredSig.rightColumnWeight).toBe(4);
    expect(restoredSig.slots[0]?.placement).toBe('top');
    expect(restoredSig.slots[1]?.entriesFieldKey).toBe('reviewers');
    expect(restoredSig.slots[1]?.entryDepartmentField).toBe('department');

    expect(history.undo()?.blocks).toHaveLength(0);
    expect(history.redo()?.blocks).toHaveLength(1);

    // 旧版仅含单人字段的 signatureGrid 可无字段缺失地读取
    const legacyTemplateJson = JSON.stringify({
      schemaVersion: '1.0',
      templateKey: 'legacy-sig',
      name: '旧版签字',
      page: base.page,
      blocks: [
        {
          kind: 'signatureGrid',
          blockId: 'blk-sig-legacy',
          label: '签字区',
          columns: 2,
          keepTogether: 'required',
          slots: [{ slotId: 's1', roleTitle: '经办', nameFieldKey: 'handler', dateFieldKey: 'signDate', minHeightMm: 24 }],
        },
      ],
    });
    const legacyParsed = JSON.parse(legacyTemplateJson) as ReportTemplate;
    expect(isReportTemplate(legacyParsed)).toBe(true);
    expect((legacyParsed.blocks[0] as SignatureGridBlock).layoutMode).toBeUndefined();
  });

  it('supports dynamic business field placeholders and system page variables in header and footer with undo/redo', () => {
    const base = createBlankA4Template('tpl-band', '动态页眉页脚模板');
    const history = new HistoryManager(base);

    const withHeader: ReportTemplate = {
      ...base,
      header: {
        leftText: '{{companyName}}',
        centerText: '{{reportTitle}}',
        rightText: '文件编号：{{documentNo}}\n仓库：{{warehouseName}}',
        fontSizePt: 8.5,
        heightMm: 14,
      },
    };
    history.push(withHeader);

    const withFooter: ReportTemplate = {
      ...withHeader,
      footer: {
        leftText: '{{classification}}',
        centerText: '第 {page} 页，共 {totalPages} 页',
        rightText: '版本：{{documentRevision}}',
        fontSizePt: 8,
        heightMm: 9,
      },
    };
    history.push(withFooter);

    const roundTripped = JSON.parse(JSON.stringify(history.current)) as ReportTemplate;
    expect(isReportTemplate(roundTripped)).toBe(true);
    expect(roundTripped.header?.leftText).toBe('{{companyName}}');
    expect(roundTripped.header?.centerText).toBe('{{reportTitle}}');
    expect(roundTripped.header?.rightText).toContain('{{documentNo}}');
    expect(roundTripped.header?.heightMm).toBe(14);
    expect(roundTripped.footer?.centerText).toBe('第 {page} 页，共 {totalPages} 页');
    expect(roundTripped.footer?.rightText).toBe('版本：{{documentRevision}}');

    const undoneOnce = history.undo();
    expect(undoneOnce?.footer).toBeUndefined();
    expect(undoneOnce?.header?.leftText).toBe('{{companyName}}');

    const undoneTwice = history.undo();
    expect(undoneTwice?.header).toBeUndefined();

    const redone = history.redo();
    expect(redone?.header?.rightText).toBe('文件编号：{{documentNo}}\n仓库：{{warehouseName}}');
  });

  it('supports binding mode options and diagnostic expression/suggestion metadata', () => {
    const mode: BindingMode = 'strict';
    const options: BindingOptions = { mode };
    const undefinedDiag: RenderDiagnostic = {
      severity: 'error',
      code: 'UNDEFINED_FIELD',
      stage: 'binding',
      blockId: 'page-header',
      columnId: 'right',
      fieldKey: 'documentNo',
      message: '页眉右侧：字段“documentNo”在当前数据上下文中不存在。',
    };
    const variableDiag: RenderDiagnostic = {
      severity: 'warning',
      code: 'INVALID_SCHEMA',
      stage: 'schema',
      blockId: 'page-footer',
      columnId: 'center',
      expression: '{totalPage}',
      suggestion: '{totalPages}',
      message: '页脚中间：未知系统变量 {totalPage}，您是否想使用 {totalPages}？',
    };

    expect(options.mode).toBe('strict');
    expect(undefinedDiag.code).toBe('UNDEFINED_FIELD');
    expect(variableDiag.expression).toBe('{totalPage}');
    expect(variableDiag.suggestion).toBe('{totalPages}');
  });

  it('supports generic page size presets, custom dimensions, and safe margin clamping with undo/redo', () => {
    const base = createBlankA4Template('tpl-size', '纸张预设测试');
    expect(detectPageSizePresetKey(base.page)).toBe('a4');
    expect(PAGE_SIZE_PRESETS.some((p) => p.key === 'a5')).toBe(true);

    const history = new HistoryManager(base);

    // 切换到 100x100 方卡预设：原 14/14/16/14mm 边距对称收敛至 6mm
    const squareCardPage = applyPageSizePreset(base.page, 'card-100x100');
    expect(squareCardPage.marginTopMm).toBe(6);
    expect(squareCardPage.marginRightMm).toBe(6);
    expect(squareCardPage.marginBottomMm).toBe(6);
    expect(squareCardPage.marginLeftMm).toBe(6);

    // 切换到 80x60 紧凑短票预设：边距收敛到 4mm
    const compactPage = applyPageSizePreset(base.page, 'card-80x60');
    expect(compactPage.widthMm).toBe(80);
    expect(compactPage.heightMm).toBe(60);
    expect(compactPage.marginLeftMm).toBeLessThanOrEqual(6);
    expect(compactPage.marginTopMm).toBeLessThanOrEqual(6);
    expect(detectPageSizePresetKey(compactPage)).toBe('card-80x60');
    history.push({ ...base, page: compactPage });

    // 手动调整为任意宽高时自动归为 custom
    const customPage = { ...compactPage, widthMm: 120, heightMm: 90 };
    expect(detectPageSizePresetKey(customPage)).toBe('custom');
    history.push({ ...base, page: customPage });

    expect(history.undo()?.page.widthMm).toBe(80);
    expect(history.undo()?.page.widthMm).toBe(210);
    expect(history.redo()?.page.heightMm).toBe(60);
  });

  it('creates code128 and qrCode barcode blocks with field/template bindings and round-trip serialization', () => {
    const base = createBlankA4Template('tpl-bc', '条码与二维码契约');
    const c128 = createBarcodeBlock('docNo');
    const qr = createQrCodeBlock();
    qr.valueTemplate = 'DOC:{{docNo}}|VER:{{version}}';
    qr.qrEccLevel = 'q';

    expect(c128.kind).toBe('barcode');
    expect(c128.symbology).toBe('code128');
    expect(c128.fieldKey).toBe('docNo');
    expect(c128.valueTemplate).toBeUndefined();
    expect(c128.showValueText).toBe(true);

    expect(qr.kind).toBe('barcode');
    expect(qr.symbology).toBe('qrCode');
    expect(qr.fieldKey).toBeUndefined();
    expect(qr.valueTemplate).toBe('DOC:{{docNo}}|VER:{{version}}');
    expect(qr.showValueText).toBe(false);

    const history = new HistoryManager(base);
    history.push({ ...base, blocks: [c128, qr] });

    const roundTripped = JSON.parse(JSON.stringify(history.current)) as ReportTemplate;
    expect(isReportTemplate(roundTripped)).toBe(true);
    expect(roundTripped.blocks).toHaveLength(2);
    expect((roundTripped.blocks[0] as BarcodeBlock).symbology).toBe('code128');
    expect((roundTripped.blocks[1] as BarcodeBlock).qrEccLevel).toBe('q');

    expect(history.undo()?.blocks).toHaveLength(0);
    expect(history.redo()?.blocks).toHaveLength(2);
  });
});
