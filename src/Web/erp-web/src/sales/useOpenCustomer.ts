import { useState } from 'react';
import { useGuardedSelection } from '../components/useGuardedSelection';

/** Cât trebuie dintr-un rând al listei ca să i se deschidă fișa. */
interface CustomerRow {
  readonly partnerId: number;
  readonly partnerName: string;
}
export interface OpenCustomer {
  readonly id: number;
  readonly name: string;
}

/**
 * Clientul a cărui fișă e deschisă în ecranele de vânzări cu listă și căutare (Clienți, Catalog clienți), cu regulile din
 * `useGuardedSelection`: primul din lista arătată (`rows`) până la prima alegere sau modificare. Clientul căutat și cel ieșit din listă nu au
 * rând, deci numele se ține minte; `customers` e lista nefiltrată în ecran.
 */
export function useOpenCustomer<R extends CustomerRow>(customers: readonly R[] | undefined, rows: readonly R[]) {
  const { selected, current: id, select, reset } = useGuardedSelection<number>(rows.map((c) => c.partnerId));
  const row = customers?.find((c) => c.partnerId === id);
  const [known, setKnown] = useState<OpenCustomer | undefined>();
  if (row !== undefined && (known?.id !== row.partnerId || known.name !== row.partnerName)) {
    setKnown({ id: row.partnerId, name: row.partnerName });
  }
  // La „Rămân” câmpul de căutare se recreează cu această cheie, ca să nu arate un client care nu s-a deschis.
  const [pickerKey, setPickerKey] = useState(0);
  const pick = (next: OpenCustomer, opened?: () => void) => {
    void select(next.id, () => {
      setKnown(next);
      opened?.();
    }).then((accepted) => {
      if (!accepted) setPickerKey((k) => k + 1);
    });
  };
  /** La schimbarea filtrului: clientul deschis implicit urmează lista, dar numai fără modificări nesalvate (UI-18); cel ales rămâne. */
  const followFilter = () => {
    if (selected === undefined) reset();
  };
  const name = row?.partnerName ?? (known?.id === id ? known?.name : undefined) ?? '';
  return { current: id === undefined ? undefined : { id, name }, row, pick, followFilter, pickerKey };
}
