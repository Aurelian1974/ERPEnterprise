import { act, renderHook } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { unsavedChanges } from './UnsavedChanges';
import { useMergedDraft } from './useMergedDraft';

afterEach(() => unsavedChanges.clear());

interface Server {
  readonly name: string;
  readonly days: number;
}
const show = (server: Server, version = 'A') =>
  renderHook((p: { server: Server; version: string }) => useMergedDraft(p.server, p.version), { initialProps: { server, version } });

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
});
