import { fireEvent, screen } from '@testing-library/react';
import { useEffect } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { describe, expect, it, vi } from 'vitest';
import { showScreen } from '../testing/formHarness';
import { InvoicePicker, InvoiceSelect } from './InvoicePicker';

// Referința unei facturi stinse (R245): lista are numai facturile deschise, dar utilizatorul trebuie să vadă numărul, nu „OI:9”. Numărul vine de la server,
// odată cu linia salvată.

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);

const open = {
  openItemId: 10,
  role: 2,
  kind: 1,
  documentNo: 'FF-10',
  supplierDocNo: null,
  documentDate: '2026-12-01',
  dueDate: '2026-12-20',
  nextDueDate: '2026-12-20',
  currencyCode: 'RON',
  amount: '-100.00',
  openAmount: '-100.00',
  isDisputed: false,
  rowVersion: 'A',
};
const saved = [
  { settlementRef: 'OI:9', invoiceText: 'TR 77' },
  { settlementRef: 'OI:9,OI:8', invoiceText: 'TR 77, FF-8' },
  { settlementRef: 'OI:10', invoiceText: 'FF-10' },
  { settlementRef: 'PF 12, PF 13', invoiceText: 'PF 12, PF 13' },
  { settlementRef: null, invoiceText: null },
];
const asked: boolean[] = [];
const changed = vi.fn();
/** Același câmp într-un formular, ca în documentul de casă și în ordinul de plată. */
function InForm({ value }: { readonly value: string }) {
  const form = useForm({ defaultValues: { ref: value } });
  const ref = useWatch({ control: form.control, name: 'ref' });
  useEffect(() => {
    changed(ref);
  }, [ref]);
  return <InvoicePicker control={form.control} name="ref" partnerId={5} role={2} label="Factura" saved={saved} />;
}
const controls = [
  ['simplu', (value: string) => <InvoiceSelect value={value} partnerId={5} role={2} label="Factura" saved={saved} onChange={changed} />],
  ['din formular', (value: string) => <InForm value={value} />],
] as const;
const show = (control: (typeof controls)[number][1], value: string) => {
  asked.length = 0;
  changed.mockClear();
  showScreen(control(value), {
    reads: {
      '/api/finance/partners/{partnerId}/open-items': (init: { params: { query: { onlyOpen: boolean } } }) => {
        asked.push(init.params.query.onlyOpen);
        return [open];
      },
    },
  });
};

describe.each(controls)('referința facturii din lista de alegere, câmpul %s', (_kind, control) => {
  it.each([
    ['o factură stinsă își arată numărul', 'OI:9', 'TR 77'],
    ['mai multe facturi stinse, fiecare cu numărul ei', 'OI:9,OI:8', 'TR 77, FF-8'],
    ['textul liber rămâne cum e scris', 'PF 12, PF 13', 'PF 12, PF 13'],
    ['o referință care nu e pe nicio linie salvată rămâne cum e', 'OI:99', 'OI:99'],
    ['factura deschisă se arată din listă, cu restul ei', 'OI:10', /^FF-10 · rest/],
  ])('%s, fără să se mai citească toate partidele', async (_name, value, text) => {
    show(control, value);
    await screen.findByRole('option', { name: /^FF-10 · rest/ });
    expect(screen.getByRole('option', { name: text })).toHaveValue(value);
    expect(screen.getByRole('combobox')).toHaveValue(value);
    expect(asked).toEqual([true]);
  });

  it('alegerea altei facturi trimite referința ei', async () => {
    show(control, 'OI:9');
    await screen.findByRole('option', { name: /^FF-10 · rest/ });
    fireEvent.change(screen.getByRole('combobox'), { target: { value: 'OI:10' } });
    expect(changed).toHaveBeenLastCalledWith('OI:10');
  });
});
