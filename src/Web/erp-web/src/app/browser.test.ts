import { afterEach, expect, it, vi } from 'vitest';
import { browser } from './browser';

afterEach(() => vi.restoreAllMocks());

it('pagina înlocuită, readusă de browser din memorie la „Înapoi”, se reîncarcă', () => {
  const reload = vi.spyOn(browser, 'reload').mockImplementation(() => undefined);
  browser.replace('#alta-adresa');
  expect(window.location.hash).toBe('#alta-adresa');
  expect(reload).not.toHaveBeenCalled();

  window.dispatchEvent(new Event('pageshow'));
  expect(reload).toHaveBeenCalledOnce();
});
