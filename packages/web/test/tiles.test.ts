import { describe, expect, it } from 'vitest';
import { gridFor, shownTabs } from '../src/tiles.ts';

describe('gridFor', () => {
  it('takes a fixed layout as it is', () => {
    expect(gridFor('3x2', 2)).toEqual({ columns: 3, rows: 2 });
    expect(gridFor('1x2', 5)).toEqual({ columns: 1, rows: 2 });
    expect(gridFor('3x3', 1)).toEqual({ columns: 3, rows: 3 });
  });

  it('picks Auto’s grid by the number of sessions', () => {
    const grids = [1, 2, 3, 4, 5, 6, 7, 8, 9].map((n) => {
      const { columns, rows } = gridFor('auto', n);
      return `${columns}x${rows}`;
    });
    expect(grids).toEqual(['1x1', '2x1', '2x2', '2x2', '3x2', '3x2', '3x3', '3x3', '3x3']);
  });

  it('never goes past 3 by 3', () => {
    expect(gridFor('auto', 10)).toEqual({ columns: 3, rows: 3 });
  });
});

describe('shownTabs', () => {
  it('shows every tab when they fit, in tab order', () => {
    expect(shownTabs([1, 2, 3], [3, 1, 2], 4)).toEqual([1, 2, 3]);
  });

  it('shows those used most recently, in tab order', () => {
    expect(shownTabs([1, 2, 3, 4, 5], [5, 2, 4, 1, 3], 2)).toEqual([2, 5]);
  });

  it('fills up with tabs never used', () => {
    expect(shownTabs([1, 2, 3, 4], [3], 2)).toEqual([1, 3]);
  });
});
