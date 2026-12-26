import { act, fireEvent, render, screen } from '@testing-library/react';
import { useForm } from 'react-hook-form';
import { describe, expect, it } from 'vitest';
import { DateField, MultiSelectField, TextField } from './Field';

const written = { phone: null as string | null, note: '', since: null as string | null, days: ['1', '2'] };

const days = [
  { value: '1', text: 'luni' },
  { value: '2', text: 'marți' },
  { value: '3', text: 'miercuri' },
];

function Form() {
  const form = useForm({ defaultValues: written });
  return (
    <form>
      <TextField control={form.control} name="phone" label="Telefon" />
      <TextField control={form.control} name="note" label="Notă" />
      <DateField control={form.control} name="since" label="Din" />
      <MultiSelectField control={form.control} name="days" label="Zile" options={days} />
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

  it('o valoare scoasă și aleasă la loc dintr-o alegere multiplă nu e o modificare; alta aleasă este', () => {
    const { container } = render(<Form />);
    const list = [...container.querySelectorAll('*')]
      .flatMap((e) => (e as unknown as { ej2_instances?: { value: unknown; dataBind(): void; getModuleName(): string }[] }).ej2_instances ?? [])
      .find((i) => i.getModuleName() === 'multiselect');
    const choose = (value: readonly string[]) =>
      act(() => {
        if (list !== undefined) {
          list.value = value;
          list.dataBind();
        }
      });
    choose(['2']);
    expect(screen.getByRole('status')).toHaveTextContent('modificat');
    choose(['2', '1']);
    expect(screen.getByRole('status')).toHaveTextContent(JSON.stringify(written));
    choose(['1', '3']);
    expect(screen.getByRole('status')).toHaveTextContent('modificat');
  });
});
