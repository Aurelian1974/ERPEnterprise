import { readFileSync } from 'node:fs';
import { expect, test } from '@playwright/test';
import { e2eUser, passwordFile } from './global-setup';
import { changedPasswordFile, signIn, signInFirstTime, totp, totpStep } from './helpers';

// Autentificarea in doi pasi din „Contul meu” (02.01, 11.2; R95): activarea, codul acceptat o singura data si dezactivarea cu parola si cod.
// Utilizatorul e2e.operator e cont de sistem fara 2FA obligatoriu; la sfarsit ramane fara 2FA, ca inainte.
test('codul din aplicație merge o singură dată, iar dezactivarea cere parola și codul', async ({ page }) => {
  await signInFirstTime(page, e2eUser, passwordFile);
  const password = readFileSync(changedPasswordFile(passwordFile), 'utf8').trim();

  await page.goto('/cont/2fa');
  const sharedKey = await page.locator('form code').innerText();
  // Fiecare cod e al unui interval mai nou decat cel folosit inainte; serverul accepta doua intervale in avans.
  let step = totpStep();
  const nextStep = () => (step = Math.max(step + 1, totpStep()));

  await page.getByLabel('Parola contului').fill(password);
  await page.getByLabel('Cod din aplicație').fill(totp(sharedKey, step));
  await page.getByRole('button', { name: 'Verifică și activează' }).click();
  await page.getByRole('button', { name: 'Am salvat codurile' }).click();
  await expect(page.getByText('Activă', { exact: true })).toBeVisible();

  await page.getByRole('button', { name: 'Meniul utilizatorului' }).click();
  await page.getByRole('menuitem', { name: 'Ieșire' }).click();
  await expect(page).toHaveURL(/\/account\/login\?Message=signedout/);
  await signIn(page, e2eUser, password);
  await expect(page).toHaveURL(/\/account\/login-2fa/);
  await page.locator('#Code').fill(totp(sharedKey, step));
  await page.locator('form button[type="submit"].primary').click();
  await expect(page.getByRole('alert')).toContainText('Codul a fost deja folosit');
  await page.locator('#Code').fill(totp(sharedKey, nextStep()));
  await page.locator('form button[type="submit"].primary').click();
  await expect(page).toHaveURL(/\/$/);

  await page.goto('/cont/2fa');
  page.on('dialog', (dialog) => void dialog.accept());
  const disable = page.locator('form').filter({ has: page.getByRole('button', { name: 'Dezactivează 2FA' }) });
  await disable.getByLabel('Parola contului').fill(password);
  await disable.getByLabel('Cod din aplicație').fill(totp(sharedKey, step));
  await disable.getByRole('button', { name: 'Dezactivează 2FA' }).click();
  await expect(disable.getByText(/Codul a fost deja folosit/)).toBeVisible();

  await disable.getByLabel('Parola contului').fill(password);
  await disable.getByLabel('Cod din aplicație').fill(totp(sharedKey, nextStep()));
  await disable.getByRole('button', { name: 'Dezactivează 2FA' }).click();
  await expect(page.getByText('Inactivă', { exact: true })).toBeVisible();
});
