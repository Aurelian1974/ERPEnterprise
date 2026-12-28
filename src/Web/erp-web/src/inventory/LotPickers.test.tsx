import { screen, within } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { t } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { WarehouseSelect } from './LotPickers';

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);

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
