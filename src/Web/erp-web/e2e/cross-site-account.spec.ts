import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

const webmail = 'https://webmail.example/';

/** Linkul spre aplicatie, deschis dintr-o pagina de pe alt site (webmail): navigarea vine fara cookie-urile SameSite=Strict. */
async function openFromWebmail(page: Page, path: string): Promise<void> {
  const target = new URL(path, page.url()).toString();
  await page.route(`${webmail}**`, (route) => route.fulfill({ contentType: 'text/html', body: `<a id="link" href="${target}">ERP</a>` }));
  await page.goto(webmail);
  await page.locator('#link').click();
}

async function antiforgeryCookie(page: Page): Promise<string | undefined> {
  return (await page.context().cookies()).find((cookie) => cookie.name === '__Host-erp-antiforgery')?.value;
}

// R134: paginile /account/* deschise de pe alt site, cât timp sesiunea e activă.
test('autentificarea deschisă din webmail peste o sesiune activă duce în aplicație', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await expect(page).toHaveURL(/\/$/);
  const app = page.url();

  await openFromWebmail(page, '/account/login');

  await expect(page).toHaveURL(app);
  await expect(page.locator('#UserName')).toHaveCount(0);
});

test('o pagină /account deschisă din webmail nu schimbă cookie-ul antiforgery al sesiunii', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await expect(page).toHaveURL(/\/$/);
  const before = await antiforgeryCookie(page);
  expect(before).toBeDefined();

  await openFromWebmail(page, '/account/forgot');

  await expect(page.locator('#Account')).toBeVisible();
  expect(await antiforgeryCookie(page)).toBe(before);
});
