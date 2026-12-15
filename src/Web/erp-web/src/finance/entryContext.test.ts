import { describe, expect, it } from 'vitest';
import type { components } from '../api/schema';
import { effectText } from './AltEffectPanel';
import { groupByChart } from './EntryContextTabs';

type AltMapping = components['schemas']['EntryAltMappingDto'];

const mapping = (chartCode: string, lineNumber: number, targetCode: string | null): AltMapping => ({
  chartCode,
  chartName: `Plan ${chartCode}`,
  lineNumber,
  sourceCode: '628',
  side: 1,
  targetCode,
  targetName: targetCode === null ? null : 'Services',
  percentShare: targetCode === null ? null : '100',
  amountRon: '300.00',
});

describe('entry context (02.02, c2-01 / c2-02)', () => {
  it('groups the alternative mappings by chart, keeping the chart order', () => {
    const groups = groupByChart([mapping('IFRS', 1, '6100'), mapping('GRP', 1, null), mapping('IFRS', 2, null)]);
    expect(groups.map(([chart, rows]) => [chart, rows.length])).toEqual([
      ['IFRS', 2],
      ['GRP', 1],
    ]);
  });

  it('describes the effect of a line in an alternative chart', () => {
    expect(effectText('628', undefined)).toBe('628 → …');
    expect(effectText('6028', { ruleId: null, priority: null, note: null, targets: [] })).toBe('6028 → nemapat');
    expect(effectText('628', { ruleId: 1, priority: 10, note: null, targets: [{ accountId: 1, code: '6100', name: 'Services', percent: '100' }] })).toBe(
      '628 → 6100 Services',
    );
    expect(
      effectText('612', {
        ruleId: 2,
        priority: 10,
        note: null,
        targets: [
          { accountId: 1, code: '6110', name: 'A', percent: '60' },
          { accountId: 2, code: '6400', name: 'B', percent: '40' },
        ],
      }),
    ).toBe('612 → 6110 / 6400 (60 / 40%)');
  });
});
