import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { DateInput, formatDateValue, parseDateValue } from './DateInput';

describe('selectorul de dată', () => {
  it('citește valoarea formularului în ambele forme și respinge datele inexistente', () => {
    expect(parseDateValue('2026-11-29', 'iso')).toEqual(new Date(2026, 10, 29));
    expect(parseDateValue('29.11.2026', 'ro')).toEqual(new Date(2026, 10, 29));
    expect(parseDateValue('1.3.2026', 'ro')).toEqual(new Date(2026, 2, 1));
    expect(parseDateValue('31.02.2026', 'ro')).toBeNull();
    expect(parseDateValue('', 'iso')).toBeNull();
    expect(parseDateValue('29.11.2026', 'iso')).toBeNull();
  });

  it('scrie data înapoi în forma formularului; fără dată = text gol', () => {
    const date = new Date(2026, 0, 5);
    expect(formatDateValue(date, 'iso')).toBe('2026-01-05');
    expect(formatDateValue(date, 'ro')).toBe('05.01.2026');
    expect(formatDateValue(null, 'ro')).toBe('');
  });

  it('afișează data în format românesc, cu eticheta accesibilă', () => {
    const { container } = render(
      <label>
        Sold la <DateInput value="2026-11-29" onChange={() => undefined} aria-label="Sold la" />
      </label>,
    );
    const input = container.querySelector('input');
    expect(input).toHaveValue('29.11.2026');
    expect(input).toHaveAttribute('aria-label', 'Sold la');
  });
});
