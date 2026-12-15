import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, describe, expect, it } from 'vitest';
import { FieldHelp, PageHelp } from './PageHelp';

const renderHelp = () =>
  render(
    <MemoryRouter>
      <PageHelp chapter="comenzi-furnizor" />
    </MemoryRouter>,
  );

describe('PageHelp', () => {
  beforeEach(() => window.localStorage.clear());

  it('butonul „Ajutor” deschide panoul lateral al capitolului, cu „Pe scurt”, prima secțiune deschisă, „Vezi și” și manualul, și ține minte starea', async () => {
    const { unmount } = renderHelp();
    expect(screen.queryByRole('complementary', { name: 'Comenzile către furnizori' })).toBeNull();

    await userEvent.click(screen.getByRole('button', { name: 'Ajutor' }));
    const panel = screen.getByRole('complementary', { name: 'Comenzile către furnizori' });
    expect(panel).toHaveTextContent('Pe scurt');
    expect(document.body).toHaveClass('help-open');
    const [first, second] = Array.from(panel.querySelectorAll('details'));
    expect(first?.open).toBe(true);
    expect(second?.open).toBe(false);
    expect(screen.getByRole('link', { name: 'Deschide manualul' })).toHaveAttribute('href', '/ajutor/comenzi-furnizor');
    expect(screen.getByRole('link', { name: 'Cum lucrați cu familiile de articole' })).toHaveAttribute('href', '/ajutor/familii-articole');

    unmount();
    expect(document.body).not.toHaveClass('help-open');
    renderHelp();
    expect(screen.getByRole('complementary', { name: 'Comenzile către furnizori' })).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Închide ajutorul' }));
    expect(screen.queryByRole('complementary')).toBeNull();
    expect(window.localStorage.getItem('erp.help.comenzi-furnizor')).toBe('0');
  });

  it('explicația câmpului apare la focus, e legată de buton, nu intră în numele câmpului și dispare la Escape', async () => {
    render(
      <label>
        <span>
          Data de livrare
          <FieldHelp text="help.po.field.deliveryDate" />
        </span>
        <input aria-label="Data de livrare" />
      </label>,
    );
    expect(screen.getByRole('textbox', { name: 'Data de livrare' })).toBeInTheDocument();
    expect(screen.queryByRole('tooltip')).toBeNull();

    await userEvent.tab();
    const button = screen.getByRole('button', { name: 'Explicație' });
    expect(button).toHaveFocus();
    expect(screen.getByRole('tooltip')).toHaveTextContent(/termenul de livrare al furnizorului/);
    expect(button).toHaveAccessibleDescription(/termenul de livrare al furnizorului/);

    await userEvent.keyboard('{Escape}');
    expect(screen.queryByRole('tooltip')).toBeNull();
  });
});
