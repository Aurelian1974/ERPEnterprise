import { expect, test, type Page } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';
import { company } from './purchasing-fixture';

// UI-18 (R236-7): Nucleul, în browser: rândul rămas marcat într-un tabel Syncfusion se redeschide la al doilea clic, nodul arborelui revine
// după „Rămân”, iar a doua salvare a aceleiași fișe nu e refuzată. Numai aici se vede selecția reală a tabelului și a arborelui.

test.beforeEach(async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.addInitScript({ content: `localStorage.setItem('erp.companyId', '${company}');` });
});

const dialog = (page: Page) => page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
const activeNode = (page: Page) => page.locator('.e-treeview li.e-list-item.e-active > .e-text-content .tree-name');

test('Persoanele de contact ale firmei: rândul marcat se redeschide după „Rămân”, după „Anulează” și după salvare', async ({ page }) => {
  const suffix = Date.now().toString(36).toUpperCase();
  const [first, second] = [`Contact A ${suffix}`, `Contact B ${suffix}`];
  await page.goto(`/admin/firme?nod=c-${company}`);
  await page.getByRole('tab', { name: 'Persoane de contact' }).click();
  const form = page.getByRole('form', { name: 'Persoană de contact' });
  const name = page.locator('#contact-name');
  const role = page.locator('#contact-role');
  const row = (text: string) => page.locator('.e-grid .e-row').filter({ hasText: text });
  for (const person of [first, second]) {
    await page.getByRole('button', { name: '+ Persoană de contact' }).click();
    await name.fill(person);
    await page.locator('#contact-phone').fill('0721000000');
    await form.getByRole('button', { name: 'Salvează' }).click();
    await expect(row(person)).toBeVisible();
    await expect(form).toBeHidden();
  }

  await row(first).click();
  await expect(name).toHaveValue(first);
  await role.fill('Director');

  // Alt rând: întreabă; „Rămân” păstrează formularul, deși tabelul a marcat rândul nou.
  await row(second).click();
  await dialog(page).getByRole('button', { name: 'Rămân' }).click();
  await expect(name).toHaveValue(first);
  await expect(role).toHaveValue('Director');

  // Același rând încă o dată: întreabă din nou, iar „Renunț” îl deschide.
  await row(second).click();
  await dialog(page).getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(name).toHaveValue(second);
  await expect(role).toHaveValue('');

  // „Anulează” nu întreabă, iar rândul rămas marcat se redeschide.
  await role.fill('Nesalvat');
  await form.getByRole('button', { name: 'Anulează' }).click();
  await expect(dialog(page)).toBeHidden();
  await expect(form).toBeHidden();
  await row(second).click();
  await expect(role).toHaveValue('');

  // Două salvări la rând ale aceluiași rând: a doua pleacă de la versiunea primită la prima.
  for (const value of ['Contabil', 'Administrator']) {
    await role.fill(value);
    await form.getByRole('button', { name: 'Salvează' }).click();
    await expect(form).toBeHidden();
    await expect(row(second)).toContainText(value);
    await row(second).click();
    await expect(role).toHaveValue(value);
  }
  await expect(page.getByRole('alert')).toHaveCount(0);
});

test('Arborele firmelor: „Rămân” readuce nodul fișei, „Renunț” deschide nodul ales, iar grupul se salvează de două ori la rând', async ({ page }) => {
  const suffix = Date.now().toString(36).toUpperCase().slice(-5);
  const [otherName, group] = [`Alt grup ${suffix}`, `Grup garda ${suffix}`];
  await page.goto('/admin/firme');
  for (const [code, name] of [
    [`A${suffix}`, otherName],
    [`G${suffix}`, group],
  ] as const) {
    await page.getByRole('button', { name: '+ Grup' }).click();
    await expect(page.getByRole('heading', { level: 2, name: 'Grup nou' })).toBeVisible();
    await page.locator('#f-code').fill(code);
    await page.locator('#f-name').fill(name);
    await page.getByRole('button', { name: 'Salvează' }).click();
    await expect(page).toHaveURL(/nod=g-\d+/);
    await expect(activeNode(page)).toHaveText(name);
  }

  // A doua și a treia salvare a aceleiași fișe.
  for (const name of [`${group} doi`, `${group} trei`]) {
    await page.locator('#f-name').fill(name);
    await page.getByRole('button', { name: 'Salvează' }).click();
    await expect(activeNode(page)).toHaveText(name);
  }
  await expect(page.getByRole('alert')).toHaveCount(0);

  await page.locator('#f-name').fill('Nesalvat');
  const other = page.locator('.e-treeview .tree-name').filter({ hasText: otherName });
  await other.click();
  await dialog(page).getByRole('button', { name: 'Rămân' }).click();
  await expect(activeNode(page)).toHaveText(`${group} trei`);
  await expect(page.locator('#f-name')).toHaveValue('Nesalvat');

  await other.click();
  await dialog(page).getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(activeNode(page)).toHaveText(otherName);
  await expect(page.locator('#f-name')).toHaveValue(otherName);

  // Cu un nod nou în formular nu rămâne marcat cel dinainte, iar un clic pe el îl redeschide.
  await page.getByRole('button', { name: '+ Grup' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Grup nou' })).toBeVisible();
  await expect(activeNode(page)).toHaveCount(0);
  await other.click();
  await expect(activeNode(page)).toHaveText(otherName);
  await expect(page.locator('#f-name')).toHaveValue(otherName);
});
