import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { onBlockedContent, signInFirstTime } from './helpers';
import { company } from './purchasing-fixture';

// Politica de conținut (R229): scripturile paginilor vin numai din fișierele serverului. Că niciun ecran nu e oprit de ea verifică toate testele,
// prin `signIn`; aici, că politica se aplică și că pagina de autentificare lucrează cu ea.
test('pagina de autentificare lucrează cu scriptul din fișier, iar un script pus în pagină sau un eval nu se execută', async ({ page }) => {
  const blocked: string[] = [];
  await onBlockedContent(page, (text) => blocked.push(text));
  const response = await page.goto('/account/login');
  expect(response?.headers()['x-content-type-options']).toBe('nosniff');

  const password = page.locator('#Password');
  await password.fill('orice');
  await page.locator('[data-toggle-password="Password"]').click();
  await expect(password).toHaveAttribute('type', 'text');
  expect(blocked).toEqual([]);

  // Un text care ar ajunge HTML: elementul <script> și atributul onclick. Apoi `new Function`, cu eroarea prinsă, cum ar face o bibliotecă; din
  // `setTimeout`, fiindcă în codul trimis direct de test browserul îl lasă.
  await page.evaluate(`
    const script = document.createElement('script');
    script.textContent = "document.body.setAttribute('data-injected', 'script')";
    document.body.append(script);
    document.body.insertAdjacentHTML('beforeend', '<button id="injected" onclick="document.body.dataset.injected = 1">x</button>');
    setTimeout(() => {
      try {
        new Function("document.body.setAttribute('data-injected', 'eval')")();
      } catch {
        document.body.setAttribute('data-eval', 'oprit');
      }
    });
  `);
  await page.locator('#injected').click();
  await expect(page.locator('body')).not.toHaveAttribute('data-injected');
  await expect(page.locator('body')).toHaveAttribute('data-eval', 'oprit');
  await expect
    .poll(() => blocked.map((text) => text.replace(/ în .*$/, '')).sort())
    .toEqual(['politica de conținut: script-src eval', 'politica de conținut: script-src-attr inline', 'politica de conținut: script-src-elem inline']);
});

test('aplicația nu cere nimic din afara serverului ei, iar fontul Inter vine de pe el', async ({ page }) => {
  const outside: string[] = [];
  const own = new URL(test.info().project.use.baseURL ?? '').origin;
  page.on('request', (request) => {
    const url = new URL(request.url());
    if (/^(https?|wss?):$/.test(url.protocol) && url.origin !== own) outside.push(request.url());
  });
  // O cerere oprită de politică nu mai ajunge la `request`: serverele chemate se notează în pagină, înainte de ea.
  await page.addInitScript({
    content: `
      const send = window.fetch;
      window.asked = [];
      window.fetch = (...args) => {
        window.asked.push(new URL(args[0]?.url ?? args[0], location.href).origin);
        return send(...args);
      };`,
  });
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto(`/admin/firme?nod=c-${company}`);
  await page.getByRole('tab', { name: 'Conturi bancare' }).click();
  await expect(page.locator('.e-grid .e-row').first()).toBeVisible();
  await expect.poll(() => page.evaluate(`[...document.fonts].some((f) => f.family.replace(/["']/g, '') === 'Inter' && f.status === 'loaded')`)).toBe(true);
  // Telemetria tabelului Syncfusion ar pleca la 6 secunde după el.
  await page.waitForTimeout(6_500);
  expect(await page.evaluate('[...new Set(window.asked)]')).toEqual([own]);
  expect(outside).toEqual([]);
});
