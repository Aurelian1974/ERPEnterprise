import { describe, expect, it } from 'vitest';
import { blankLabelFormat, blankSeries, fieldsText, labelFormatErrors, labelPreviewPath, seriesErrors } from './LabelSettingsForms';

describe('formatele și seriile etichetelor (M7.7b)', () => {
  it('validează formatul ca serverul', () => {
    const ok = { ...blankLabelFormat(), code: 'ET-30-DM', name: 'DataMatrix 30', symbology: 'DataMatrix' };
    expect(labelFormatErrors(ok)).toEqual({});
    expect(labelFormatErrors({ ...ok, code: 'cu spațiu', widthMm: '5', fields: '' })).toEqual({
      code: 'fa.nom.codeInvalid',
      size: 'fa.lbl.sizeInvalid',
      fields: 'fa.lbl.fieldsRequired',
    });
  });

  it('păstrează ordinea câmpurilor', () => {
    expect(fieldsText(['Location', 'InventoryNumber'])).toBe('InventoryNumber,Location');
  });

  it('numărul următor nu scade', () => {
    const s = { ...blankSeries(1), id: 3, prefix: 'MF', nextNumber: 40 };
    expect(seriesErrors(s, 41)).toEqual({ nextNumber: 'fa.lbl.nextNumberInvalid' });
    expect(seriesErrors(s, 40)).toEqual({});
    expect(seriesErrors({ ...s, prefix: ' ', padding: 13 }, null)).toEqual({ prefix: 'fa.lbl.prefixRequired', padding: 'fa.lbl.paddingInvalid' });
  });
});

describe('previzualizarea formatului de etichetă (plan 5.1, E10)', () => {
  it('trimite simbologia, dimensiunile și câmpurile formularului', () => {
    expect(labelPreviewPath({ symbology: 'QR', widthMm: '40.5', heightMm: '25', fields: 'InventoryNumber,Name' })).toBe(
      '/api/fixed-assets/label-formats/preview?symbology=QR&widthMm=40.5&heightMm=25&fields=InventoryNumber%2CName',
    );
  });
});
