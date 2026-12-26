import { useCallback, useState } from 'react';

export interface DocumentVersion {
  /** Versiunea trimisă de următoarea acțiune: ultima citită sau cea întoarsă de propria salvare. */
  readonly version: string;
  /** Scrierea care schimbă documentul: versiunea întoarsă de ea se reține pe loc, înaintea recitirii. */
  readonly tracked: <T extends { readonly rowVersion: string }>(work: () => Promise<T>) => () => Promise<T>;
}

/**
 * Versiunea documentului dintr-o fișă care rămâne pe ecran după propriile salvări (UI-18). Fișa are în `key` numai id-ul: versiunea
 * pusă în `key` ar demonta-o la recitire, cu tot ce s-a scris în ea după salvare. Dacă recitirea eșuează, acțiunea următoare pleacă cu
 * versiunea întoarsă de salvare, deci serverul nu refuză propria modificare ca fiind a altcuiva; o versiune citită ulterior o înlocuiește.
 *
 * Se reține și versiunea întoarsă de acțiunile cărora serverul nu le cere una (trimitere pe email, expediere, desfacerea plății): după ele
 * urmează numai alte acțiuni, a căror stare o verifică serverul, nu valori care să acopere ce a scris altcineva.
 *
 * Formularul completat din datele documentului (transportul avizului) pleacă de la versiunea citită, nu de la aceasta: cu datele dinaintea
 * salvării și versiunea de după ea, ar suprascrie propria salvare.
 */
export function useDocumentVersion(read: string): DocumentVersion {
  const [state, setState] = useState({ read, current: read });
  if (read !== state.read) {
    // Ajustare la randare (UI-19): versiunea recitită intră în aceeași desenare cu datele ei.
    setState({ read, current: read });
  }
  const tracked = useCallback<DocumentVersion['tracked']>(
    (work) => async () => {
      const saved = await work();
      setState((s) => ({ ...s, current: saved.rowVersion }));
      return saved;
    },
    [],
  );
  return { version: state.current, tracked };
}
