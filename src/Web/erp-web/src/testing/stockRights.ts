import type { StockRight } from '../inventory/stockRights';
import { expectGated } from './formHarness';

/** Toate drepturile Stocurilor: testele care nu verifica drepturile lucreaza cu ele. `Record` cere si dreptul adaugat mai tarziu. */
const rights: Readonly<Record<StockRight, true>> = {
  'Consumption.Edit': true,
  'Consumption.Validate': true,
  'Cost.Recalculate': true,
  'Count.Approve': true,
  'Count.Enter': true,
  'Count.Finalize': true,
  'Count.Manage': true,
  'Count.Norms': true,
  'Count.Settle': true,
  'Custody.Edit': true,
  'Custody.Validate': true,
  'ItemSettings.Manage': true,
  'LandedCost.Edit': true,
  'LandedCost.Validate': true,
  'LoadUnload.Edit': true,
  'LoadUnload.Validate': true,
  'Lot.Block': true,
  'Lot.Edit': true,
  'Lot.Release': true,
  'LotChange.Edit': true,
  'LotChange.Validate': true,
  'ProductionNote.Edit': true,
  'ProductionNote.Validate': true,
  'Recall.Close': true,
  'Recall.Edit': true,
  'Recall.Validate': true,
  'Reservation.AllocateManual': true,
  'Reservation.Extend': true,
  'Reservation.Manual': true,
  'Reservation.Override': true,
  'Reservation.Priority': true,
  'RetailDischarge.Validate': true,
  'RetailPrice.Edit': true,
  'RetailPrice.Validate': true,
  'Settings.SerialIdentifiers': true,
  'Transfer.Edit': true,
  'Transfer.Validate': true,
  'ValuationMethod.Change': true,
};

export const stockPermissions: readonly string[] = Object.keys(rights).map((right) => `Inv.${right}`);

/** `expectGated` pe drepturile Stocurilor. */
export const expectStockGates = (open: () => Promise<unknown>, gates: Readonly<Record<string, StockRight>>) =>
  expectGated(open, Object.fromEntries(Object.entries(gates).map(([name, right]) => [name, `Inv.${right}`])));
