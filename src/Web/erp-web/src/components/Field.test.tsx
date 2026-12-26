import { fireEvent, render, screen } from '@testing-library/react';
import { useForm } from 'react-hook-form';
import { describe, expect, it } from 'vitest';
import { DateField, TextField } from './Field';

const written = { phone: null as string | null, note: '', since: null as string | null };

function Form() {
  const form = useForm({ defaultValues: written });
  return (
    <form>
      <TextField control={form.control} name="phone" label="Telefon" />
      <TextField control={form.control} name="note" label="Notă" />
      <DateField control={form.control} name="since" label="Din" />
      <output>{form.formState.isDirty ? 'modificat' : JSON.stringify(form.getValues())}</output>
    </form>
  );
}

describe('câmpurile comune ale formularelor', () => {
  it.each([
    ['Telefon', '0722'],
    ['Notă', 'ceva'],
    ['Din', '01.02.2026'],
  ])('„%s” completat și golit la loc nu mai e o modificare', (label, text) => {
    render(<Form />);
    const input = screen.getByLabelText(label);
    const write = (value: string) => {
      fireEvent.focus(input);
      fireEvent.input(input, { target: { value } });
      fireEvent.change(input, { target: { value } });
      fireEvent.blur(input);
    };
    write(text);
    expect(screen.getByRole('status')).toHaveTextContent('modificat');
    write('');
    expect(screen.getByRole('status')).toHaveTextContent(JSON.stringify(written));
  });
});
