import { act, renderHook } from '@testing-library/react';
import { useState } from 'react';
import { expect, it } from 'vitest';
import { t } from '../i18n';
import { useConflictError } from './useConflictError';

const setup = () =>
  renderHook(
    ({ isChanged }: { isChanged: boolean }) => {
      const [error, setError] = useState<string | undefined>();
      useConflictError(isChanged, setError);
      return { error, setError };
    },
    { initialProps: { isChanged: true } },
  );

it('refuzul ține cât conflictul', () => {
  const { result, rerender } = setup();
  act(() => result.current.setError(t('app.changedByOther')));
  rerender({ isChanged: true });
  expect(result.current.error).toBe(t('app.changedByOther'));
  rerender({ isChanged: false });
  expect(result.current.error).toBeUndefined();
});

it('altă eroare rămâne după conflict', () => {
  const { result, rerender } = setup();
  act(() => result.current.setError('Refuzat de server.'));
  rerender({ isChanged: false });
  expect(result.current.error).toBe('Refuzat de server.');
});
