import { expect, test, type Route } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company } from './purchasing-fixture';
import { ensureSalesSettings } from './sales-fixture';

// R241: o listă de alegere care nu s-a putut citi se anunță în cadrul aplicației, cu reîncercare, în orice formular. În browser se văd reîncercările
// automate ale citirii, ordinea față de desenarea ecranului și că anunțul stă deasupra formularului fără să-i piardă datele.

const problem = (status: number, detail: string) => (route: Route) =>
  route.fulfill({ status, contentType: 'application/problem+json', json: { status, detail } });

test('oferta nouă: lista de prețuri necitită se anunță, cu motivul dacă serverul îl dă; reîncercarea o aduce și ce s-a scris rămâne', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  await ensureSalesSettings(page);
  // Serverul simulat al listelor de prețuri: rețeaua căzută, un refuz cu motiv, lipsa dreptului, apoi lista.
  const list = { id: 77, code: 'LP-E2E', name: 'Lista E2E', currencyCode: 'RON', isActive: true };
  let respond = (route: Route) => route.abort();
  await page.route(/\/api\/sales\/price-lists(\?.*)?$/, (route) => respond(route));

  await page.goto('/vanzari/oferte/nou');
  const main = page.locator('#main');
  const notice = main.locator('.reload-error');
  const lists = main.getByLabel('Lista de prețuri');
  const retry = notice.getByRole('button', { name: 'Reîncearcă' });
  await expect(lists).toBeVisible();
  // Citirea se reîncearcă singură de trei ori înainte să fie declarată eșuată.
  await expect(notice).toContainText('O parte din datele ecranului nu a putut fi încărcată', { timeout: 20_000 });
  await expect(main.getByRole('alert')).toHaveCount(1);
  const terms = main.getByLabel('Termen de plată');
  await terms.fill('45');

  respond = problem(409, 'Vânzările nu sunt inițializate pentru firmă.');
  await retry.click();
  await expect(notice).toContainText('Motivul: Vânzările nu sunt inițializate pentru firmă.');

  respond = (route) => route.fulfill({ json: [list] });
  await retry.click();
  await expect(notice).toHaveCount(0);
  await expect(lists.locator('option', { hasText: 'Lista E2E' })).toHaveCount(1);
  await expect(terms).toHaveValue('45');
});

test('fără rețea: datele care nu se pot reciti se anunță, iar la revenirea rețelei se recitesc singure', async ({ page, context }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  await ensureSalesSettings(page);
  // Ecranul și listele lui sunt deja în browser: numai recitirea lor cere rețeaua.
  await page.goto('/vanzari/oferte/nou');
  const main = page.locator('#main');
  const lists = main.getByLabel('Lista de prețuri');
  await expect(lists).toBeVisible();
  await page.waitForLoadState('networkidle');
  await main.locator('a[href="/vanzari/oferte"]').click();
  const start = main.getByRole('link', { name: 'Ofertă nouă' });
  await expect(start).toBeVisible();
  await page.waitForLoadState('networkidle');

  await context.setOffline(true);
  await start.click();
  await expect(lists).toBeVisible();
  const notice = main.locator('.reload-error');
  await expect(notice).toBeVisible({ timeout: 20_000 });
  const terms = main.getByLabel('Termen de plată');
  await terms.fill('45');

  await context.setOffline(false);
  await expect(notice).toHaveCount(0, { timeout: 20_000 });
  await expect(terms).toHaveValue('45');
});

test('oferta nouă: lista refuzată din lipsa dreptului nu se anunță', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');
  await ensureSalesSettings(page);
  await page.route(/\/api\/sales\/price-lists(\?.*)?$/, problem(403, 'Nu aveți dreptul necesar.'));
  const refused = page.waitForResponse((r) => r.url().includes('/api/sales/price-lists') && r.status() === 403);
  await page.goto('/vanzari/oferte/nou');
  await refused;
  await expect(page.locator('#main').getByLabel('Lista de prețuri')).toBeVisible();
  // Mai mult decât întârzierea anunțului (200 ms).
  await page.waitForTimeout(1_000);
  await expect(page.locator('.reload-error')).toHaveCount(0);
});
