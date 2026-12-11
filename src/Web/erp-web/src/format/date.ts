// Formatul romanesc (UI-04): date zz.ll.aaaa, fusul orar Europe/Bucharest, indiferent de setarile calculatorului.
export const timeZone = 'Europe/Bucharest';

const longDate = new Intl.DateTimeFormat('ro-RO', { timeZone, weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
const shortDate = new Intl.DateTimeFormat('ro-RO', { timeZone, day: '2-digit', month: '2-digit', year: 'numeric' });

/** „Duminică, 15 noiembrie 2026”. */
export function formatLongDate(value: Date): string {
  const text = longDate.format(value);
  return text.charAt(0).toLocaleUpperCase('ro-RO') + text.slice(1);
}

/** Data de azi in fusul Europe/Bucharest, AAAA-LL-ZZ (toISOString da ziua UTC, cu o zi in urma intre 00:00 si 02:00/03:00). */
export function todayIso(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone }).format(now);
}

/** „15.11.2026”. */
export function formatDate(value: Date): string {
  return shortDate.format(value);
}

/** Momentul UTC din server afișat zz.ll.aaaa, oo:mm în Europe/Bucharest. */
export function formatDateTime(iso: string): string {
  return new Date(iso).toLocaleString('ro-RO', { timeZone, day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}
