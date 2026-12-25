// @vitest-environment node
import { describe, expect, it } from 'vitest';
import { trackWrite, watchWrites } from './pendingWrites';

/** O scriere pe drum, cu răspunsul dat de test. */
function write(signal?: AbortSignal) {
  let answer: (status: number) => void = () => undefined;
  let fail: () => void = () => undefined;
  const response = new Promise<Response>((resolve, reject) => {
    answer = (status) => resolve(new Response(null, { status }));
    fail = () => reject(new TypeError('fără rețea'));
  });
  trackWrite(new Request('https://erp/api/x', { method: 'POST', ...(signal === undefined ? {} : { signal }) }), response).catch(() => undefined);
  return { answer, fail };
}

describe('scrierile aflate pe drum', () => {
  it('fără niciuna, nu așteaptă', async () => {
    await expect(watchWrites()()).resolves.toBe(true);
  });

  it('așteaptă răspunsul fiecăreia, și al celei trimise imediat după prima', async () => {
    const first = write();
    let settled: boolean | undefined;
    const done = watchWrites()().then((saved) => (settled = saved));
    await new Promise((resolve) => setTimeout(resolve, 5));
    expect(settled).toBeUndefined();

    first.answer(200);
    const second = write();
    await new Promise((resolve) => setTimeout(resolve, 5));
    expect(settled).toBeUndefined();

    second.answer(200);
    await done;
    expect(settled).toBe(true);
  });

  it.each([
    ['refuzată de server', (w: ReturnType<typeof write>) => w.answer(400)],
    ['fără răspuns', (w: ReturnType<typeof write>) => w.fail()],
  ])('o scriere %s se spune, o singură dată', async (_, end) => {
    const failed = write();
    const done = watchWrites()();
    end(failed);
    await expect(done).resolves.toBe(false);
    await expect(watchWrites()()).resolves.toBe(true);
  });

  it('vede și o scriere începută și refuzată după ce a pornit urmărirea', async () => {
    const saved = watchWrites();
    const later = write();
    later.answer(409);
    await expect(saved()).resolves.toBe(false);
  });

  it('așteaptă și corpul răspunsului: scrierea următoare pornește abia după citirea lui', async () => {
    let finish: () => void = () => undefined;
    const body = new ReadableStream<Uint8Array>({
      start: (controller) => {
        finish = () => {
          controller.enqueue(new TextEncoder().encode('{}'));
          controller.close();
        };
      },
    });
    const first = trackWrite(new Request('https://erp/api/x', { method: 'POST' }), Promise.resolve(new Response(body, { status: 200 })));
    let second: ReturnType<typeof write> | undefined;
    void first.then((r) => r.json()).then(() => (second = write()));

    let settled = false;
    const done = watchWrites()().then(() => (settled = true));
    await new Promise((resolve) => setTimeout(resolve, 5));
    expect(settled).toBe(false);
    finish();
    await new Promise((resolve) => setTimeout(resolve, 10));
    expect(second).toBeDefined();
    expect(settled).toBe(false);
    second?.answer(200);
    await done;
  });

  it('o previzualizare abandonată de ecran nu e un eșec', async () => {
    const screen = new AbortController();
    const preview = write(screen.signal);
    const done = watchWrites()();
    screen.abort();
    preview.fail();
    await expect(done).resolves.toBe(true);
  });
});
