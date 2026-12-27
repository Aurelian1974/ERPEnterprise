import { act, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { describe, expect, it } from 'vitest';
import { useErrorSection } from './useErrorSection';

type Part = 'a' | 'b';
interface Values {
  readonly first: string;
  readonly second: string;
}

/** Două tab-uri, o singură salvare; serverul refuză câmpurile din `refused`. */
function Card({ refused, at = 'a' }: { readonly refused: readonly (keyof Values)[]; readonly at?: Part }) {
  const [part, setPart] = useState<Part>(at);
  const form = useForm<Values>({ defaultValues: { first: '', second: '' } });
  const root = useErrorSection(form, setPart);
  const submit = form.handleSubmit(async () => {
    await Promise.resolve();
    for (const name of refused) form.setError(name, { type: 'server', message: 'Refuzat' });
  });
  return (
    <form ref={root} aria-label="fișa" onSubmit={(e) => void submit(e)}>
      <output>{part}</output>
      <button type="button" onClick={() => setPart('a')}>
        la a
      </button>
      <fieldset data-section="a" hidden={part !== 'a'}>
        <input aria-label="Primul" aria-invalid={form.formState.errors.first !== undefined} {...form.register('first')} />
      </fieldset>
      <fieldset data-section="b" hidden={part !== 'b'}>
        <input aria-label="Al doilea" {...form.register('second')} />
        {form.formState.errors.second !== undefined && <span className="field-error">{form.formState.errors.second.message}</span>}
      </fieldset>
    </form>
  );
}
const open = () => screen.getByRole('status').textContent;
const save = () =>
  act(async () => {
    fireEvent.submit(screen.getByRole('form'));
    await new Promise((resolve) => setTimeout(resolve, 0));
  });

describe('tab-ul primei erori', () => {
  it('se deschide după refuzul serverului, și la a doua salvare la fel', async () => {
    render(<Card refused={['second']} />);
    await save();
    expect(open()).toBe('b');
    fireEvent.click(screen.getByText('la a'));
    expect(open()).toBe('a');
    await save();
    expect(open()).toBe('b');
  });

  it('nu se schimbă dacă pe cel deschis e o eroare', async () => {
    render(<Card refused={['first', 'second']} at="b" />);
    await save();
    expect(open()).toBe('b');
  });

  it('nu se schimbă la o salvare fără erori și nici la scriere', async () => {
    const { rerender } = render(<Card refused={[]} at="b" />);
    await save();
    expect(open()).toBe('b');
    rerender(<Card refused={['second']} at="b" />);
    await save();
    fireEvent.click(screen.getByText('la a'));
    fireEvent.change(screen.getByLabelText('Primul'), { target: { value: 'x' } });
    expect(open()).toBe('a');
  });
});
