import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { caughtEmails, mailpitUrl, signInFirstTime } from './helpers';
import { company, newCustomer, pickPartner, toast } from './sales-fixture';

// Vanzari V5.4: ecranele facturarii (v5-01…v5-09) pe baza de dezvoltare (build/dev-sample-data.sql), firma EXD (1).

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

test('Configurare › Facturare: setările se salvează; termenii clientului arată facturarea intermediară', async ({ page }) => {
  await page.goto('/admin/config/vanzari-facturare');
  await expect(page.getByRole('heading', { name: 'Facturare', exact: true })).toBeVisible();
  const pdf = page.locator('label.setting-row', { hasText: 'PDF-ul în XML' }).locator('input[type="checkbox"]');
  await pdf.click();
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();

  // Orele de trimitere se cer doar la trimiterea la ore fixe.
  const mode = page.locator('label.setting-row', { hasText: 'Trimiterea' }).locator('select');
  await mode.selectOption({ label: 'La ore fixe' });
  const times = page.getByLabel('Orele de trimitere');
  await times.fill('12:00,25:00');
  await expect(page.getByText('Orele au forma HH:mm, separate prin virgulă.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await page.getByRole('button', { name: 'Anulează' }).click();

  // Termenii clientului: zilele de facturare intermediara (decadele) se vad si se valideaza.
  const customer = await newCustomer(page);
  await page.goto('/vanzari/clienti');
  await page.getByRole('searchbox', { name: 'Filtrează lista…' }).fill(customer.code);
  await page.getByRole('button', { name: customer.name }).click();
  const split = page.getByLabel('Facturare intermediară (zilele lunii)');
  await expect(split).toHaveValue('10,20');
  await split.fill('10,28');
  await expect(page.getByText('Zilele sunt numere între 1 și 27, separate prin virgulă.')).toBeVisible();
  await split.fill('20, 10');
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
});

test('Configurare › Facturare: regulile e-Factura și un șablon de scadențe propriu, ales apoi pe condițiile clientului', async ({ page }) => {
  await page.goto('/admin/config/vanzari-facturare');
  const rules = page.locator('section.card', { has: page.getByRole('heading', { name: 'Aplicarea e-Factura' }) });
  await expect(rules.getByText('Persoană fizică din România:')).toBeVisible();
  await expect(rules.locator('tbody tr', { hasText: 'RO-PF' })).toContainText('Obligatorie');

  // Regula livrata: doar activarea se poate schimba.
  await rules.locator('tbody tr', { hasText: 'RO-PF' }).getByRole('button', { name: 'Modifică' }).click();
  await expect(rules.getByText('Regulă livrată: se poate doar activa sau dezactiva.')).toBeVisible();
  await expect(rules.getByLabel('Valabilă de la')).toBeDisabled();
  await rules.getByRole('button', { name: 'Anulează' }).click();

  // Sablon propriu: procentele trebuie sa insumeze 100.
  const tplCard = page.locator('section.card', { has: page.getByRole('heading', { name: 'Șabloane de scadențe' }) });
  const code = `E2E${Date.now().toString(36).slice(-5).toUpperCase()}`;
  await tplCard.getByRole('button', { name: '+ Șablon de scadențe' }).click();
  await tplCard.getByLabel('Cod *').fill(code);
  await tplCard.getByLabel('Denumire *').fill(`Șablon ${code}`);
  await tplCard.getByLabel('Procentul tranșei 2').fill('40');
  await expect(tplCard.getByText('Procentele tranșelor trebuie să însumeze exact 100%.')).toBeVisible();
  await expect(tplCard.getByRole('button', { name: 'Salvează' })).toBeDisabled();
  await tplCard.getByRole('button', { name: '+ Tranșă' }).click();
  await tplCard.getByLabel('Procentul tranșei 3').fill('10');
  await tplCard.getByLabel('Zilele tranșei 3').fill('60');
  await tplCard.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await expect(tplCard.locator('tbody tr', { hasText: code })).toContainText('50% la 0 zile + 40% la 30 zile + 10% la 60 zile');

  // Pe condițiile clientului, șablonul firmei apare în listă și se salvează.
  const customer = await newCustomer(page);
  await page.goto('/vanzari/clienti');
  await page.getByRole('searchbox', { name: 'Filtrează lista…' }).fill(customer.code);
  await page.getByRole('button', { name: customer.name }).click();
  await page.getByLabel('Șablonul de scadențe').selectOption({ label: `${code} · Șablon ${code}` });
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Modificările au fost salvate.')).toBeVisible();
  await expect(page.getByLabel('Șablonul de scadențe').locator('option:checked')).toHaveText(`${code} · Șablon ${code}`);
});

test('Facturi de avans: avansul se emite, se validează și apare deschis la client; lista facturilor îl filtrează după fel', async ({ page }) => {
  const customer = await newCustomer(page);
  await page.goto('/vanzari/facturi-avans');
  await expect(page.getByRole('heading', { level: 1, name: 'Facturi de avans' })).toBeVisible();
  await page.getByRole('button', { name: 'Avans nou' }).click();
  const form = page.locator('section.card', { has: page.getByRole('heading', { name: 'Avans nou' }) });
  await pickPartner(page, form, customer.code, customer.name);
  await form.getByLabel('Suma cu TVA').fill('1210');
  const rate = form.getByLabel('Cota TVA');
  await rate.selectOption((await rate.locator('option').filter({ hasText: /^S21/ }).first().getAttribute('value')) ?? { index: 1 });
  await form.getByRole('button', { name: 'Emite avansul' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  await expect(page.getByText('Avans', { exact: true }).first()).toBeVisible();
  await expect(page.locator('.kpi', { hasText: 'Total' }).first()).toContainText('1.210,00');

  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(toast(page, 'Factura a fost validată.')).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).not.toContainText('#');
  await expect(page.locator('.sub2').getByText('Validată', { exact: true })).toBeVisible();
  const number = (await page.getByRole('heading', { level: 1 }).textContent())?.replace('Factura ', '').trim() ?? '';

  // e-Factura: XML-ul se genereaza, iar raspunsul ANAF se inregistreaza manual.
  const einv = page.locator('section.card', { has: page.getByRole('heading', { name: /^e-Factura/ }) });
  await expect(einv).toBeVisible();
  await expect(einv.getByText('De trimis', { exact: true }).first()).toBeVisible();
  await einv.getByRole('button', { name: 'Trimite' }).click();
  await expect(toast(page, 'De trimis')).toBeVisible();
  await expect(einv.getByRole('cell', { name: 'De trimis' })).toBeVisible();
  await einv.getByRole('button', { name: 'Răspunsul ANAF' }).click();
  await einv.getByLabel('Răspunsul').selectOption({ label: 'Respinsă' });
  await einv.getByLabel('Mesajul *').fill('E2E: codul fiscal al cumpărătorului nu corespunde.');
  await einv.getByRole('button', { name: 'Salvează' }).click();
  await expect(toast(page, 'Respinsă')).toBeVisible();
  await expect(einv.getByRole('button', { name: 'Corectează' })).toBeVisible();
  await expect(einv.getByRole('cell', { name: /codul fiscal al cumpărătorului/ })).toBeVisible();

  await page.goto('/vanzari/facturi-avans');
  await pickPartner(page, page.locator('.toolbar-row'), customer.code, customer.name);
  await expect(page.getByRole('row', { name: new RegExp(number) }).first()).toContainText('1.000,00');

  await page.goto('/vanzari/facturi');
  await page.getByLabel('Felul').selectOption({ label: 'Avans' });
  await page.getByRole('searchbox', { name: 'Caută după număr sau client' }).fill(customer.code);
  await expect(page.getByRole('row', { name: new RegExp(customer.code) })).toContainText('Avans');
});

test('Factura validată: PDF-ul se descarcă, pleacă pe email, iar „Încasează numerar” deschide chitanța cu clientul și suma', async ({ page }) => {
  const customer = await newCustomer(page);
  await page.goto('/vanzari/facturi-avans');
  await page.getByRole('button', { name: 'Avans nou' }).click();
  const form = page.locator('section.card', { has: page.getByRole('heading', { name: 'Avans nou' }) });
  await pickPartner(page, form, customer.code, customer.name);
  await form.getByLabel('Suma cu TVA').fill('605');
  const rate = form.getByLabel('Cota TVA');
  await rate.selectOption((await rate.locator('option').filter({ hasText: /^S21/ }).first().getAttribute('value')) ?? { index: 1 });
  await form.getByRole('button', { name: 'Emite avansul' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  await expect(page.getByRole('button', { name: 'Trimite pe email' })).toHaveCount(0);
  await page.getByRole('button', { name: 'Validează' }).click();
  await expect(toast(page, 'Factura a fost validată.')).toBeVisible();

  const download = page.waitForEvent('download');
  await page.getByRole('button', { name: 'PDF', exact: true }).click();
  expect((await download).suggestedFilename()).toMatch(/^Factura .+\.pdf$/);

  await page.getByRole('button', { name: 'Trimite pe email' }).click();
  const recipient = `facturi.${customer.code.toLowerCase()}@example.com`;
  await page.getByLabel('Destinatar *').fill(recipient);
  await page.locator('.reason-form').getByRole('button', { name: 'Trimite', exact: true }).click();
  await expect(toast(page, 'Documentul a fost trimis.')).toBeVisible();
  await expect(page.locator('dl.facts')).toContainText(recipient);
  // In mediul din Docker, Worker-ul trimite emailul din outbox la Mailpit: subiectul cu numarul facturii si PDF-ul atasat.
  if (mailpitUrl !== undefined) {
    await expect
      .poll(async () => (await caughtEmails(recipient)).map((m) => [m.subject.startsWith('Factura '), m.attachments]), { timeout: 60_000 })
      .toContainEqual([true, 1]);
  }

  await page.getByRole('link', { name: 'Încasează numerar' }).click();
  await expect(page).toHaveURL(/\/finante\/trezorerie\/casa\/document\?.*partener=\d+.*suma=605\.00/);
});

test('Facturare recurentă: planul cu text și UM se activează, iar facturarea scadentă emite factura perioadei', async ({ page }) => {
  const customer = await newCustomer(page);
  await page.goto('/vanzari/facturare-recurenta/nou');
  await expect(page.getByRole('heading', { level: 1, name: 'Plan nou' })).toBeVisible();
  const card = page.locator('section.card').first();
  await pickPartner(page, card, customer.code, customer.name);
  await page.getByLabel('Contractul').fill(`CTR-${customer.code}`);
  await page.getByLabel('Textul liniei').fill('Mentenanță {perioada}');
  await page.getByLabel('UM', { exact: true }).selectOption({ index: 1 });
  await page.getByLabel('Preț unitar').fill('1000');
  const vat = page.getByLabel('Cota TVA');
  const standard = await vat.locator('option').filter({ hasText: /^S21/ }).first().getAttribute('value');
  await vat.selectOption(standard ?? { index: 1 });
  await expect(page.getByText('Pe perioadă: 1.000,00 RON')).toBeVisible();
  await page.getByRole('button', { name: 'Salvează' }).click();
  await expect(page).toHaveURL(/\/vanzari\/facturare-recurenta\/\d+$/);
  const planUrl = page.url();

  await page.getByRole('button', { name: 'Activează' }).click();
  await expect(toast(page, 'Planul a fost activat.')).toBeVisible();
  await expect(page.locator('.sub2').getByText('Activ', { exact: true })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toContainText('PR');

  await page.goto('/vanzari/facturare-recurenta');
  await page.getByRole('button', { name: 'Facturează planurile scadente' }).click();
  await expect(toast(page, /planuri, \d+ facturi/)).toBeVisible();

  await page.goto(planUrl);
  const invoices = page.locator('section.card', { has: page.getByRole('heading', { name: 'Facturi emise' }) });
  await expect(invoices.getByRole('row')).toHaveCount(2);
  await invoices.getByRole('link').first().click();
  await expect(page).toHaveURL(/\/vanzari\/facturi\/\d+$/);
  await expect(page.getByText('Recurentă', { exact: true }).first()).toBeVisible();
  await expect(page.getByRole('row', { name: /Mentenanță \d{2}\.\d{2}\.\d{4} – \d{2}\.\d{2}\.\d{4}/ })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Rezumatul TVA' })).toBeVisible();
});

test('Facturare în masă și e-Factura emise: previzualizarea rulează, lista problemelor se încarcă', async ({ page }) => {
  await page.goto('/vanzari/facturare-masa');
  await expect(page.getByRole('heading', { level: 1, name: 'Facturare în masă' })).toBeVisible();
  await page.getByRole('button', { name: 'Previzualizează' }).click();
  await expect(toast(page, /facturi propuse\./)).toBeVisible();
  await expect(page.getByRole('heading', { name: /Facturi propuse/ })).toBeVisible();

  await page.getByRole('navigation', { name: 'Meniul principal' }).getByRole('link', { name: 'e-Factura emise' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'e-Factura emise' })).toBeVisible();
  await expect(page.getByText('Termenul legal este de 5 zile lucrătoare de la emitere.')).toBeVisible();
});
