import type { Option } from '../components/Field';

interface Dimension {
  readonly id: number;
  readonly dimensionType: string;
  readonly code: string;
  readonly name: string;
}

/**
 * Centrele de cost sau proiectele unei liste. Valorile deja salvate pe document, dar inactive între timp, vin cu numele lor (`saved`), ca linia să nu
 * pară necompletată.
 */
export function dimensionOptions(
  dimensions: readonly Dimension[],
  type: 'COST_CENTER' | 'PROJECT',
  saved: readonly { id: number | null | undefined; name: string | null | undefined }[] = [],
): Option[] {
  const options = dimensions.filter((d) => d.dimensionType === type).map((d) => ({ value: String(d.id), text: `${d.code} · ${d.name}` }));
  for (const { id, name } of saved) {
    if (id != null && !options.some((o) => o.value === String(id))) options.push({ value: String(id), text: name ?? String(id) });
  }
  return options;
}
