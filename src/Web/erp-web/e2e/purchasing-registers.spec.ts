import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { apiHeaders, company, draftReceipt, purchasingData, validatedReceipt } from './purchasing-fixture';

test('„Recepții de azi” și registrul DVI se deschid din meniu cu datele numărate și paginate de server', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
  await page.goto('/');

  const data = await purchasingData(page);
  const draftId = await draftReceipt(page, data, 2, 10);
  const validated = await validatedReceipt(page, data, 3, 20);
  const detail = await page.request.get(`/api/purchasing/receipts/${validated.id}`, { headers: await apiHeaders(page) });
  const number = ((await detail.json()) as { header: { number: string } }).header.number;

  // Recepții de azi (a4-01): NIR-ul în ciornă e în lucru, cel validat azi e numărat de server și apare printre cele recente.
  const nav = page.getByRole('navigation', { name: 'Meniul principal' });
  // De pe pagina de pornire grupul modulului e strâns.
  if (!(await nav.getByRole('link', { name: 'Recepții (NIR)' }).isVisible())) await nav.getByRole('button', { name: 'Achiziții' }).click();
  await nav.getByRole('link', { name: 'Recepții (NIR)' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Recepții de azi' })).toBeVisible();
  const validatedToday = page.locator('.kpi').filter({ hasText: 'NIR validate azi' });
  await expect(validatedToday).toContainText('RON');
  await expect(validatedToday).not.toContainText('niciunul');
  const recent = page.getByRole('region', { name: 'NIR validate recent' });
  await expect(recent.getByRole('link', { name: number })).toBeVisible();
  await expect(recent.getByRole('row', { name: new RegExp(number) })).toContainText('Validat');
  await page.getByRole('button', { name: 'NIR în lucru' }).last().click();
  await expect(page.locator(`a[href="/achizitii/receptii/${draftId}"]`)).toBeVisible();

  // Registrul DVI (a6-01): căutarea se face pe server; un text care nu există golește registrul și o spune.
  if (!(await nav.getByRole('link', { name: 'DVI-uri' }).isVisible())) await nav.getByRole('button', { name: 'Import', exact: true }).click();
  await nav.getByRole('link', { name: 'DVI-uri' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'DVI-uri' })).toBeVisible();
  await expect(page.getByRole('columnheader', { name: 'MRN' })).toBeVisible();
  const search = page.getByRole('searchbox', { name: 'Număr, MRN sau furnizor…' });
  const answered = page.waitForResponse((r) => r.url().includes('/api/purchasing/customs-declarations/register') && r.url().includes('Search=') && r.ok());
  await search.fill('nu-exista-acest-dvi');
  await answered;
  await expect(page.getByText('Niciun DVI pentru căutarea făcută.')).toBeVisible();
});
