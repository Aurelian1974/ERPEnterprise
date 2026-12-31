import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useDebounced } from './useDebounced';

/**
 * O estimare calculată de server pentru valorile din formular, înainte de salvare (UI-05, R10). Cererea pleacă după o scurtă pauză de la ultima
 * tastă; cât așteaptă răspunsul rămâne pe ecran valoarea de dinainte (UI-12). `body` null = formular incomplet, fără estimare
 * (undefined); cererea eșuată dă null, ca o valoare veche să nu rămână lângă datele noi. Valorile încă neterminate pot fi refuzate: motivul îl
 * spune salvarea, nu cadrul aplicației (`meta.estimate`, `ReloadError`).
 */
export function usePreview<B, R>(key: readonly unknown[], body: B | null, load: (body: B, signal: AbortSignal) => Promise<R>): R | null | undefined {
  const text = useDebounced(JSON.stringify(body));
  const preview = useQuery({
    queryKey: [...key, text],
    enabled: body !== null && text !== 'null',
    queryFn: ({ signal }) => load(JSON.parse(text) as B, signal),
    placeholderData: keepPreviousData,
    staleTime: 60_000,
    meta: { estimate: true },
  });
  if (body === null) return undefined;
  return preview.isError ? null : preview.data;
}
