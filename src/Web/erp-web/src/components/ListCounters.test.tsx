import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { CounterCards, counterCount, counterTotals, countText, type CounterCard, type ListCounter } from './ListCounters';

// Contoarele din capul listelor vin gata numărate de server, pe vedere și monedă (R258).

const counters: readonly ListCounter[] = [
  { view: 1, currencyCode: 'EUR', count: 2, amount: '20.00' },
  { view: 1, currencyCode: 'RON', count: 1500, amount: '1234567.50' },
  { view: 5, currencyCode: 'RON', count: 1, amount: '300.30' },
];

const cards: readonly CounterCard<'toApprove' | 'toSend' | 'overdue'>[] = [
  { key: 'toApprove', view: 1, label: 'De aprobat', tone: 'warn' },
  { key: 'toSend', view: 2, label: 'De trimis', tone: 'warn' },
  { key: 'overdue', view: 5, label: 'Întârziate' },
];

const show = (answer: Partial<Parameters<typeof CounterCards>[0]['counters']>, onPick = vi.fn()) => {
  render(
    <CounterCards
      cards={cards}
      counters={{ data: undefined, error: null, refetch: vi.fn(), ...answer }}
      active="overdue"
      onPick={onPick}
      noneText="nimic de făcut"
    />,
  );
  return onPick;
};
const card = (label: string) => screen.getByRole('button', { name: new RegExp(label) });

describe('contoarele unei liste', () => {
  it('numărul adună monedele, valorile nu', () => {
    expect(counterCount(counters, 1)).toBe(1502);
    expect(counterTotals(counters, 1)).toBe('20,00 EUR + 1.234.567,50 RON');
    expect(counterCount(counters, 2)).toBe(0);
    expect(counterTotals(counters, 2)).toBe('');
  });

  it('cât nu a răspuns serverul nu se spune zero', () => {
    expect(counterCount(undefined, 1)).toBeUndefined();
    expect(countText(undefined)).toBe('…');
    show({});
    expect(card('De aprobat')).toHaveTextContent('De aprobat…');
    expect(screen.queryByText('nimic de făcut')).toBeNull();
  });

  it('cardul arată numărul și valorile, se colorează numai când are documente și alege vederea', () => {
    const onPick = show({ data: counters });
    expect(card('De aprobat')).toHaveTextContent('De aprobat1.50220,00 EUR + 1.234.567,50 RON');
    expect(card('De aprobat')).toHaveClass('warn');
    expect(card('De trimis')).toHaveTextContent('De trimis0nimic de făcut');
    expect(card('De trimis')).not.toHaveClass('warn');
    expect(card('Întârziate')).toHaveAttribute('aria-pressed', 'true');
    expect(card('De trimis')).toHaveAttribute('aria-pressed', 'false');
    fireEvent.click(card('De trimis'));
    expect(onPick).toHaveBeenCalledWith('toSend');
  });

  it('citirea eșuată se spune și se poate relua', () => {
    const refetch = vi.fn();
    show({ error: new Error('Fără rețea'), refetch });
    expect(screen.getByText(/Fără rețea/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /Reîncearcă|Încearcă/ }));
    expect(refetch).toHaveBeenCalledOnce();
  });

  it('o recitire eșuată se spune și nu ascunde contoarele citite înainte', () => {
    show({ data: counters, error: new Error('Fără rețea') });
    expect(screen.getByText(/Fără rețea/)).toBeInTheDocument();
    expect(card('Întârziate')).toHaveTextContent('Întârziate1300,30 RON');
  });
});
