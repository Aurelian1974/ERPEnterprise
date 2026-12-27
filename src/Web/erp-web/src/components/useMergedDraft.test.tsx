import { act, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { unsavedChanges } from './UnsavedChanges';
import { useMergedDraft } from './useMergedDraft';

afterEach(() => unsavedChanges.clear());

interface Server {
  readonly name: string;
  readonly days: number;
}
interface Shown {
  readonly server: Server;
  readonly version: string | null;
  readonly editable?: boolean;
}
const show = (server: Server, version: string | null = 'A') => {
  const initialProps: Shown = { server, version };
  return renderHook((p: Shown) => useMergedDraft(p.server, p.version, undefined, p.editable), { initialProps });
};

describe('schița care rămâne pe ecran la reîncărcare (UI-18)', () => {
  it('câmpurile neatinse iau valorile recitite, cele scrise rămân, cu versiunea nouă', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris' }));
    expect(unsavedChanges.any()).toBe(true);
    rerender({ server: { name: 'Unu', days: 5 }, version: 'B' });
    expect(result.current).toMatchObject({ draft: { name: 'Scris', days: 5 }, version: 'B', isDirty: true });
    act(() => result.current.set({ name: 'Unu' }));
    expect(unsavedChanges.any()).toBe(false);
  });

  it('câmpul scris, schimbat și de altcineva, păstrează versiunea veche și la recitirile următoare', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Altul', days: 1 }, version: 'B' });
    rerender({ server: { name: 'Altul', days: 2 }, version: 'C' });
    expect(result.current).toMatchObject({ draft: { name: 'Scris', days: 2 }, version: 'A' });
  });

  it('o acțiune proprie schimbă numai versiunea: schița scrisă după ea rămâne o modificare', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.acted('B'));
    expect(result.current).toMatchObject({ version: 'B', isDirty: false });
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Unu', days: 1 }, version: 'B' });
    expect(result.current).toMatchObject({ draft: { name: 'Scris', days: 1 }, version: 'B', isDirty: true });
  });

  it('fără versiune pe server: câmpul schimbat și de altcineva se anunță, până e adus la valoarea lui', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 }, null);
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Unu', days: 5 }, version: null });
    expect(result.current).toMatchObject({ draft: { name: 'Scris', days: 5 }, isChanged: false });
    rerender({ server: { name: 'Altul', days: 5 }, version: null });
    expect(result.current).toMatchObject({ draft: { name: 'Scris', days: 5 }, isChanged: true });
    act(() => result.current.set({ name: 'Altul' }));
    expect(result.current.isChanged).toBe(false);
  });

  it('fără versiune pe server: aceleași valori scrise altfel sau în altă ordine nu sunt ale altcuiva', () => {
    const rows = (...prices: readonly string[]) => ({ rows: prices.map((price, i) => ({ id: i, price, users: i === 0 ? [2, 1] : [] })) });
    const { result, rerender } = renderHook(({ server }: { readonly server: object }) => useMergedDraft<object>(server), {
      initialProps: { server: rows('1') },
    });
    act(() => result.current.set(rows('250', '7.5')));
    act(() => result.current.saved(result.current.draft));
    act(() => result.current.set(rows('300', '7.5')));
    const reread = [...rows('250.0000', '7.50').rows].reverse().map((r) => ({ ...r, users: [...r.users].reverse(), note: undefined }));
    rerender({ server: { rows: reread } });
    expect(result.current.isChanged).toBe(false);
    rerender({ server: rows('250.0000', '7.51') });
    expect(result.current.isChanged).toBe(true);
  });

  it.each([
    ['1.500,50', '1500.5000'],
    ['1 500', '1500.0000'],
    ['1,5', '1.500'],
  ])('fără versiune pe server: „%s” scris de mână și „%s” de pe server sunt aceeași valoare', (typed, stored) => {
    const { result, rerender } = show({ name: '7', days: 1 }, null);
    act(() => result.current.set({ name: typed }));
    act(() => result.current.saved(result.current.draft));
    act(() => result.current.set({ name: '9' }));
    rerender({ server: { name: stored, days: 1 }, version: null });
    expect(result.current).toMatchObject({ draft: { name: '9' }, isChanged: false });
  });

  it.each([
    ['recitirea de după salvare e identică', true],
    ['recitirea de după salvare eșuează', false],
  ])('fără versiune pe server: %s, iar ce schimbă apoi un coleg nu trece drept propriu', (_, isReread) => {
    const { result, rerender } = show({ name: '100.00', days: 1 }, null);
    act(() => result.current.set({ name: '100' }));
    act(() => result.current.saved(result.current.draft));
    if (isReread) rerender({ server: { name: '100.00', days: 1 }, version: null });
    act(() => result.current.set({ name: '150' }));
    expect(result.current.isChanged).toBe(false);
    rerender({ server: { name: '120.00', days: 1 }, version: null });
    expect(result.current).toMatchObject({ draft: { name: '150' }, isChanged: true });
  });

  it.each([
    ['ce se scrie după ea se oprește', '150', { draft: { name: '150' }, isChanged: true }],
    ['formularul neatins o arată', undefined, { draft: { name: '100' }, isDirty: false, isChanged: false }],
  ])('fără versiune pe server: după o recitire eșuată, colegul pune la loc valoarea dinainte; %s', (_, written, expected) => {
    const server = { name: '100', days: 1 };
    const { result, rerender } = renderHook(({ readAt }: { readonly readAt: number }) => useMergedDraft(server, null, undefined, true, readAt), {
      initialProps: { readAt: 1 },
    });
    act(() => result.current.set({ name: '250' }));
    act(() => result.current.saved(result.current.draft));
    if (written !== undefined) act(() => result.current.set({ name: written }));
    // Aceeași citire, desenată din nou: valoarea salvată rămâne pe ecran.
    rerender({ readAt: 1 });
    expect(result.current).toMatchObject({ draft: { name: written ?? '250' }, isChanged: false });
    rerender({ readAt: 2 });
    expect(result.current).toMatchObject(expected);
  });

  it('fără versiune pe server: valoarea curățată de propria salvare nu e a altcuiva, dar cea de după ea este', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 }, null);
    act(() => result.current.set({ name: ' Doi ' }));
    act(() => result.current.saved({ name: ' Doi ', days: 1 }));
    expect(result.current.base).toEqual({ name: ' Doi ', days: 1 });
    act(() => result.current.set({ name: 'Trei' }));
    rerender({ server: { name: 'Doi', days: 1 }, version: null });
    expect(result.current).toMatchObject({ draft: { name: 'Trei', days: 1 }, isChanged: false });
    rerender({ server: { name: 'Altul', days: 1 }, version: null });
    expect(result.current.isChanged).toBe(true);
  });

  it('aceeași valoare pusă și de altcineva nu e un conflict', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Altul' }));
    rerender({ server: { name: 'Altul', days: 1 }, version: 'B' });
    expect(result.current).toMatchObject({ version: 'B', isDirty: false });
  });

  it.each([['valoarea colegului'], ['altă valoare, după ea']])('câmpul în conflict adus la %s nu mai ține versiunea veche', (end) => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Altul', days: 1 }, version: 'B' });
    expect(result.current.version).toBe('A');
    act(() => result.current.set({ name: 'Altul' }));
    if (end !== 'valoarea colegului') act(() => result.current.set({ name: 'Al meu' }));
    act(() => result.current.set({ days: 7 }));
    expect(result.current).toMatchObject({ version: 'B', isDirty: true });
  });

  it('un conflict rezolvat nu îl ascunde pe celălalt', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris', days: 7 }));
    rerender({ server: { name: 'Altul', days: 5 }, version: 'B' });
    act(() => result.current.set({ name: 'Altul' }));
    expect(result.current.version).toBe('A');
    act(() => result.current.set({ days: 5 }));
    expect(result.current).toMatchObject({ version: 'B', isDirty: false });
  });

  // Recitirea de după salvare poate eșua, iar utilizatorul scrie mai departe: când sosește, valoarea lui curățată nu e a altcuiva.
  it('după salvare, valoarea curățată de server nu e un conflict cu ce s-a scris apoi', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: '12' }));
    act(() => result.current.saved(result.current.draft, 'B'));
    expect(result.current).toMatchObject({ version: 'B', isDirty: false });
    act(() => result.current.set({ name: '13' }));
    rerender({ server: { name: '12.00', days: 1 }, version: 'B' });
    expect(result.current).toMatchObject({ draft: { name: '13' }, version: 'B', isDirty: true });
    // Altcineva schimbă apoi alt câmp: textul scris aici pleacă cu versiunea lui.
    rerender({ server: { name: '12.00', days: 5 }, version: 'C' });
    expect(result.current).toMatchObject({ draft: { name: '13', days: 5 }, version: 'C' });
  });

  it('după salvare, schimbarea altcuiva sosită înaintea recitirii rămâne conflict', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: '12' }));
    act(() => result.current.saved(result.current.draft, 'B'));
    act(() => result.current.set({ name: '13' }));
    rerender({ server: { name: '99.00', days: 1 }, version: 'C' });
    expect(result.current).toMatchObject({ draft: { name: '13' }, version: 'B' });
  });

  it('garda află de salvare pe loc, ca formularul să poată pleca imediat după ea', () => {
    const { result } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris' }));
    act(() => {
      result.current.saved(result.current.draft, 'B');
      expect(unsavedChanges.any()).toBe(false);
    });
  });

  it('schița salvată numai în parte rămâne păzită', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 }, null);
    act(() => result.current.set({ name: 'Scris', days: 9 }));
    act(() => result.current.saved({ name: 'Scris', days: 1 }));
    expect(result.current.isDirty).toBe(true);
    expect(unsavedChanges.any()).toBe(true);
    rerender({ server: { name: 'Scris', days: 1 }, version: null });
    expect(result.current.draft).toEqual({ name: 'Scris', days: 9 });
    act(() => result.current.saved({ name: 'Scris', days: 9 }));
    expect(unsavedChanges.any()).toBe(false);
  });

  it('după salvare, câmpul neatins ia valoarea curățată de server', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Doi  ' }));
    act(() => result.current.saved(result.current.draft, 'B'));
    rerender({ server: { name: 'Doi', days: 1 }, version: 'B' });
    expect(result.current).toMatchObject({ draft: { name: 'Doi', days: 1 }, version: 'B', isDirty: false });
  });

  it('„Anulează” revine la ultimele valori citite sau salvate, cu versiunea lor', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    const returned: (string | null)[] = [];
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Altul', days: 2 }, version: 'B' });
    expect(result.current.version).toBe('A');
    act(() => void returned.push(result.current.reset()));
    expect(result.current).toMatchObject({ draft: { name: 'Altul', days: 2 }, version: 'B', isDirty: false });
    expect(unsavedChanges.any()).toBe(false);
    // Salvarea reușită a cărei recitire nu a venit încă.
    act(() => result.current.set({ name: 'Salvat' }));
    act(() => result.current.saved(result.current.draft, 'C'));
    act(() => result.current.set({ name: 'Răzgândit' }));
    act(() => void returned.push(result.current.reset()));
    expect(result.current).toMatchObject({ draft: { name: 'Salvat', days: 2 }, version: 'C', isDirty: false });
    expect(returned).toEqual(['B', 'C']);
  });

  it('înregistrarea închisă de altcineva: ce s-a scris nu mai e o modificare și nu revine când se redeschide', () => {
    const { result, rerender } = show({ name: 'Unu', days: 1 });
    act(() => result.current.set({ name: 'Scris' }));
    rerender({ server: { name: 'Altul', days: 2 }, version: 'B', editable: false });
    expect(result.current).toMatchObject({ draft: { name: 'Altul', days: 2 }, version: 'B', isDirty: false });
    expect(unsavedChanges.any()).toBe(false);
    rerender({ server: { name: 'Altul', days: 2 }, version: 'C', editable: true });
    expect(result.current).toMatchObject({ draft: { name: 'Altul', days: 2 }, version: 'C', isDirty: false });
  });
});
