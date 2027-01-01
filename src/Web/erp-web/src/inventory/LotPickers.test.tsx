import { screen, waitFor, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { VariantPicker, WarehouseSelect, type VariantKind } from './LotPickers';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
// Lista Syncfusion nu se desenează în jsdom: rândurile ei se arată direct.
vi.mock('@syncfusion/ej2-react-dropdowns', () => ({
  DropDownListComponent: ({ dataSource }: { readonly dataSource: readonly { readonly text: string; readonly value: string }[] }) => (
    <ul>
      {dataSource.map((x) => (
        <li key={x.value}>{x.text}</li>
      ))}
    </ul>
  ),
}));

const warehouses = [
  { id: 1, code: 'MAG', name: 'Magazin', isActive: true },
  { id: 7, code: 'VECHE', name: 'Gestiune veche', isActive: false },
  { id: 8, code: 'ALTA', name: 'Altă gestiune veche', isActive: false },
];

it('lista are gestiunile active și pe cea aleasă, chiar dezactivată', async () => {
  showScreen(<WarehouseSelect value={7} onChange={() => undefined} allowAll={false} />, { reads: { '/api/inventory/warehouses': { warehouses } } });
  const select = screen.getByLabelText(t('inv.col.warehouse'));
  await within(select).findByRole('option', { name: 'MAG · Magazin' });
  expect(select).toHaveDisplayValue('VECHE · Gestiune veche');
  expect(within(select).queryByRole('option', { name: /^ALTA/ })).toBeNull();
});

// R315: pe ciorna de factură care face recepția, gestiunea se schimbă, dar nu se scoate.
it('gestiunea care nu se poate scoate nu are opțiunea goală; cea fără drept rămâne cu ce știe ecranul', async () => {
  showScreen(<WarehouseSelect value={12} saved={{ id: 12, label: '#12' }} onChange={() => undefined} allowAll={false} canClear={false} />, {
    reads: { '/api/inventory/warehouses': { warehouses } },
  });
  const select = screen.getByLabelText(t('inv.col.warehouse'));
  await within(select).findByRole('option', { name: 'MAG · Magazin' });
  expect(select).toHaveDisplayValue('#12');
  expect(within(select).queryByRole('option', { name: t('inv.lot.chooseWarehouse') })).toBeNull();
});

// R313: eticheta vizibilă a câmpului e și numele citit de cititorul de ecran.
it('gestiunea cu etichetă proprie se citește cu ea, nu „Gestiune”', () => {
  const label = t('purch.inbox.receive');
  showScreen(
    <label>
      {label}
      <WarehouseSelect value={undefined} onChange={() => undefined} label={label} />
    </label>,
    { reads: { '/api/inventory/warehouses': { warehouses } } },
  );
  expect(screen.getByRole('combobox', { name: label })).toBeInTheDocument();
});

const variant = (id: number, code: string, name: string, isStockable: boolean) => ({ id, code, name, itemId: id * 10, baseUomCode: 'buc', isStockable });
const pen = variant(1, 'PIX', 'Pix', true);
const paper = variant(2, 'RECH', 'Rechizite', false);

// R312: pe documentele de stoc numai articolele stocabile; la potrivirea e-Facturii și în catalog, și cele de cheltuială.
it.each<[VariantKind, readonly string[]]>([
  ['stock', ['PIX · Pix']],
  ['all', ['PIX · Pix', 'RECH · Rechizite']],
  ['expense', ['RECH · Rechizite']],
])('selectorul de articole „%s” arată articolele lui', async (kind, shown) => {
  showScreen(<VariantPicker value={undefined} onChange={() => undefined} kind={kind} />, {
    reads: {
      '/api/inventory/variants': [pen],
      '/api/core/variants': (init: { params: { query: { IsStockable?: boolean } } }) =>
        [pen, paper].filter((v) => init.params.query.IsStockable === undefined || v.isStockable === init.params.query.IsStockable),
    },
  });
  await waitFor(() => expect(screen.queryAllByRole('listitem').map((x) => x.textContent)).toEqual(shown));
});
