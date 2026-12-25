// Navigarea in afara aplicatiei React (paginile Razor /account/*) si reincarcarea ei, izolate pentru teste.
export const browser = {
  currentPath(): string {
    return `${window.location.pathname}${window.location.search}`;
  },
  navigate(url: string): void {
    window.location.assign(url);
  },
  /**
   * Reincarca aplicatia la alta adresa, in locul paginii de acum. Intrarile mai vechi din istoric raman ale paginii parasite: daca browserul o
   * readuce din memorie la „Inapoi”, ea se reincarca.
   */
  replace(url: string): void {
    window.addEventListener('pageshow', () => browser.reload(), { once: true });
    window.location.replace(url);
  },
  reload(): void {
    window.location.reload();
  },
};
