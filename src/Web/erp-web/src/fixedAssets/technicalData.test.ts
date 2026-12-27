import { describe, expect, it } from 'vitest';
import { invariantNumber, technicalDraftOf, technicalErrors, technicalValues } from './TechnicalDataTab';

const definitions = [
  { id: 1, code: 'PUTERE', name: 'Putere', dataType: 2, section: 'Date tehnice', sortOrder: 10, isRequired: true },
  { id: 2, code: 'PRODUCATOR', name: 'Producător', dataType: 1, section: 'Date tehnice', sortOrder: 20, isRequired: false },
  { id: 3, code: 'CLASA', name: 'Clasă', dataType: 6, section: 'Siguranță', sortOrder: 30, isRequired: false },
  { id: 4, code: 'ATEX', name: 'ATEX', dataType: 4, section: 'Siguranță', sortOrder: 40, isRequired: false },
];
const none = { valueText: null, valueNumber: null, valueDate: null, valueBool: null, valueOptionId: null, valueUserId: null };

describe('Mijloace fixe › datele tehnice (M2.7e)', () => {
  it('citește numărul cu virgulă sau punct, cu cel mult 6 zecimale', () => {
    expect(invariantNumber('1.234,5')).toBe('1234.5');
    expect(invariantNumber(' 37.5 ')).toBe('37.5');
    expect(invariantNumber('1,1234567')).toBeUndefined();
    expect(invariantNumber('mult')).toBeUndefined();
  });

  it('formularul pleacă din valorile salvate și trimite doar ce e completat', () => {
    const draft = technicalDraftOf({
      definitions,
      options: [],
      users: [],
      values: [
        { ...none, propertyDefinitionId: 1, valueNumber: '37.5' },
        { ...none, propertyDefinitionId: 3, valueOptionId: 7 },
        { ...none, propertyDefinitionId: 3, valueOptionId: 8 },
      ],
    });
    expect(draft).toEqual({ 1: '37,5', 2: '', 3: ['7', '8'], 4: '' });
    expect(technicalValues({ ...draft, 2: ' Atlas ', 4: 'false' }, definitions)).toEqual([
      { ...none, propertyDefinitionId: 1, valueNumber: '37.5' },
      { ...none, propertyDefinitionId: 2, valueText: 'Atlas' },
      { ...none, propertyDefinitionId: 3, valueOptionId: 7 },
      { ...none, propertyDefinitionId: 3, valueOptionId: 8 },
      { ...none, propertyDefinitionId: 4, valueBool: false },
    ]);
  });

  it('un număr care nu se poate citi pleacă așa cum e scris, ca serverul să îl refuze pe câmp', () => {
    for (const text of ['1.500', '1.500 kW']) {
      expect(technicalValues({ 1: text }, definitions)[0]?.valueNumber).toContain(text);
    }
  });

  it('cere proprietățile obligatorii și numerele valide', () => {
    expect(technicalErrors({ 1: '', 2: '', 3: [], 4: '' }, definitions)).toEqual({ 1: 'fa.tech.required' });
    expect(technicalErrors({ 1: '12,3,4' }, definitions)).toEqual({ 1: 'fa.tech.numberInvalid' });
  });
});
