import { describe, expect, it } from 'vitest';
import { committeeProblems, progressPercent, saveBody, type CommitteeDraft, type CountDraft } from './countApi';

const committee = (o: Partial<CommitteeDraft>): CommitteeDraft => ({
  committeeNo: 1,
  name: 'Comisia centrală',
  isCentral: true,
  members: [{ employeeId: 1, isChair: true }],
  locationIds: [],
  ...o,
});

describe('inventarierea (M7.1, m7-01)', () => {
  it('cere nume, membri și exact un președinte; o singură comisie centrală; locațiile comisiilor în perimetru', () => {
    expect(committeeProblems([committee({})], [])).toEqual([]);
    expect(committeeProblems([committee({}), committee({ committeeNo: 2 })], [])).toContain('central');
    expect(committeeProblems([committee({ members: [] })], [])).toEqual(['chair:1']);
    expect(
      committeeProblems(
        [
          committee({
            members: [
              { employeeId: 1, isChair: true },
              { employeeId: 2, isChair: true },
            ],
          }),
        ],
        [],
      ),
    ).toEqual(['chair:1']);
    expect(committeeProblems([committee({ isCentral: false, name: ' ', locationIds: [7] })], [5])).toEqual(['name:1', 'location:1']);
    expect(committeeProblems([committee({ isCentral: false, locationIds: [7] })], [])).toEqual([]);
  });

  it('procentul verificat se rotunjește în jos', () => {
    expect(progressPercent(0, 0)).toBe(0);
    expect(progressPercent(1638, 1639)).toBe(99);
    expect(progressPercent(1639, 1639)).toBe(100);
  });

  it('trimite câmpurile goale ca null și comisiile cu locațiile lor', () => {
    const draft: CountDraft = {
      id: null,
      transactionTypeId: 3,
      countDate: '2026-12-31',
      dueDate: '',
      includeAssets: true,
      includeInUse: false,
      includeThirdParty: true,
      decisionReference: ' 22/2026 ',
      notes: '',
      locationIds: [5],
      groupIds: [7],
      committees: [committee({ isCentral: false, name: ' Sala ', locationIds: [5] })],
      rowVersion: null,
    };
    expect(saveBody(draft)).toEqual({
      id: null,
      transactionTypeId: 3,
      countDate: '2026-12-31',
      dueDate: null,
      includeAssets: true,
      includeInUse: false,
      includeThirdParty: true,
      decisionReference: '22/2026',
      notes: null,
      locationIds: [5],
      groupIds: [7],
      committees: [{ committeeNo: 1, name: 'Sala', isCentral: false, members: [{ employeeId: 1, isChair: true }], locationIds: [5] }],
      rowVersion: null,
    });
  });

  it('fără mijloace fixe nu trimite grupele', () => {
    const draft: CountDraft = {
      id: null,
      transactionTypeId: 3,
      countDate: '2026-12-31',
      dueDate: '',
      includeAssets: false,
      includeInUse: true,
      includeThirdParty: false,
      decisionReference: '',
      notes: '',
      locationIds: [],
      groupIds: [7],
      committees: [],
      rowVersion: null,
    };
    expect(saveBody(draft).groupIds).toEqual([]);
  });
});
