import { randomUUID } from 'node:crypto';
import type { APIRequestContext } from '@playwright/test';
import { test, expect } from '../fixtures/auth';

const report = '/insights/documentation-completeness';

async function create(api: APIRequestContext, path: string, data: object) {
  const response = await api.post('/api/' + path, { data });
  expect(response.ok(), await response.text()).toBeTruthy();
  return response.json();
}

test('a filtered owner worklist focuses the field, advances in order and returns to the next result', async ({ authenticatedPage: page, adminApi }) => {
  const prefix = 'Desk-' + randomUUID().slice(0, 8);
  const apps: { id: string; name: string }[] = [];
  for (const name of ['A', 'B', 'C', 'D', 'E']) apps.push(await create(adminApi, 'application', { name: prefix + name }));
  await page.goto(report);
  const search = page.getByRole('textbox', { name: 'Search documentation gaps' });
  const query = prefix + ' owner';
  await search.fill(query);
  await expect(page.locator('tbody tr')).toHaveCount(5);
  const open = (i: number) => page.getByRole('button', { name: 'Set Owner · Open Application ' + apps[i].name });
  await open(0).click();
  const owner = page.getByRole('textbox', { name: 'Owner', exact: true });
  await expect(owner).toBeFocused();
  await owner.fill('Service desk');
  await expect(page.getByRole('button', { name: 'Owner, filled in' })).toBeVisible();
  await page.getByRole('button', { name: 'Save and close', exact: true }).click();
  await expect(page).toHaveURL(report);
  await expect(search).toHaveValue(query);
  await expect(page.locator('tbody tr')).toHaveCount(4);
  await expect(open(1)).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(owner).toBeFocused();
  await owner.fill('Operations');
  await page.getByRole('button', { name: 'Save and next' }).click();
  await expect(page).toHaveURL('/applications/' + apps[2].id);
  await expect(owner).toBeFocused();
  await expect(owner).toHaveValue('');
  await page.getByRole('button', { name: 'Back to documentation gaps' }).click();
  await expect(open(2)).toBeFocused();
  await expect(page.locator('tbody tr')).toHaveCount(3);
  expect((await (await adminApi.get('/api/application/' + apps[1].id)).json()).owner).toBe('Operations');
  await search.fill('not-a-match-' + prefix);
  await expect(page.getByText('No documentation gaps match your search.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear search' }).click();
  await expect(search).toHaveValue('');
});

test('deployment gaps have human labels, separate field shortcuts and a return path on narrow screens', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const app = await create(adminApi, 'application', { name: 'Payroll-' + suffix });
  const platform = await create(adminApi, 'platform', { displayName: 'Live Kubernetes-' + suffix, ipAddresses: [] });
  const environment = await create(adminApi, 'environment', { name: 'Production-' + suffix });
  const instance = await create(adminApi, 'application/' + app.id + '/instances', {
    environmentId: environment.id, platformId: platform.id
  });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(report);
  const query = 'production ' + suffix;
  const field = page.getByRole('textbox', { name: 'Search documentation gaps' });
  await field.fill(query);
  const row = page.locator('tbody tr');
  await expect(row).toHaveCount(1);
  await expect(row).toContainText(environment.name + ' · ' + platform.displayName);
  await expect(row.getByRole('cell').first()).toHaveText(new RegExp(app.name + '$'));
  await expect(row).toContainText('Fix 4 fields');
  await expect(row.getByRole('button', { name: /Open Instance/ })).toBeInViewport();
  await row.getByRole('button', { name: /Health URI is not set/ }).click();
  await expect(page).toHaveURL('/applications/' + app.id + '/instances/' + instance.id);
  await expect(page.getByRole('textbox', { name: 'Health URI' })).toBeFocused();
  await page.getByRole('button', { name: 'Version', exact: true }).click();
  const version = page.getByRole('textbox', { name: 'Version', exact: true });
  await expect(version).toBeFocused();
  await version.fill('3');
  await page.getByRole('button', { name: 'Save and close', exact: true }).click();
  await expect(field).toHaveValue(query);
  await expect(row).toContainText('Fix 3 fields');
  await expect(row.getByRole('button', { name: /Open Instance/ })).toBeFocused();
  expect(await page.locator('.q-table__middle').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
});

test('view and edit both respect the starting applications list and its sort', async ({ authenticatedPage: page, adminApi }) => {
  const prefix = 'Filtered-' + randomUUID().slice(0, 8);
  const a = await create(adminApi, 'application', { name: prefix + ' Alpha' });
  const b = await create(adminApi, 'application', { name: prefix + ' Bravo' });
  await create(adminApi, 'application', { name: 'Outside-' + prefix.slice(-8) });
  await page.goto('/applications');
  const field = page.getByRole('textbox', { name: 'Search applications' });
  await field.fill(a.name);
  await expect(page.locator('tbody tr')).toHaveCount(1);
  const edit = (name: string) => page.getByRole('button', { name: 'Edit application ' + name });
  await page.getByRole('link', { name: 'View application ' + a.name }).click();
  await page.getByRole('link', { name: 'Back to applications' }).click();
  await expect(field).toHaveValue(a.name);
  await edit(a.name).click();
  await expect(page.getByRole('button', { name: 'Next application' })).toBeDisabled();
  await expect(page.getByRole('button', { name: 'Previous application' })).toBeDisabled();
  await page.getByRole('button', { name: 'Go back' }).click();
  await field.fill(prefix);
  const header = page.getByRole('columnheader', { name: /Name/ });
  await header.click();
  await header.click();
  await expect(page.locator('tbody tr').first()).toContainText(b.name);
  await edit(b.name).click();
  await page.getByRole('button', { name: 'Next application' }).click();
  await expect(page).toHaveURL('/applications/' + a.id);
  await expect(page.getByRole('button', { name: 'Next application' })).toBeDisabled();
  await page.getByRole('button', { name: 'Previous application' }).click();
  await expect(page).toHaveURL('/applications/' + b.id);
});

test('blank names are caught in the form before any request', async ({ authenticatedPage: page }) => {
  await page.goto('/applications');
  await page.getByRole('button', { name: 'Create Application', exact: true }).click();
  let attempts = 0;
  page.on('request', request => { if (/\/api\/application$/i.test(request.url()) && request.method() === 'POST') attempts++; });
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name', { exact: true }).fill('  ');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  await expect(dialog.getByText('Enter an application name', { exact: true })).toBeVisible();
  await expect(dialog.getByLabel('Name', { exact: true })).toBeFocused();
  expect(attempts).toBe(0);
});

test('keyboard users can inspect a warning, jump to a deployment field and return to the trigger', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const app = await create(adminApi, 'application', { name: 'Menus-' + suffix, description: 'Complete', version: '2', framework: 'Vue' });
  const environment = await create(adminApi, 'environment', { name: 'Production-' + suffix });
  const platform = await create(adminApi, 'platform', { displayName: 'Cluster-' + suffix, ipAddresses: [] });
  const instance = await create(adminApi, 'application/' + app.id + '/instances', {
    environmentId: environment.id, platformId: platform.id
  });
  await page.goto('/applications');
  const search = page.getByRole('textbox', { name: 'Search applications' });
  await search.fill(app.name);
  const warning = page.getByRole('button', { name: 'Application documentation completeness for ' + app.name });
  await expect(warning).toHaveText(/4 required · 1 recommended/);
  await warning.focus();
  await page.keyboard.press('Enter');
  const menu = page.getByRole('dialog', { name: 'Documentation for ' + app.name });
  await expect(menu).toContainText(environment.name + ' · ' + platform.displayName);
  await page.keyboard.press('Escape');
  await expect(warning).toBeFocused();
  await page.keyboard.press('Enter');
  await menu.getByRole('button', { name: 'Version is not set' }).press('Enter');
  await expect(page).toHaveURL('/applications/' + app.id + '/instances/' + instance.id);
  const version = page.getByRole('textbox', { name: 'Version', exact: true });
  await expect(version).toBeFocused();
  await version.fill('3.1');
  await page.getByRole('button', { name: 'Save and close' }).click();
  await expect(search).toHaveValue(app.name);
  await expect(warning).toHaveText(/3 required · 1 recommended/);
  await expect(warning).toBeFocused();
});
