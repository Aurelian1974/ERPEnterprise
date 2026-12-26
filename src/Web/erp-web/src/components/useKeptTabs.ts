import { useState } from 'react';

/**
 * Taburile cu formulare ale unei fișe (UI-18): după prima deschidere rămân în pagină, ascunse, ca trecerea la alt tab să nu piardă ce
 * s-a scris în ele. `kept` are numai taburile cu formulare; celelalte se desenează cât sunt deschise. Funcția întoarsă spune dacă un
 * tab se desenează, iar panoul lui își pune singur `hidden`.
 */
export function useKeptTabs<K extends string>(current: K, kept: readonly K[]): (tab: K) => boolean {
  const [opened, setOpened] = useState<readonly K[]>([current]);
  if (!opened.includes(current)) {
    // Ajustare la randare (UI-19): tabul se desenează odată cu alegerea lui.
    setOpened([...opened, current]);
  }
  return (tab) => tab === current || (kept.includes(tab) && opened.includes(tab));
}
