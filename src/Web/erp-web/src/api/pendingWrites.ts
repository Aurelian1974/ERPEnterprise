const pending = new Set<Promise<void>>();
let failures = 0;

/** Urmareste o scriere trimisa la server pana ii e citit raspunsul; un ecran cu mai multe scrieri la rand o trimite pe urmatoarea abia atunci. */
export function trackWrite(request: Request, response: Promise<Response>): Promise<Response> {
  const done = response
    .then(async (r) => {
      if (!r.ok) {
        failures += 1;
      }
      await r.clone().arrayBuffer();
    })
    .catch(() => {
      // Previzualizarea abandonata de ecran nu e un esec.
      if (!request.signal.aborted) {
        failures += 1;
      }
    });
  pending.add(done);
  void done.then(() => pending.delete(done));
  return response;
}

/** O scriere e pe drum: raspunsul ei nu a fost inca citit. */
export const isWriting = (): boolean => pending.size > 0;

/**
 * Urmareste scrierile de acum inainte, cu tot cu cele aflate pe drum. Functia intoarsa le asteapta pe toate, si pe cele pornite intre timp, si
 * spune `false` daca vreuna nu a reusit: utilizatorul trebuie sa vada eroarea inainte ca pagina sa fie reincarcata.
 */
export function watchWrites(): () => Promise<boolean> {
  const before = failures;
  return async () => {
    while (pending.size > 0) {
      await Promise.all(pending);
      await new Promise((resolve) => setTimeout(resolve, 0));
    }
    return failures === before;
  };
}
