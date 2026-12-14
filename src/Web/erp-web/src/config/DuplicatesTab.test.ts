import { describe, expect, it } from 'vitest';
import { t } from '../i18n';
import { MERGE_EFFECTS, reasonsText } from './DuplicatesTab';

describe('dublurile', () => {
  it('motivele se arată în română', () => {
    expect(reasonsText('Email,Name')).toBe('același e-mail, aceeași denumire');
    expect(reasonsText('Iban')).toBe('același IBAN');
  });

  it('confirmarea spune ce se mută și ce rămâne, pentru parteneri și articole (N5.7)', () => {
    for (const effects of [MERGE_EFFECTS[1], MERGE_EFFECTS[2]]) {
      expect(effects.moves.length).toBeGreaterThan(0);
      expect(effects.stays.length).toBeGreaterThan(0);
      for (const key of [...effects.moves, ...effects.stays]) {
        expect(t(key)).not.toBe(key);
      }
    }
    expect(MERGE_EFFECTS[1].stays.map((k) => t(k)).join(' ')).toContain('documentele validate');
    expect(MERGE_EFFECTS[2].stays.map((k) => t(k)).join(' ')).toContain('stoc');
  });
});
