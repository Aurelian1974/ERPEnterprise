import { screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { FxDifferencesPage } from './FxDifferencesPage';
import { FxRevaluationPage } from './FxRevaluationPage';

// Totalurile valutare vin de pe server, pe toate rândurile; tabelul arată numai primele și spune asta (R257).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

afterEach(() => {
  unsavedChanges.clear();
});

/** Valoarea indicatorului cu eticheta dată, fără spațiile dintre grupele de cifre. */
const kpi = (label: string): string => {
  const box = [...document.querySelectorAll('.kpi')].find((k) => k.querySelector('.kpi-label')?.textContent === label);
  return (box?.querySelector('.kpi-value')?.textContent ?? '').replace(/\s/g, '');
};

const difference = {
  id: 1,
  differenceDate: '2026-12-20',
  source: 1,
  partnerId: 3,
  partnerName: 'Furnizor',
  role: 2,
  openItemId: 4,
  documentNo: 'F1',
  allocationId: 5,
  counterDocumentNo: 'OP1',
  accountCode: null,
  counterAccountCode: null,
  currencyCode: 'EUR',
  foreignAmount: '100.00',
  carryingAmountRon: '500.00',
  settlementAmountRon: '490.00',
  differenceRon: '10.00',
  glAccountCode: '765',
  isIndexed: false,
  isReversal: false,
  isCorrection: false,
};

const differences = (total: number) => ({
  '/api/finance/fx/differences': {
    from: '2026-12-01',
    to: '2026-12-28',
    gainRon: '900.00',
    lossRon: '250.00',
    netRon: '650.00',
    correctionsRon: '0.00',
    accounts: [{ glAccountCode: '765', differenceRon: '900.00' }],
    items: [difference],
    total,
  },
});

describe('Diferențe de curs', () => {
  it('spune câte rânduri are filtrul când tabelul arată numai o parte', async () => {
    showScreen(<FxDifferencesPage />, { reads: differences(1204) });
    expect(await screen.findByText(t('fx.diff.shown', { shown: '1', total: '1.204' }))).toBeVisible();
    expect(screen.getByText('1.204')).toBeVisible();
    expect(kpi(t('fx.diff.gain'))).toBe('900,00RON');
  });

  it('nu spune nimic în plus când le arată pe toate', async () => {
    showScreen(<FxDifferencesPage />, { reads: differences(1) });
    expect(await screen.findByText('Furnizor')).toBeVisible();
    expect(screen.queryByText(t('fx.diff.shown', { shown: 1, total: 1 }))).toBeNull();
  });
});

const line = (id: number, differenceRon: string) => ({
  id,
  elementKind: 1,
  openItemId: id,
  documentNo: `F${id}`,
  partnerId: 3,
  partnerName: `Partener ${id}`,
  role: 1,
  currencyCode: 'EUR',
  foreignAmount: '100.00',
  rate: '5',
  carryingAmountRon: '490.00',
  revaluedAmountRon: '500.00',
  differenceRon,
  glAccountCode: '765',
  counterGlAccountCode: '4111',
  isCorrection: false,
  correctedRunId: null,
});

const run = (status: number, lineCount: number) => ({
  '/api/finance/fx/revaluations': [
    {
      id: 7,
      number: 'RV 2026-11/1',
      periodYear: 2026,
      periodMonth: 11,
      revaluationDate: '2026-11-30',
      rateDate: '2026-11-28',
      status,
      netRon: '0.00',
      isStale: false,
    },
  ],
  '/api/finance/fx/revaluations/{id}': {
    id: 7,
    number: 'RV 2026-11/1',
    periodYear: 2026,
    periodMonth: 11,
    revaluationDate: '2026-11-30',
    rateDate: '2026-11-28',
    status,
    totalGainRon: status === 1 ? '0.00' : '777.00',
    totalLossRon: status === 1 ? '0.00' : '7.00',
    lineCount,
    rates: [],
    currencies: [
      { currencyCode: 'EUR', lines: 1500, foreignAmount: '0.00', carryingAmountRon: '0.00', revaluedAmountRon: '0.00', gainRon: '300.10', lossRon: '40.05' },
      { currencyCode: 'USD', lines: 2, foreignAmount: '0.00', carryingAmountRon: '0.00', revaluedAmountRon: '0.00', gainRon: '0.20', lossRon: '0.00' },
    ],
    lines: [line(1, '10.00'), line(2, '-5.00')],
    rowVersion: 'AAA=',
  },
});

describe('Reevaluare valutară', () => {
  it('totalurile ciornei sunt cele pe monede, nu suma liniilor arătate', async () => {
    showScreen(<FxRevaluationPage />, { reads: run(1, 1502) });
    expect(await screen.findByText(t('fx.run.shown', { shown: '2', total: '1.502' }))).toBeVisible();
    expect(kpi(t('fx.run.gain'))).toBe('300,30');
    expect(kpi(t('fx.run.loss'))).toBe('40,05');
    expect(kpi(t('fx.run.net'))).toBe('+260,25RON');
  });

  it('rularea validată își arată totalurile scrise, iar cu toate liniile arătate nu spune nimic în plus', async () => {
    showScreen(<FxRevaluationPage />, { reads: run(2, 2) });
    expect(await screen.findByText('Partener 1')).toBeVisible();
    expect(kpi(t('fx.run.gain'))).toBe('777,00');
    expect(kpi(t('fx.run.loss'))).toBe('7,00');
    expect(screen.queryByText(t('fx.run.shown', { shown: 2, total: 2 }))).toBeNull();
  });
});
