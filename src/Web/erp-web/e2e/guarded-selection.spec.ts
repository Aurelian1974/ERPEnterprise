import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { signInFirstTime } from './helpers';

// UI-18 (R202): într-un ecran cu listă și fișă deschisă implicit, alegerea altui rând sau a modului „nou” întreabă înainte să
// piardă modificările nesalvate. Dialogul e <dialog> nativ, deci modalul și tastatura se văd numai în browser. Întrebarea unică
// la aceeași alegere cerută de două ori e probată în Vitest (useGuardedSelection.test.tsx).
test('Precizie: schimbarea fișei cu modificări nesalvate întreabă; „Rămân” păstrează, „Renunț” deschide alegerea', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/admin/config/precizie');

  const list = page.locator('section[aria-labelledby="precision-list-title"]');
  const form = page.locator('section[aria-labelledby="precision-form-title"]');
  const title = form.getByRole('heading', { level: 2 });
  const name = form.getByLabel('Denumire');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  const rows = list.locator('ul li button');

  // Fișa primei politici e deschisă implicit.
  await expect(rows.first()).toBeVisible();
  await expect(title).not.toHaveText('Politică nouă');
  const firstTitle = (await title.textContent()) ?? '';
  const savedName = await name.inputValue();

  await name.fill(`${savedName} modificat`);
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await expect(unsaved).toBeVisible();
  // Modal: restul paginii nu primește clicuri cât dialogul e deschis.
  await expect(page.locator('dialog:modal')).toHaveCount(1);
  // Escape = „Rămân”: fișa și textul rămân.
  await page.keyboard.press('Escape');
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText(firstTitle);
  await expect(name).toHaveValue(`${savedName} modificat`);

  await list.getByRole('button', { name: '+ Nouă' }).click();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(unsaved).toBeHidden();
  await expect(name).toHaveValue(`${savedName} modificat`);

  // „Renunț” deschide direct fișa nouă.
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText('Politică nouă');
  await expect(name).toHaveValue('');

  // Din fișa nouă, cu text, alegerea unui rând din tastatură întreabă; „Renunț” deschide rândul ales.
  await name.fill('De aruncat');
  await rows.first().focus();
  await page.keyboard.press('Enter');
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(unsaved).toBeHidden();
  await expect(title).toHaveText(firstTitle);
  await expect(name).toHaveValue(savedName);

  // Fără modificări, alegerea nu întreabă.
  await list.getByRole('button', { name: '+ Nouă' }).click();
  await expect(title).toHaveText('Politică nouă');
  await expect(unsaved).toBeHidden();
});

// R202, partea 2: același mecanism în Finanțe. Modelele de contare livrate sunt în orice bază, deci lista are rânduri.
test('Modele de contare: modelul nou în curs de completare nu se pierde la alegerea altui model fără confirmare', async ({ page }) => {
  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.goto('/finante/contabilitate/modele-contare');

  const list = page.getByRole('region', { name: 'Modele de contare' }).first();
  const rows = page.locator('section.card table.partner-list tbody tr');
  const unsaved = page.getByRole('dialog', { name: 'Aveți modificări nesalvate' });
  const eventType = page.getByLabel('Tipul de eveniment (numele tehnic)');
  await expect(rows.first()).toBeVisible();
  await expect(list).toBeVisible();

  // Fără modificări, modelul nou se deschide direct.
  await page.getByRole('button', { name: 'Model nou' }).click();
  await expect(unsaved).toBeHidden();
  await eventType.fill('E2eEveniment');

  // Alt model: întrebare; „Rămân” păstrează formularul și textul.
  await rows.first().click();
  await expect(unsaved).toBeVisible();
  await unsaved.getByRole('button', { name: 'Rămân' }).click();
  await expect(eventType).toHaveValue('E2eEveniment');

  // „Renunț” deschide modelul ales.
  await rows.first().click();
  await unsaved.getByRole('button', { name: 'Renunț la modificări' }).click();
  await expect(unsaved).toBeHidden();
  await expect(eventType).toBeHidden();
});
