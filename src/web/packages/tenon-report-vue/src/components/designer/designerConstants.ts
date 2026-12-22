import type { ReportBlock, TextAlign } from '../../types';

export type BandName = 'header' | 'footer';
export type BandSideKey = 'leftText' | 'centerText' | 'rightText';
export type MarginKey = 'marginTopMm' | 'marginRightMm' | 'marginBottomMm' | 'marginLeftMm';

export const FIELD_DRAG_TYPE = 'application/x-tenon-field';

export const BLOCK_KIND_LABEL: Record<ReportBlock['kind'], string> = {
  title: '标题',
  paragraph: '段落',
  fieldGrid: '主表字段',
  table: '明细表',
  signatureGrid: '签字区',
  image: '图片',
  checkGroup: '勾选组',
  group: '分组',
  barcode: '条码',
};

export const ALIGN_OPTIONS: Array<{ value: TextAlign; label: string }> = [
  { value: 'left', label: '左对齐' },
  { value: 'center', label: '居中' },
  { value: 'right', label: '右对齐' },
];

export const BAND_SIDES: Array<{ key: BandSideKey; short: 'left' | 'center' | 'right'; label: string }> = [
  { key: 'leftText', short: 'left', label: '左侧' },
  { key: 'centerText', short: 'center', label: '中间' },
  { key: 'rightText', short: 'right', label: '右侧' },
];

export const BAND_SIDE_SHORT: Record<BandSideKey, 'left' | 'center' | 'right'> = {
  leftText: 'left',
  centerText: 'center',
  rightText: 'right',
};

export const BAND_SIDE_LABEL: Record<BandSideKey, string> = {
  leftText: '左侧',
  centerText: '中间',
  rightText: '右侧',
};

export const MARGIN_FIELDS: Array<{ key: MarginKey; label: string }> = [
  { key: 'marginTopMm', label: '上边距 (mm)' },
  { key: 'marginRightMm', label: '右边距 (mm)' },
  { key: 'marginBottomMm', label: '下边距 (mm)' },
  { key: 'marginLeftMm', label: '左边距 (mm)' },
];
