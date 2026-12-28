import { ApiError } from '../api/problem';

/**
 * O scriere pe care serverul o poate opri cu o avertizare de confirmat: la codurile din `questions` se arata mesajul lui si intrebarea, iar la acord scrierea se
 * retrimite cu avertizarile confirmate pana atunci (`confirmed` = codurile lor). Fiecare cod se intreaba o singura data; orice alt refuz si o avertizare
 * respinsa raman erori ale scrierii.
 */
export async function confirmingWarnings<R>(questions: Readonly<Record<string, string>>, write: (confirmed: ReadonlySet<string>) => Promise<R>): Promise<R> {
  const confirmed = new Set<string>();
  for (;;) {
    try {
      return await write(confirmed);
    } catch (e) {
      const code = e instanceof ApiError ? e.code : undefined;
      const question = code === undefined || confirmed.has(code) ? undefined : questions[code];
      if (code === undefined || question === undefined || !window.confirm(`${(e as ApiError).message}\n\n${question}`)) {
        throw e;
      }
      confirmed.add(code);
    }
  }
}
