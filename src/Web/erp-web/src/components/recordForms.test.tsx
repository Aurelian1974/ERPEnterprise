import { act, renderHook } from '@testing-library/react';
import { useForm } from 'react-hook-form';
import { afterEach, describe, expect, it } from 'vitest';
import { useMergedForm } from './recordForms';
import { unsavedChanges } from './UnsavedChanges';

afterEach(() => unsavedChanges.clear());

interface Card {
  readonly name: string;
  readonly days: number;
  readonly tags: readonly string[];
  readonly props: Readonly<Record<string, string>>;
}
interface Shown {
  readonly server: Card;
  readonly version: string | null;
  readonly editable: boolean;
}
const card = (change: Partial<Card> = {}): Card => ({ name: 'Unu', days: 1, tags: ['a'], props: { p1: 'x', p2: 'y' }, ...change });

const show = (server = card(), version: string | null = 'A') => {
  const initialProps: Shown = { server, version, editable: true };
  const view = renderHook(
    (p: Shown) => {
      const form = useForm<Card>({ defaultValues: p.server as never });
      const merged = useMergedForm(form, p.server, p.version, p.editable);
      return { form, merged, isDirty: form.formState.isDirty };
    },
    { initialProps },
  );
  return {
    ...view,
    read: (next: Card, nextVersion: string | null, editable = true) => view.rerender({ server: next, version: nextVersion, editable }),
    write: (path: 'name' | 'days' | 'props.p1' | 'props.p2', value: string | number) =>
      act(() => view.result.current.form.setValue(path, value, { shouldDirty: true })),
    values: () => view.result.current.form.getValues(),
    version: () => view.result.current.merged.version(),
  };
};

describe('formularul fișei care rămâne pe ecran la reîncărcare (UI-18)', () => {
  it('câmpurile neatinse iau valorile recitite, cele scrise rămân modificări, cu versiunea nouă', () => {
    const form = show();
    form.write('name', 'Scris');
    form.write('props.p1', 'scris');
    form.read(card({ days: 5, props: { p1: 'x', p2: 'altul' } }), 'B');
    expect(form.values()).toEqual(card({ name: 'Scris', days: 5, props: { p1: 'scris', p2: 'altul' } }));
    expect(form.version()).toBe('B');
    expect(form.result.current.isDirty).toBe(true);
    expect(unsavedChanges.any()).toBe(true);
    form.write('name', 'Unu');
    form.write('props.p1', 'x');
    expect(unsavedChanges.any()).toBe(false);
  });

  it('câmpul scris, schimbat și de altcineva, pleacă cu versiunea veche până e adus la valoarea lui', () => {
    const form = show();
    form.write('name', 'Scris');
    form.read(card({ name: 'Altul' }), 'B');
    form.read(card({ name: 'Altul', days: 2 }), 'C');
    expect(form.values()).toEqual(card({ name: 'Scris', days: 2 }));
    expect(form.version()).toBe('A');
    form.write('name', 'Altul');
    expect(form.version()).toBe('C');
  });

  it('„Anulează” aduce datele recitite, cu versiunea lor', () => {
    const form = show();
    form.write('name', 'Scris');
    form.read(card({ name: 'Altul' }), 'B');
    act(() => form.result.current.merged.cancel());
    expect(form.values()).toEqual(card({ name: 'Altul' }));
    expect(form.version()).toBe('B');
    expect(unsavedChanges.any()).toBe(false);
  });

  it('după o salvare cu recitirea eșuată, ce se scrie pleacă de la ce s-a salvat; recitirea târzie nu e a altcuiva', () => {
    const form = show();
    form.write('name', ' Doi ');
    act(() => form.result.current.merged.saved('B'));
    expect(unsavedChanges.any()).toBe(false);
    expect(form.result.current.merged.base()).toEqual(card({ name: ' Doi ' }));
    form.write('name', 'Trei');
    expect(form.version()).toBe('B');
    form.read(card({ name: 'Doi' }), 'B');
    expect(form.values().name).toBe('Trei');
    expect(form.version()).toBe('B');
    form.read(card({ name: 'Altul' }), 'C');
    expect(form.version()).toBe('B');
    form.read(card({ name: 'Altul', days: 9 }), 'D');
    expect(form.values()).toEqual(card({ name: 'Trei', days: 9 }));
    expect(form.version()).toBe('B');
  });

  it('datele aduse de o acțiune proprie nu sunt ale altcuiva; până la ele, salvarea pleacă tot cu versiunea veche', () => {
    const form = show();
    form.write('name', 'Scris');
    act(() => form.result.current.merged.acted('B'));
    expect(form.version()).toBe('A');
    form.read(card({ name: 'Al acțiunii', days: 5 }), 'B');
    expect(form.values()).toEqual(card({ name: 'Scris', days: 5 }));
    expect(form.version()).toBe('B');
    form.read(card({ name: 'Altul', days: 5 }), 'C');
    expect(form.version()).toBe('B');
  });

  it('valorile pe care serverul nu le aplică pe loc nu rămân în formular după salvare', () => {
    const form = show();
    form.write('name', 'Programat');
    form.write('days', 3);
    act(() => form.result.current.merged.saved('B', card({ days: 3 })));
    expect(form.values()).toEqual(card({ days: 3 }));
    expect(unsavedChanges.any()).toBe(false);
  });

  it('dreptul pierdut aduce înapoi datele citite și ridică garda; redat, formularul se păzește iar', () => {
    const form = show();
    form.write('name', 'Scris');
    form.read(card(), 'A', false);
    expect(form.values()).toEqual(card());
    expect(unsavedChanges.any()).toBe(false);
    form.read(card(), 'A');
    form.write('name', 'Din nou');
    expect(unsavedChanges.any()).toBe(true);
    form.read(card({ days: 4 }), 'B');
    expect(form.values()).toEqual(card({ name: 'Din nou', days: 4 }));
  });
});
