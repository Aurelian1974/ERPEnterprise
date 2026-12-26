import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { WorkArea } from '../components/WorkArea';
import { t } from '../i18n';
import { showScreen, writes } from '../testing/formHarness';
import { TreasurySettingsTab } from './TreasurySettingsTab';

// Configurare › Finanțe › Trezorerie: cât răspunde serverul, setările nu primesc modificări pe care răspunsul le-ar șterge (UI-18, R236).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);

/** Răspunsul unei scrieri, ținut pe loc până îl cere testul. */
let release: () => void = () => undefined;
const held = () =>
  new Promise((resolve) => {
    release = () => resolve({ id: 1 });
  });
const answer = async () => {
  await waitFor(() => expect(area()).toHaveAttribute('inert'));
  release();
  await waitFor(() => expect(area()).not.toHaveAttribute('inert'));
};
const area = () => screen.getByRole('main', { hidden: true });
afterEach(() => release());

const settings = {
  requireApproval: false,
  autoValidateLevel: 0,
  cardFeeTolerancePercent: '3.00',
  cardSettlementDays: 2,
  advanceSettlementWorkingDays: 3,
  separateExpenseReportDuties: true,
  requireSpvInvoice: 1,
  writeOffMaxAmountRon: '1.00',
};
const profile = { id: 4, code: 'BCR-CSV', name: 'BCR', bankBic: null, statementFormat: 3, paymentFormat: 1, isSystem: false, isActive: true, accountCount: 1 };
const account = (id: number, code: string) => ({
  id,
  code,
  name: code,
  kind: 1,
  currencyCode: 'RON',
  isActive: true,
  bankFormatProfileId: null,
  importFolder: null,
});

const show = async (permission: string, section: string, path: string) => {
  showScreen(
    <WorkArea>
      <TreasurySettingsTab user={{ permissions: [permission] } as unknown as CurrentUser} />
    </WorkArea>,
    {
      reads: {
        '/api/finance/settings': settings,
        '/api/finance/bank-format-profiles': [profile],
        '/api/finance/bank-accounts': [account(1, 'BCR'), account(2, 'BRD')],
      },
      writes: { [path]: held },
    },
  );
  fireEvent.click(await screen.findByRole('tab', { name: section }));
};

describe('setările trezoreriei', () => {
  it('setările băncii: ecranul e blocat până la răspuns, iar dublul clic trimite o singură cerere', async () => {
    await show('Fin.Treasury.Configure', t('settings.bank'), '/api/finance/settings');
    fireEvent.change(await screen.findByLabelText(t('settings.bank.tolerance')), { target: { value: '4,5' } });
    const save = screen.getByRole('button', { name: t('common.save') });
    fireEvent.click(save);
    fireEvent.click(save);
    await answer();
    expect(writes).toEqual([{ call: 'PUT /api/finance/settings', body: { ...settings, cardFeeTolerancePercent: '4.5', writeOffMaxAmountRon: '1.00' } }]);
  });

  const url = '/api/finance/treasury-accounts/{id}/bank-format';

  it('profilul contului: folderul nu pleacă separat cu profilul dinainte', async () => {
    await show('Fin.BankFormat.Manage', t('cfg.bank.profiles'), url);
    fireEvent.change((await screen.findAllByLabelText(t('cfg.bank.profile')))[0] as HTMLElement, { target: { value: '4' } });
    await answer();
    expect(writes).toEqual([{ call: `PUT ${url}`, body: { bankFormatProfileId: 4, importFolder: null } }]);
  });

  it('folderul salvat la ieșirea din câmp: focusul ajunge la elementul spre care a plecat utilizatorul', async () => {
    await show('Fin.BankFormat.Manage', t('cfg.bank.profiles'), url);
    const [folder] = await screen.findAllByLabelText(t('cfg.bank.folder'));
    const next = screen.getAllByLabelText(t('cfg.bank.profile'))[1];
    if (!(folder instanceof HTMLInputElement) || next === undefined) throw new Error('Lipsesc câmpurile contului.');
    act(() => folder.focus());
    fireEvent.change(folder, { target: { value: '\\\\srv\\bcr' } });
    act(() => next.focus());
    // Browserul nu dă focusul unui element dintr-o zonă blocată; jsdom nu o face singur.
    act(() => next.blur());
    expect(document.body).toHaveFocus();
    await answer();
    expect(next).toHaveFocus();
    expect(writes).toEqual([{ call: `PUT ${url}`, body: { bankFormatProfileId: null, importFolder: '\\\\srv\\bcr' } }]);
  });
});
