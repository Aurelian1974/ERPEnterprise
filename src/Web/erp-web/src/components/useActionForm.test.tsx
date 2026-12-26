import { fireEvent, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { answerLeave, expectClean, expectDirty, noQuestion, showScreen } from '../testing/formHarness';
import { unsavedChanges } from './UnsavedChanges';
import { ACTION_FORM, useActionForm, useDocumentForms } from './useActionForm';
import { useDraftGuard } from './useDraftGuard';
import type { ChangeScope } from './UnsavedChanges';
import { useLeave } from './useLeave';

// Formularele de acțiune ale unei fișe și plecarea voită din ea (UI-18, R236-5).

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
afterEach(() => unsavedChanges.clear());

function Note({ name, scope }: { readonly name: string; readonly scope?: ChangeScope }) {
  const [text, setText] = useState('');
  useDraftGuard(text, scope);
  return <input aria-label={name} value={text} onChange={(e) => setText(e.target.value)} />;
}
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const input = (name: string) => screen.queryByLabelText<HTMLInputElement>(name);
const type = (name: string, value: string) => fireEvent.change(screen.getByLabelText(name), { target: { value } });

describe('un singur formular de acțiune deschis', () => {
  function Sheet() {
    const { form, open, close } = useActionForm<'send' | 'cancel'>();
    return (
      <>
        <button onClick={() => open('send')}>trimite</button>
        <button onClick={() => open('cancel')}>anulează</button>
        <button onClick={close}>închide</button>
        {form !== undefined && <Note key={form} name={form} scope={ACTION_FORM} />}
        <Note name="alături" />
      </>
    );
  }

  it('alt formular peste cel început întreabă; același buton nu face nimic, iar închiderea nu întreabă', async () => {
    showScreen(<Sheet />, { reads: {} });
    press('trimite');
    type('send', 'x');
    await expectDirty();
    press('trimite');
    noQuestion();
    expect(input('send')?.value).toBe('x');
    press('anulează');
    await answerLeave(false);
    expect(input('send')?.value).toBe('x');
    press('anulează');
    await answerLeave(true);
    await waitFor(() => expect(input('cancel')?.value).toBe(''));
    expect(input('send')).toBeNull();
    await expectClean();
    type('cancel', 'y');
    press('închide');
    noQuestion();
    expect(input('cancel')).toBeNull();
    await expectClean();
  });

  it('primul formular se deschide fără întrebare: ce e scris alături rămâne', async () => {
    showScreen(<Sheet />, { reads: {} });
    type('alături', 'z');
    await expectDirty();
    press('trimite');
    noQuestion();
    expect(input('send')).not.toBeNull();
    expect(input('alături')?.value).toBe('z');
  });

  it('alt formular peste cel deschis și neatins nu întreabă de ce e scris alături', async () => {
    showScreen(<Sheet />, { reads: {} });
    press('trimite');
    type('alături', 'z');
    await expectDirty();
    press('anulează');
    noQuestion();
    expect(input('cancel')).not.toBeNull();
    type('cancel', 'x');
    press('trimite');
    await answerLeave(true);
    await waitFor(() => expect(input('send')?.value).toBe(''));
    expect(input('alături')?.value).toBe('z');
    // Ce a rămas pe ecran e păzit mai departe.
    await expectDirty();
  });
});

describe('fișa cu un formular ținut montat', () => {
  function Sheet({ work }: { readonly work: () => void }) {
    const { form, round, leaveForms } = useDocumentForms<'send'>();
    return (
      <>
        <button onClick={() => leaveForms('send')}>trimite</button>
        <button onClick={() => leaveForms(undefined, work)}>validează</button>
        {form !== undefined && <Note name={form} />}
        <Note key={round} name="justificarea" />
      </>
    );
  }

  it('acțiunea întreabă de tot ce e început, apoi golește formularele', async () => {
    const work = vi.fn();
    showScreen(<Sheet work={work} />, { reads: {} });
    press('trimite');
    type('justificarea', 'client vechi');
    await expectDirty();
    press('validează');
    await answerLeave(false);
    expect(work).not.toHaveBeenCalled();
    expect(input('justificarea')?.value).toBe('client vechi');
    expect(input('send')).not.toBeNull();
    press('validează');
    await answerLeave(true);
    await waitFor(() => expect(work).toHaveBeenCalledOnce());
    expect(input('send')).toBeNull();
    expect(input('justificarea')?.value).toBe('');
    await expectClean();
  });
});

describe('plecarea fără întrebare', () => {
  function Form() {
    const leave = useLeave();
    return (
      <>
        <Note name="nota" />
        <button onClick={() => leave('/lista')}>anulează</button>
      </>
    );
  }

  it('„Anulează” pleacă deși e scris ceva', async () => {
    const { router } = showScreen(<Form />, { reads: {} });
    type('nota', 'x');
    await expectDirty();
    press('anulează');
    await waitFor(() => expect(router.state.location.pathname).toBe('/lista'));
    noQuestion();
  });
});
