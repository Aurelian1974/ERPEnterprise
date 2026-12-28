import { useOutletContext } from 'react-router';
import type { CurrentUser } from '../api/session';

/** Drepturile Stocurilor cerute de comenzile serverului (`InventoryPermissions`), fara prefixul „Inv.”. */
export type StockRight =
  | 'Consumption.Edit'
  | 'Consumption.Validate'
  | 'Cost.Recalculate'
  | 'Count.Approve'
  | 'Count.Enter'
  | 'Count.Finalize'
  | 'Count.Manage'
  | 'Count.Norms'
  | 'Count.Settle'
  | 'Custody.Edit'
  | 'Custody.Validate'
  | 'ItemSettings.Manage'
  | 'LandedCost.Edit'
  | 'LandedCost.Validate'
  | 'LoadUnload.Edit'
  | 'LoadUnload.Validate'
  | 'Lot.Block'
  | 'Lot.Edit'
  | 'Lot.Release'
  | 'LotChange.Edit'
  | 'LotChange.Validate'
  | 'ProductionNote.Edit'
  | 'ProductionNote.Validate'
  | 'Recall.Close'
  | 'Recall.Edit'
  | 'Recall.Validate'
  | 'Reservation.AllocateManual'
  | 'Reservation.Extend'
  | 'Reservation.Manual'
  | 'Reservation.Override'
  | 'Reservation.Priority'
  | 'RetailDischarge.Validate'
  | 'RetailPrice.Edit'
  | 'RetailPrice.Validate'
  | 'Settings.SerialIdentifiers'
  | 'Transfer.Edit'
  | 'Transfer.Validate'
  | 'ValuationMethod.Change';

/**
 * Actiunile pe care utilizatorul le poate face in ecranele Stocurilor (`UI-07`); serverul verifica oricum, si pe gestiune. Editarea si
 * validarea unui document se acorda separat: fara editare fisa e numai de citit, iar „Valideaza” pleaca de la ciorna salvata.
 */
export function useStockRights(): (right: StockRight) => boolean {
  const { permissions } = useOutletContext<CurrentUser>();
  return (right) => permissions.includes(`Inv.${right}`);
}
