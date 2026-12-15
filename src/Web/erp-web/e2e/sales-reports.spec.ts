import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { ensureSalesSettings } from './sales-fixture';

// Vanzari V7.1: rapoartele, tintele, comisioanele, drumul documentului, jurnalul de exceptii si setarile lor (v7-01…v7-08), firma EXD (1).
const company = 1;

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

const toast = (page: Page, text: string | RegExp) => page.locator('.e-toast .e-toast-content').filter({ hasText: text });
const unique = (prefix: string) => `${prefix}${Date.now().toString(36).slice(-6).toUpperCase()}`;

async function apiHeaders(page: Page) {
  await page.goto('/');
  await page.request.get('/api/antiforgery');
  const token = (await page.context().cookies()).find((c) => c.name === 'XSRF-TOKEN')?.value ?? '';
  return { 'X-XSRF-TOKEN': decodeURIComponent(token), 'X-Company-Id': String(company) };
}

test('Rapoarte: tabloul de bord, vânzări și marjă, nivelul de servire, drumul documentului și jurnalul de excepții se deschid', async ({ page }) => {
  await ensureSalesSettings(page);
  await page.goto('/vanzari/rapoarte');
  await expect(page.getByRole('heading', { name: 'Tablou de bord vânzări' })).toBeVisible();
  await expect(page.locator('.kpi-label').filter({ hasText: 'Vânzare netă, luna curentă' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Ultimele 12 luni' })).toBeVisible();

  await page.goto('/vanzari/rapoarte/marja');
  await expect(page.getByRole('heading', { name: 'Vânzări și marjă' })).toBeVisible();
  await page.getByLabel('Grupare').selectOption({ label: 'Client' });
  await expect(page.getByRole('link', { name: 'Exportă CSV' })).toHaveAttribute('href', /groupBy=2/);
  await expect(
    page.locator('p.muted').filter({ hasText: 'Nu există vânzări în perioada aleasă.' }).or(page.locator('table.simple tfoot')).first(),
  ).toBeVisible();

  await page.goto('/vanzari/rapoarte/servire');
  await expect(page.getByRole('heading', { name: 'Nivel de servire' })).toBeVisible();
  await expect(page.locator('.kpi-label').filter({ hasText: 'La timp și complet (OTIF)' })).toBeVisible();

  await page.goto('/vanzari/drumul-documentului');
  await expect(page.getByRole('heading', { name: 'Drumul documentului' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Arată drumul' }).first()).toBeDisabled();
  await page.getByLabel('Număr sau #identificator').fill('#999999');
  await page.getByRole('button', { name: 'Arată drumul' }).first().click();
  await expect(page.locator('.trail-current')).toContainText('Comandă #999999');

  await page.goto('/vanzari/jurnal-exceptii');
  await expect(page.getByRole('heading', { name: 'Jurnal de excepții' })).toBeVisible();
  const logShown = page.locator('p.muted').filter({ hasText: 'Nicio excepție în perioada aleasă.' }).or(page.locator('table.simple tbody tr').first());
  await expect(logShown).toBeVisible();
  await page.getByLabel('Tip').selectOption({ label: 'Reatribuire vânzări' });
  await expect(
    page.locator('p.muted').filter({ hasText: 'Nicio excepție în perioada aleasă.' }).or(page.locator('table.simple tbody tr').first()),
  ).toBeVisible();
});

test('Comisioane și ținte: schema se creează în configurare, ținta agentului se salvează, apare cu realizarea ei și se șterge', async ({ page }) => {
  const headers = await apiHeaders(page);
  const code = unique('CS');

  await page.goto('/admin/config/vanzari-rapoarte');
  await expect(page.getByRole('heading', { name: 'Scheme de comision' })).toBeVisible();
  await page.getByRole('button', { name: 'Schemă nouă' }).click();
  const editor = page.getByRole('group', { name: 'Schemă nouă' });
  await expect(editor.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await editor.getByLabel('Cod').fill(code);
  await editor.getByLabel('Denumire').fill(`Schemă e2e ${code}`);
  await editor.getByLabel('Procent (%)').fill('8');
  await editor.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Schema de comision a fost salvată.')).toBeVisible();
  await expect(page.locator('table.simple tbody tr').filter({ hasText: code })).toContainText('8 %');

  // Setarile: ziua calculului se schimba si ramane dupa reincarcare.
  const settings = (await (await page.request.get('/api/sales/report-settings', { headers })).json()) as { commissionCalcDay: number };
  const day = settings.commissionCalcDay === 5 ? 6 : 5;
  await page.getByLabel(/Ziua calculului de comision/).fill(String(day));
  await page.locator('section[aria-labelledby="rcfg-title"]').getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Setările rapoartelor au fost salvate.')).toBeVisible();
  await page.reload();
  await expect(page.getByLabel(/Ziua calculului de comision/)).toHaveValue(String(day));

  // Tinta: un agent al firmei (creat prin API daca lipseste) primeste o tinta de vanzare neta.
  let agents = (await (await page.request.get('/api/sales/agents', { headers })).json()) as { id: number; name: string }[];
  if (agents.length === 0) {
    const agentCode = unique('AG');
    const users = (await (await page.request.get(`/api/core/users?Search=${e2eUsers.admin.userName}`, { headers })).json()) as {
      items: { id: number; userName: string }[];
    };
    const userId = users.items.find((u) => u.userName === e2eUsers.admin.userName)?.id ?? null;
    const created = await page.request.post('/api/sales/agents', {
      headers,
      data: {
        code: agentCode,
        name: `Agent e2e ${agentCode}`,
        userId,
        employeeId: null,
        partnerId: null,
        agentKind: 1,
        managerAgentId: null,
        defaultWarehouseId: null,
        maxDiscountPct: null,
        commissionSchemeId: null,
        validFrom: '2026-01-01',
        validTo: null,
        isActive: true,
        rowVersion: null,
      },
    });
    expect(created.ok(), await created.text()).toBe(true);
    agents = (await (await page.request.get('/api/sales/agents', { headers })).json()) as { id: number; name: string }[];
  }
  const agent = agents[0];
  if (agent === undefined) throw new Error('Agentul de test nu a fost creat.');
  await page.goto('/vanzari/tinte');
  await expect(page.getByRole('heading', { name: 'Ținte', exact: true })).toBeVisible();
  const add = page.getByRole('region', { name: 'Țintă nouă pe agent' });
  await add.getByLabel(/^Agent\s*Alege/).selectOption(String(agent.id));
  await add.getByLabel('Măsură').selectOption({ label: 'Cantitate' });
  await add.getByLabel('Țintă').fill('1234');
  await add.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Ținta a fost salvată.')).toBeVisible();
  const row = page.locator('table.simple tbody tr').filter({ hasText: agent.name }).filter({ hasText: 'Cantitate' });
  await expect(row).toContainText('1234');
  await row.getByRole('button', { name: 'Șterge' }).click();
  await expect(toast(page, 'Ținta a fost ștearsă.')).toBeVisible();
  await expect(row).toHaveCount(0);

  // Comisioane: pagina lunii incheiate se deschide; calculul raspunde (cate extrase s-au scris).
  await page.goto('/vanzari/comisioane');
  await expect(page.getByRole('heading', { name: 'Comisioane' })).toBeVisible();
  await page.getByRole('button', { name: /^Calculează / }).click();
  await expect(toast(page, /extrase calculate\./)).toBeVisible();
});
