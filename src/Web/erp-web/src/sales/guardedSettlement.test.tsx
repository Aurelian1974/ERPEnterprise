import { fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { changeReads, failWrites, rereadAll, showScreen, writes } from '../testing/formHarness';
import { RebateSettlementPage } from './RebatesPages';

// Decontul de rabat rămâne pe ecran după aprobare (R236-5): nota pleacă cu versiunea întoarsă de ea, iar motivul ales nu se pierde la recitire.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

afterEach(() => unsavedChanges.clear());

const PATH = '/api/sales/rebate-settlements/{id}';
const settlement = (status: number, rowVersion: string) => ({
  id: 4,
  agreementCode: 'R4',
  partnerName: 'Client',
  periodFrom: '2026-01-01',
  periodTo: '2026-03-31',
  status,
  basis: 1,
  turnoverNet: '1000',
  tierPct: '2',
  rebateAmount: '20',
  alreadyGranted: '0',
  toGrant: '20',
  vat: [],
  creditNoteId: null,
  rowVersion,
});
const open = async (status: number) => {
  const view = showScreen(<RebateSettlementPage />, {
    reads: {
      '/api/core/me': { companyId: 1, userId: 1, modules: ['Sales'], permissions: ['Sales.Rebate.Settle', 'Sales.CreditNote.Edit'] },
      '/api/sales/nomenclatures/{kind}': [{ id: 4, code: 'M4', name: 'Rabat', isActive: true, reasonKind: 4 }],
      [PATH]: settlement(status, 'A'),
    },
    path: '/vanzari/rabaturi/deconturi/:id',
    at: '/vanzari/rabaturi/deconturi/4',
  });
  await screen.findByRole('button', { name: t(status === 1 ? 'sales.rs.approve' : 'sales.rs.emit') });
  return view;
};
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const reason = () => screen.getByLabelText(t('sales.ret.reason'));

describe('decontul de rabat', () => {
  it('motivul ales rămâne la recitirea altei versiuni, iar nota pleacă cu versiunea citită', async () => {
    const { client } = await open(2);
    await screen.findByRole('option', { name: /M4/ });
    fireEvent.change(reason(), { target: { value: '4' } });
    changeReads({ [PATH]: settlement(2, 'B') });
    await rereadAll(client);
    expect(reason()).toHaveValue('4');
    press(t('sales.rs.emit'));
    await waitFor(() => expect(writes.at(-1)?.body).toMatchObject({ reasonId: 4, rowVersion: 'B' }));
  });

  it('a doua apăsare după o aprobare nerecitită pleacă cu versiunea întoarsă de prima', async () => {
    await open(1);
    changeReads({
      [PATH]: () => {
        throw new Error('Fără rețea');
      },
    });
    press(t('sales.rs.approve'));
    await waitFor(() => expect(writes).toHaveLength(1));
    await waitFor(() => {
      press(t('sales.rs.approve'));
      expect(writes).toHaveLength(2);
    });
    expect(writes.map((w) => w.body)).toMatchObject([{ rowVersion: 'A' }, { rowVersion: 'NOU' }]);
  });

  it('eroarea aprobării dispare când se citește altă versiune', async () => {
    const { client } = await open(1);
    failWrites(true);
    press(t('sales.rs.approve'));
    expect(await screen.findByText('Refuzat de server.')).toBeInTheDocument();
    changeReads({ [PATH]: settlement(2, 'B') });
    await rereadAll(client);
    expect(screen.queryByText('Refuzat de server.')).toBeNull();
  });
});
