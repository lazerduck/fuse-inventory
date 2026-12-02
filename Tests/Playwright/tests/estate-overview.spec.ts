import { randomUUID } from 'node:crypto';
import { test, expect, signIn } from '../fixtures/auth';

const applicationList = /\/api\/Application\/?$/i;
const addApplication = 'Add an application';
const importInventory = 'Import inventory';

test('an empty estate offers the existing application form and returns to the normal dashboard', async ({ authenticatedPage: page, adminApi }) => {
  await page.route(applicationList, route => route.request().method() === 'GET' ? route.fulfill({ json: [] }) : route.continue());
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'No applications yet' })).toBeVisible();
  await expect(page.getByRole('link', { name: importInventory })).toHaveAttribute('href', '/config');

  await page.setViewportSize({ width: 375, height: 812 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  await page.getByRole('link', { name: addApplication }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await dialog.getByLabel(/^Name\*?$/).fill(`Overview check ${randomUUID().slice(0, 8)}`);
  const saved = page.waitForResponse(response =>
    applicationList.test(response.url()) && response.request().method() === 'POST');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  const response = await saved;
  expect(response.ok(), await response.text()).toBeTruthy();
  const { id } = await response.json();
  try {
    await expect(page).toHaveURL(new RegExp(`/applications/${id}$`));
    await page.unroute(applicationList);
    await page.goto('/');
    await expect(page.getByRole('region', { name: 'Estate summary' })
      .getByRole('link', { name: /Applications/ }).locator('.summary-value')).toHaveText(/^[1-9]\d*$/);
    await expect(page.getByRole('heading', { name: 'No applications yet' })).toHaveCount(0);
  } finally {
    await adminApi.delete(`/api/application/${id}`);
  }
});

test('an empty application list has no write actions for a reader', async ({ page, request, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const roleResponse = await adminApi.post('/api/role', { data: { name: `Overview reader ${suffix}`, description: 'Read-only Estate overview regression role', permissions: ['application:read'] } });
  expect(roleResponse.ok(), await roleResponse.text()).toBeTruthy();
  const { id } = await roleResponse.json();
  const user = { userName: `OverviewReader-${suffix}`, password: 'DisposableTest123!' };
  expect((await adminApi.post('/api/security/accounts', { data: { ...user, roleIds: [id], isAdmin: false } })).ok()).toBeTruthy();
  await signIn(page, request, user);
  await page.route(applicationList, route => route.fulfill({ json: [] }));
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'No applications to show' })).toBeVisible();
  await expect(page.getByRole('link', { name: addApplication })).toHaveCount(0);
  await expect(page.getByRole('link', { name: importInventory })).toHaveCount(0);
});

test('an unavailable application list is not treated as empty', async ({ authenticatedPage: page }) => {
  await page.route(applicationList, route => route.fulfill({ status: 500, json: { error: 'Test application list unavailable' } }));
  await page.goto('/');
  await expect(page.getByText('Some dashboard information may be unavailable.', { exact: false })).toBeVisible();
  await expect(page.getByRole('heading', { name: /^No applications/ })).toHaveCount(0);
  await expect(page.getByRole('link', { name: addApplication })).toHaveCount(0);
});
