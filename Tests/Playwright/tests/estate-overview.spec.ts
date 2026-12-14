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
  let userId: string | undefined;
  try {
    const user = { userName: `OverviewReader-${suffix}`, password: randomUUID() + 'Q!9a' };
    const response = await adminApi.post('/api/security/accounts', { data: { ...user, roleIds: [id], isAdmin: false } });
    expect(response.ok()).toBeTruthy();
    userId = (await response.json()).id;
    await signIn(page, request, user);
    const restricted: string[] = [];
    page.on('request', request => {
      const endpoint = new URL(request.url()).pathname;
      if (/^\/api\/(risk|platform|environment|externalresource|datastore|tag)$/i.test(endpoint)) restricted.push(endpoint);
    });
    await page.route(applicationList, route => route.fulfill({ json: [] }));
    await page.goto('/');
    await expect(page.getByRole('heading', { name: 'No applications to show' })).toBeVisible();
    const summary = page.getByRole('region', { name: 'Estate summary' });
    await expect(summary.getByText('No access to risks')).toBeVisible();
    await expect(summary.getByRole('link', { name: /Applications/ }).locator('.summary-value')).toHaveText('0');
    await page.getByRole('button', { name: 'Refresh dashboard' }).click();
    await expect(page.getByRole('button', { name: 'Refresh dashboard' })).toBeEnabled();
    expect(restricted).toEqual([]);
    await expect(page.getByRole('link', { name: addApplication })).toHaveCount(0);
    await expect(page.getByRole('link', { name: importInventory })).toHaveCount(0);
  } finally {
    if (userId) await adminApi.delete('/api/security/accounts/' + userId);
    await adminApi.delete('/api/role/' + id);
  }
});

test('an unavailable application list is not treated as empty', async ({ authenticatedPage: page }) => {
  await page.route(applicationList, route => route.fulfill({ status: 500, json: { error: 'Test application list unavailable' } }));
  await page.goto('/');
  await expect(page.getByText('Some dashboard information may be unavailable.', { exact: false })).toBeVisible();
  await expect(page.getByRole('heading', { name: /^No applications/ })).toHaveCount(0);
  const applications = page.getByRole('region', { name: 'Estate summary' }).getByRole('link', { name: /Applications/ });
  await expect(applications.locator('.summary-value')).toHaveText('—');
  await expect(applications).not.toContainText('0 deployed instances');
  await expect(page.getByRole('link', { name: addApplication })).toHaveCount(0);
});

test('risk counts distinguish a failed refresh from a confirmed empty response', async ({ authenticatedPage: page }) => {
  let phase: string = 'success';
  await page.route(/\/api\/risk\/?$/i, route => {
    if (phase === 'failure') return route.fulfill({ status: 503, json: { error: 'Unavailable' } });
    return route.fulfill({ json: phase === 'success'
      ? [{ id: randomUUID(), title: 'Renew supplier contract', impact: 'High', status: 'Identified' }] : [] });
  });
  await page.goto('/');
  const risk = page.getByRole('region', { name: 'Estate summary' }).getByRole('link', { name: /High risks/ });
  const refresh = page.getByRole('button', { name: 'Refresh dashboard' });
  await expect(risk.locator('.summary-value')).toHaveText('1');
  await expect(page.getByText('Renew supplier contract')).toBeVisible();
  phase = 'failure';
  await refresh.click();
  await expect(risk).toContainText('Data unavailable', { timeout: 15000 });
  await expect(risk.locator('.summary-value')).toHaveText('—');
  await expect(page.getByText('Renew supplier contract')).toHaveCount(0);
  phase = 'empty';
  await refresh.click();
  await expect(risk.locator('.summary-value')).toHaveText('0');
  await expect(risk).not.toContainText('Data unavailable');
});

test('dashboard warns while the application list retries and clears the warning on success', async ({ authenticatedPage: page }) => {
  let unavailable = true;
  await page.route(applicationList, route => route.fulfill(unavailable
    ? { status: 503, json: { error: 'Temporarily unavailable' } }
    : { json: [] }));
  const notice = page.getByText('Some dashboard information may be unavailable.', { exact: false });
  await page.goto('/');
  await expect(notice).toBeVisible({ timeout: 2500 });
  await expect(page.getByRole('heading', { name: 'No applications yet' })).toHaveCount(0);

  unavailable = false;
  await expect(page.getByRole('heading', { name: 'No applications yet' })).toBeVisible();
  await expect(notice).toHaveCount(0);
});
