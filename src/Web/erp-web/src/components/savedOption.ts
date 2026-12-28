export interface SavedOption {
  readonly id: number;
  readonly label: string;
}

/** Alegerea salvata pe inregistrare, cu numele intors de server odata cu ea; `null` daca nu s-a ales nimic. */
export function savedOption(id: number | null | undefined, label: string | null | undefined): SavedOption | null {
  return id == null ? null : { id, label: label ?? String(id) };
}

/**
 * Optiunile unei liste, cu alegerea salvata adaugata cand lista nu o are: a fost dezactivata intre timp, utilizatorul nu are drept pe ea sau
 * lista nu s-a citit inca. Fisa arata ce e salvat, nu un camp gol, iar salvarea nu pierde alegerea.
 */
export function withSaved(options: readonly SavedOption[], saved: SavedOption | null): readonly SavedOption[] {
  return saved === null || options.some((o) => o.id === saved.id) ? options : [...options, saved];
}
