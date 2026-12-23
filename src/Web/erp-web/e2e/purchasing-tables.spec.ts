import { expect, test, type Locator } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company } from './purchasing-fixture';

/** Ecranele ale căror tabele au trecut de pe clasa formularelor (`grid`) pe `simple` (R143). */
const screens = [
  'achizitii/referate',
  'achizitii/necesar',
  'achizitii/cereri-oferta',
  'achizitii/oferte',
  'achizitii/reguli-aprobare',
  'achizitii/rapoarte',
  'achizitii/rapoarte/tablou',
  'achizitii/rapoarte/performanta',
  'achizitii/rapoarte/evaluari',
  'achizitii/rapoarte/drum',
  'achizitii/rapoarte/analiza',
  'achizitii/rapoarte/exceptii',
  'achizitii/importuri',
  'achizitii/rate-vamale',
  'configurare/nomenclatoare/nc8',
  'configurare/nomenclatoare/import-ins',
  'configurare/nomenclatoare/comert-exterior',
  'configurare/adrese-siruta',
];

/** Marginile stângi ale celulelor unui rând; null când o celulă se întinde pe mai multe coloane sau nu e pe ecran. */
async function lefts(cells: Locator): Promise<number[] | null> {
  const result: number[] = [];
  for (const cell of await cells.all()) {
    const box = await cell.boundingBox();
    if (box === null || ((await cell.getAttribute('colspan')) ?? '1') !== '1') return null;
    result.push(box.x);
  }
  return result;
}

test('tabelele ecranelor de achiziții și de nomenclatoare sunt așezate ca tabele, cu capul pe coloanele rândurilor', async ({ page }, testInfo) => {
  test.setTimeout(180_000);
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });

  let compared = 0;
  const seen: string[] = [];
  for (const screen of screens) {
    await page.goto(`/${screen}`);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await page.waitForLoadState('networkidle');
    const tables = await page.locator('table').all();
    let withRows = 0;
    for (const table of tables) {
      const name = `${screen}: <table class="${(await table.getAttribute('class')) ?? ''}">`;
      await expect(table, name).toHaveCSS('display', 'table');
      const head = await lefts(table.locator('thead tr').first().locator('th, td'));
      const body = (await table.locator('tbody tr').count()) === 0 ? null : await lefts(table.locator('tbody tr').first().locator('th, td'));
      if (head === null || body === null || head.length < 2 || head.length !== body.length) continue;
      const drift = Math.max(...head.map((left, i) => Math.abs(left - (body[i] ?? Number.NaN))));
      expect(drift, `${name}: capul și primul rând`).toBeLessThan(1);
      withRows += 1;
    }
    compared += withRows;
    seen.push(`${screen}: ${tables.length} tabele, ${withRows} cu rânduri comparate`);
    await testInfo.attach(screen.replaceAll('/', '_'), { body: await page.screenshot({ fullPage: true }), contentType: 'image/png' });
  }
  await testInfo.attach('tabele', { body: seen.join('\n'), contentType: 'text/plain' });
  console.log(seen.join('\n'));
  // Fără niciun tabel cu rânduri verificarea ar fi goală.
  expect(compared).toBeGreaterThan(0);
});
