import { fireEvent, screen } from '@testing-library/react';
import type { ReactElement } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { t, type TextKey } from '../i18n';
import { showScreen } from '../testing/formHarness';
import { stockPermissions } from '../testing/stockRights';
import { AvailabilityPage } from './AvailabilityPage';
import { CountReportsPage } from './CountReportsPage';
import { InventoryCountsPage } from './InventoryCountsPage';
import { LotsPage } from './LotsPage';
import { SerialsPage } from './SerialsPage';
import { StockBelowMinPage, StockRotationPage } from './StockAnalysisPages';
import { StockAtDatePage, StockIntervalPage } from './StockBalancePages';

// O listă care nu s-a putut citi arată eroarea, nu și „nu există nimic”: utilizatorul ar crede că stocul e gol (R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('./LotPickers', async (original) => ({
  ...(await original<object>()),
  VariantPicker: ({ onChange }: { readonly onChange: (v: { id: number; label: string }) => void }) => (
    <button onClick={() => onChange({ id: 5, label: 'Articolul 5' })}>alege articolul</button>
  ),
}));

const down = () => {
  throw new Error('Fără rețea');
};

describe('lista necitită', () => {
  it.each<[string, () => ReactElement, string, TextKey, string?]>([
    ['disponibilul', () => <AvailabilityPage />, '/api/inventory/availability', 'inv.avail.empty', 'alege articolul'],
    ['acuratețea inventarelor', () => <CountReportsPage />, '/api/inventory/reports/stock-accuracy', 'inv.rep.noCounts'],
    ['inventarele', () => <InventoryCountsPage />, '/api/inventory/counts', 'inv.count.empty'],
    ['loturile', () => <LotsPage />, '/api/inventory/lots', 'inv.lot.empty'],
    ['seriile', () => <SerialsPage />, '/api/inventory/serials', 'inv.serial.empty'],
    ['stocul sub minim', () => <StockBelowMinPage />, '/api/inventory/reports/stock-below-min', 'inv.sr.belowMinNone'],
    ['rotația', () => <StockRotationPage />, '/api/inventory/reports/stock-rotation', 'inv.sr.empty'],
    ['stocul la dată', () => <StockAtDatePage />, '/api/inventory/reports/stock-at-date', 'inv.sr.empty'],
    ['stocul pe interval', () => <StockIntervalPage />, '/api/inventory/reports/stock-interval', 'inv.sr.empty'],
  ])('%s: eroarea, fără textul de listă goală; citită goală, textul', async (_name, ui, path, empty, first) => {
    const show = (reads: Readonly<Record<string, unknown>>) => {
      const view = showScreen(ui(), { permissions: stockPermissions, reads });
      if (first !== undefined) {
        fireEvent.click(screen.getByRole('button', { name: first }));
      }
      return view;
    };
    const failed = show({ [path]: down });
    expect(await screen.findByText('Fără rețea', { exact: false })).toBeInTheDocument();
    expect(screen.queryByText(t(empty))).toBeNull();
    failed.unmount();
    show({});
    expect(await screen.findByText(t(empty))).toBeInTheDocument();
  });
});
