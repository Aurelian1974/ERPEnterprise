import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { useEffect, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { describe, expect, it, vi } from 'vitest';
import { changeReads, showScreen } from '../testing/formHarness';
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
/** Alegere într-un formular fără linii salvate, ca „OP nou”. */
function Unsaved() {
  const [value, setValue] = useState<string | null>(null);
  return <InvoiceSelect value={value} partnerId={5} role={2} label="Factura" onChange={setValue} />;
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

describe('factura aleasă care iese din lista recitită, fără linie salvată', () => {
  const itemsPath = '/api/finance/partners/{partnerId}/open-items';

  it('își păstrează numărul, nu „OI:10”; altă alegere îl schimbă', async () => {
    const other = { ...open, openItemId: 11, documentNo: 'FF-11', supplierDocNo: 'TR 78' };
    const { client } = showScreen(<Unsaved />, { reads: { [itemsPath]: [open, other] } });
    await screen.findByRole('option', { name: /^FF-10 · rest/ });
    const select = screen.getByRole('combobox');
    fireEvent.change(select, { target: { value: 'OI:10' } });

    changeReads({ [itemsPath]: [other] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getByRole('option', { name: 'FF-10' })).toHaveValue('OI:10'));
    expect(select).toHaveValue('OI:10');
    expect(screen.queryByRole('option', { name: /OI:/ })).toBeNull();

    // Aleasa noua, cu numarul furnizorului si cel intern; cea veche nu mai e nicaieri.
    fireEvent.change(select, { target: { value: 'OI:11' } });
    expect(screen.queryByRole('option', { name: 'FF-10' })).toBeNull();
    changeReads({ [itemsPath]: [] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(screen.getByRole('option', { name: 'TR 78 (FF-11)' })).toHaveValue('OI:11'));
  });
});
