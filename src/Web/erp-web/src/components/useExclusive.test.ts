import { renderHook } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { useExclusive } from './useExclusive';

describe('useExclusive', () => {
  it('ignoră a doua cerere cât rulează prima și o acceptă după', async () => {
    const { result } = renderHook(() => useExclusive());
    let calls = 0;
    let release: () => void = () => undefined;
    const run = result.current(async () => {
      calls += 1;
      await new Promise<void>((resolve) => {
        release = resolve;
      });
      return calls;
    });
    const first = run();
    expect(await run()).toBeUndefined();
    release();
    expect(await first).toBe(1);
    const third = run();
    release();
    expect(await third).toBe(2);
  });
});
