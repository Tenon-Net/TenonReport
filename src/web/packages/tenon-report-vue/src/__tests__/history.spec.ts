import { describe, expect, it } from 'vitest';
import { HistoryManager } from '../history';
import { createRequestSequencer } from '../requestGuard';
import {
  addScalarFieldToTemplate,
  createBlankA4Template,
  createTableFromCollection,
  moveItem,
} from '../templateOps';
import type { FieldDescriptor } from '../types';

describe('HistoryManager', () => {
  it('supports undo, redo and truncates redo branch on new edits', () => {
    const history = new HistoryManager({ n: 0 });
    history.push({ n: 1 });
    history.push({ n: 2 });
    expect(history.current).toEqual({ n: 2 });
    expect(history.canUndo).toBe(true);

    expect(history.undo()).toEqual({ n: 1 });
    expect(history.canRedo).toBe(true);
    expect(history.redo()).toEqual({ n: 2 });
    expect(history.canRedo).toBe(false);

    history.undo();
    history.push({ n: 99 });
    expect(history.canRedo).toBe(false);
    expect(history.undo()).toEqual({ n: 1 });
  });

  it('isolates snapshots from caller mutation', () => {
    const history = new HistoryManager({ items: [1] });
    const snapshot = history.current;
    snapshot.items.push(2);
    expect(history.current.items).toEqual([1]);
  });

  it('coalesces rapid edits with the same key into one undo step', () => {
    const history = new HistoryManager({ text: '' });
    history.push({ text: 'a' }, 'text', 1000);
    history.push({ text: 'ab' }, 'text', 1100);
    history.push({ text: 'abc' }, 'text', 1200);
    expect(history.undo()).toEqual({ text: '' });
    expect(history.canUndo).toBe(false);
  });

  it('does not coalesce edits after the window or with different keys', () => {
    const history = new HistoryManager({ text: '' });
    history.push({ text: 'a' }, 'text', 1000);
    history.push({ text: 'ab' }, 'text', 5000);
    history.push({ text: 'ab', other: 1 } as never, 'other', 5100);
    expect(history.undo()).toEqual({ text: 'ab' });
    expect(history.undo()).toEqual({ text: 'a' });
    expect(history.undo()).toEqual({ text: '' });
  });

  it('reset clears the stacks', () => {
    const history = new HistoryManager({ n: 0 });
    history.push({ n: 1 });
    history.reset({ n: 10 });
    expect(history.canUndo).toBe(false);
    expect(history.canRedo).toBe(false);
    expect(history.current).toEqual({ n: 10 });
  });

  it('caps past history length at maxHistory', () => {
    const history = new HistoryManager({ n: 0 }, 800, 3);
    history.push({ n: 1 });
    history.push({ n: 2 });
    history.push({ n: 3 });
    history.push({ n: 4 });
    expect(history.undo()).toEqual({ n: 3 });
    expect(history.undo()).toEqual({ n: 2 });
    expect(history.undo()).toEqual({ n: 1 });
    expect(history.canUndo).toBe(false);
  });
});

describe('createRequestSequencer', () => {
  it('only treats the newest sequence number as applicable', () => {
    const sequencer = createRequestSequencer();
    const first = sequencer.next();
    const second = sequencer.next();
    expect(sequencer.isLatest(first)).toBe(false);
    expect(sequencer.isLatest(second)).toBe(true);
  });
});

describe('templateOps', () => {
  const collection: FieldDescriptor = {
    fieldKey: 'rows',
    label: '明细',
    dataType: 'collection',
    required: false,
    nullable: true,
    children: [
      { fieldKey: 'code', label: '编码', dataType: 'string', required: true, nullable: false },
      { fieldKey: 'amount', label: '金额', dataType: 'number', required: true, nullable: false, decimals: 2 },
    ],
  };

  it('creates a blank A4 template', () => {
    const template = createBlankA4Template('blank', '空白');
    expect(template.page.widthMm).toBe(210);
    expect(template.page.heightMm).toBe(297);
    expect(template.blocks).toEqual([]);
  });

  it('builds a table from a collection with stable column ids and inherited decimals', () => {
    const table = createTableFromCollection(collection);
    expect(table.datasetKey).toBe('rows');
    expect(table.columns.map((c) => c.columnId)).toEqual(['col-seq', 'col-code', 'col-amount']);
    const amount = table.columns.find((c) => c.columnId === 'col-amount');
    expect(amount?.format).toEqual({ decimals: 2, useGrouping: true });
    expect(amount?.align).toBe('right');
    expect(amount?.required).toBe(true);
    expect(table.rowKeyField).toBe('code');
  });

  it('adds scalar fields to the selected grid or creates one', () => {
    const base = createBlankA4Template('t', 'T');
    const field: FieldDescriptor = { fieldKey: 'no', label: '单号', dataType: 'string', required: true, nullable: false };

    const first = addScalarFieldToTemplate(base, field, null);
    expect(first.template.blocks).toHaveLength(1);
    expect(base.blocks).toHaveLength(0);

    const second = addScalarFieldToTemplate(first.template, field, first.blockId);
    expect(second.template.blocks).toHaveLength(1);
    const grid = second.template.blocks[0];
    expect(grid?.kind === 'fieldGrid' && grid.items.length).toBe(2);
  });

  it('moves items within bounds only', () => {
    const items = [1, 2, 3];
    expect(moveItem(items, 0, -1)).toBe(false);
    expect(moveItem(items, 0, 1)).toBe(true);
    expect(items).toEqual([2, 1, 3]);
    expect(moveItem(items, 2, 1)).toBe(false);
  });
});
