import { act, renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { useDocumentVersion } from './useDocumentVersion';

describe('versiunea documentului din fișă', () => {
  const show = () => renderHook(({ read }) => useDocumentVersion(read), { initialProps: { read: 'A' } });
  const save = (view: ReturnType<typeof show>, rowVersion: string) => act(() => view.result.current.tracked(() => Promise.resolve({ rowVersion }))());

  it('e cea întoarsă de propria salvare până la recitire, apoi cea recitită', async () => {
    const view = show();
    expect(view.result.current.version).toBe('A');
    expect(await save(view, 'B')).toEqual({ rowVersion: 'B' });
    view.rerender({ read: 'A' });
    expect(view.result.current.version).toBe('B');
    view.rerender({ read: 'C' });
    expect(view.result.current.version).toBe('C');
  });

  it('o salvare refuzată nu schimbă versiunea', async () => {
    const view = show();
    await act(async () => {
      await expect(view.result.current.tracked(() => Promise.reject(new Error('Refuzat')))()).rejects.toThrow('Refuzat');
    });
    expect(view.result.current.version).toBe('A');
  });
});
