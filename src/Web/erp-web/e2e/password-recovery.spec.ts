import { writeFileSync } from 'node:fs';
import { expect, test } from '@playwright/test';
import { e2eUsers } from './global-setup';
import { changedPasswordFile, failOnBlockedContent, lastEmailText, mailpitUrl, signIn, signInFirstTime } from './helpers';

const webmail = 'https://webmail.example/';

// Recuperarea parolei prin email (02.01, 11.2; R14): linkul din Mailpit, deschis de pe alt site, cât timp browserul are deja sesiunea altui utilizator.
test('linkul din email, deschis din webmail peste o sesiune activă, schimbă parola', async ({ page, browser }) => {
  test.skip(mailpitUrl === undefined, 'Cere mediul e2e din Docker (Mailpit).');
  const { userName } = e2eUsers.operator;
  const address = `${userName}@e2e.invalid`;
  const password = `Recuperat#${Date.now().toString(36)}Ab9`;

  const visitor = await browser.newPage();
  await failOnBlockedContent(visitor);
  await visitor.goto('/account/forgot');
  await visitor.locator('#Account').fill(userName);
  await visitor.locator('button[type="submit"]').click();
  await expect(visitor.getByRole('status')).toContainText('Dacă datele corespund unui cont activ');
  await visitor.close();
  await expect.poll(async () => lastEmailText(address), { timeout: 60_000 }).toContain('/account/reset#s=');
  const link = /https:\/\/\S+/.exec((await lastEmailText(address)) ?? '')?.[0] ?? '';

  await signInFirstTime(page, e2eUsers.admin.userName, e2eUsers.admin.passwordFile);
  await page.route(`${webmail}**`, (route) => route.fulfill({ contentType: 'text/html', body: `<a id="link" href="${link}">Resetare</a>` }));
  await page.goto(webmail);
  await page.locator('#link').click();

  await expect(page.getByText(`Utilizator: ${userName}`)).toBeVisible();
  expect(page.url()).not.toContain('t=');
  await page.locator('#NewPassword').fill(password);
  await page.locator('#ConfirmPassword').fill(password);
  await page.locator('form button[type="submit"].primary').click();
  await expect(page).toHaveURL(/\/account\/login\?Message=changed/);
  // Testele următoare intră cu același utilizator.
  writeFileSync(changedPasswordFile(e2eUsers.operator.passwordFile), password, 'utf8');
  await signIn(page, userName, password);
  await expect(page).toHaveURL(/\/$/);

  // Linkul folosit nu mai merge.
  await page.goto(webmail);
  await page.locator('#link').click();
  await expect(page.getByRole('heading', { name: 'Linkul nu mai este valabil' })).toBeVisible();
});
