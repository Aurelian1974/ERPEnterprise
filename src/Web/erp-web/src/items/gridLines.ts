/** O linie adusă din grila de variante, cu numele câmpurilor din documente; cantitatea e textul scris, în UM de bază al articolului. */
export interface GridLine {
  readonly itemVariantId: number;
  readonly itemId: number;
  readonly variantLabel: string;
  readonly uomId: number;
  readonly qty: string;
}

/** Liniile documentului după adăugarea din grilă: rândurile goale, neatinse (`empty`), le fac loc celor noi. */
export function withGridLines<T extends { readonly key: number }>(lines: readonly T[], added: readonly T[], empty: T): T[] {
  const text = (line: T) => JSON.stringify({ ...line, key: 0 });
  const untouched = text(empty);
  return [...lines.filter((line) => text(line) !== untouched), ...added];
}
