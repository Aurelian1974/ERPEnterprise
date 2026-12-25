// Firma curenta (selectorul din antet, 02.01 sectiunea 11): memorata in browser si trimisa in antetul X-Company-Id.
// Serverul o accepta doar daca utilizatorul are un rol pe ea; altfel alege el firma (raspunsul /api/core/me).
const storageKey = 'erp.companyId';

function read(): number | undefined {
  const value = Number(localStorage.getItem(storageKey));
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

let current = read();

function remember(companyId: number | undefined): void {
  if (companyId === undefined) {
    localStorage.removeItem(storageKey);
  } else {
    localStorage.setItem(storageKey, String(companyId));
  }
}

/**
 * O pagina incarcata lucreaza de la inceput pana la sfarsit cu o singura firma: alta se memoreaza cu rememberForReload si intra in vigoare
 * la reincarcarea aplicatiei. Asa nicio cerere, niciun raspuns si nicio data din memorie nu trec de la o firma la alta (UI-20).
 */
export const companyStore = {
  get(this: void): number | undefined {
    return current;
  },
  set(companyId: number | undefined): void {
    // Aceeasi firma nu se scrie din nou: un raspuns /me intarziat ar acoperi firma tocmai aleasa pentru reincarcare.
    if (companyId === current) {
      return;
    }
    current = companyId;
    remember(companyId);
  },
  /** Firma de la urmatoarea incarcare (nimic = o alege serverul); pagina deschisa ramane pe a ei. */
  rememberForReload(companyId: number | undefined): void {
    remember(companyId);
  },
};
