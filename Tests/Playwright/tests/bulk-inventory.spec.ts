import { randomUUID } from 'node:crypto';
import type { APIRequestContext, Page } from '@playwright/test';
import { test, expect, signIn } from '../fixtures/auth';

async function create(api: APIRequestContext, path: string, data: object) {
  const response = await api.post('/api/' + path, { data });
  expect(response.ok(), await response.text()).toBeTruthy();
  return response.json();
}

async function reviewTag(page: Page, tag: string, remove = false) {
  await page.getByRole('button', { name: 'Bulk edit' }).click();
  const dialog = page.getByRole('dialog');
  if (remove) {
    await dialog.getByRole('combobox', { name: 'Change' }).click();
    await page.getByRole('option', { name: 'Remove tag' }).click();
  }
  const picker = dialog.getByRole('combobox', { name: 'Tag', exact: true });
  await picker.fill(tag);
  await page.getByRole('option', { name: tag, exact: true }).click();
  await dialog.getByRole('button', { name: 'Review changes' }).click();
  return dialog;
}

test('select across pages, review tag changes, skip stale rows and retry only those rows', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const old = await create(adminApi, 'tag', { name: 'Existing-' + suffix, color: 'Blue' });
  const tag = await create(adminApi, 'tag', { name: 'New-' + suffix, color: 'Yellow' });
  const apps = [];
  for (let i = 0; i < 12; i++) {
    apps.push(await create(adminApi, 'application', { name: 'Payments-' + suffix + '-' + i, tagIds: i ? [old.id] : [tag.id] }));
  }
  const other = await create(adminApi, 'application', { name: 'Outside-' + suffix });
  const read = async (id: string) => (await adminApi.get('/api/application/' + id)).json();
  await page.goto('/applications');
  const search = page.getByRole('textbox', { name: 'Search applications' });
  await search.fill('Payments-' + suffix);
  const selectPage = page.getByRole('checkbox', { name: 'Select this page' });
  await expect(page.getByText('12 records', { exact: true })).toBeVisible();
  await selectPage.click();
  await expect(page.getByText('10 selected', { exact: true })).toBeVisible();
  await search.fill('Outside-' + suffix);
  await expect(page.getByText('Selection cleared.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Bulk edit' })).toBeDisabled();
  await search.fill('Payments-' + suffix);
  await selectPage.click();
  await page.getByRole('button', { name: 'Select all 12 matches' }).click();
  const dialog = await reviewTag(page, tag.name);
  await expect(dialog).toContainText('11 to update · 1 unchanged');
  await expect(dialog).toContainText('Already tagged');
  await dialog.getByLabel('Find in selection').fill(apps[5].name);
  await expect(dialog).toContainText('Showing 1 of 12');
  expect((await read(apps[5].id)).tagIds).toEqual([old.id]);
  const app = apps[3];
  const concurrent = await adminApi.put('/api/application/' + app.id,
    { data: { ...app, owner: 'Someone else', expectedRevision: app.revision } });
  expect(concurrent.ok(), await concurrent.text()).toBeTruthy();
  await dialog.getByRole('button', { name: 'Add tag to 11 applications' }).click();
  await expect(dialog).toContainText('10 updated · 1 unchanged · 1 skipped');
  await expect(dialog.getByRole('link', { name: apps[5].name })).toHaveAttribute('href', '/view/app/' + apps[5].id);
  expect((await read(app.id)).tagIds).toEqual([old.id]);
  await dialog.getByRole('button', { name: 'Review 1 skipped' }).click();
  await expect(dialog.getByRole('listitem')).toHaveCount(1);
  await dialog.getByRole('button', { name: 'Add tag to 1 application' }).click();
  await expect(dialog).toContainText('1 updated');
  await dialog.getByRole('button', { name: 'Done' }).click();
  await search.fill(tag.name);
  await expect(page.getByText('12 records', { exact: true })).toBeVisible();
  expect((await read(app.id)).owner).toBe('Someone else');
  expect((await read(app.id)).tagIds.sort()).toEqual([old.id, tag.id].sort());
  expect((await read(other.id)).tagIds).toEqual([]);
});

test('fill missing owners leaves existing owners intact', async ({ authenticatedPage: page, adminApi }) => {
  const prefix = 'Team-' + randomUUID().slice(0, 8);
  const kept = await create(adminApi, 'application', { name: prefix + ' A', owner: 'Existing' });
  const missing = await create(adminApi, 'application', { name: prefix + ' B' });
  await page.goto('/applications');
  await page.getByRole('textbox', { name: 'Search applications' }).fill(prefix);
  await expect(page.locator('tbody tr')).toHaveCount(2);
  await page.getByRole('checkbox', { name: 'Select this page' }).click();
  await page.getByRole('button', { name: 'Bulk edit' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: 'Change' }).click();
  await page.getByRole('option', { name: 'Fill missing owners' }).click();
  await dialog.getByLabel('Owner', { exact: true }).fill('Support');
  await dialog.getByRole('button', { name: 'Review changes' }).click();
  await expect(dialog).toContainText('Already has an owner');
  await dialog.getByRole('button', { name: 'Set owner for 1 application' }).click();
  await expect(dialog).toContainText('1 updated · 1 unchanged');
  for (const [app, owner] of [[kept, 'Existing'], [missing, 'Support']]) {
    expect((await (await adminApi.get('/api/application/' + app.id)).json()).owner).toBe(owner);
  }
});

test('remove only the chosen tag on stores and platforms, even when the row leaves the filter', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const keep = await create(adminApi, 'tag', { name: 'Keep-' + suffix, color: 'Blue' });
  const tag = await create(adminApi, 'tag', { name: 'Retire-' + suffix, color: 'Yellow' });
  const tagIds = [keep.id, tag.id];
  const environment = await create(adminApi, 'environment', { name: 'Prod-' + suffix });
  const db = await create(adminApi, 'datastore', { name: 'SQL-' + suffix, kind: 'SQL', environmentId: environment.id, tagIds });
  const host = await create(adminApi, 'platform', { displayName: 'East-' + suffix, ipAddresses: [], tagIds });
  for (const [path, label, api, id] of [['data-stores', 'data store', 'datastore', db.id], ['platforms', 'platform', 'platform', host.id]]) {
    await page.goto('/' + path);
    await page.getByRole('textbox', { name: 'Search ' + label + 's' }).fill(tag.name);
    await expect(page.locator('tbody tr')).toHaveCount(1);
    await page.locator('tbody').getByRole('checkbox').click();
    const dialog = await reviewTag(page, tag.name, true);
    await dialog.getByRole('button', { name: 'Remove tag from 1 ' + label }).click();
    await expect(dialog.getByRole('link')).toHaveAttribute('href', '/view/' + api + '/' + id);
    await dialog.getByRole('button', { name: 'Done' }).click();
    await expect(page.getByText('No ' + label + 's match your search.')).toBeVisible();
    expect((await (await adminApi.get('/api/' + api + '/' + id)).json()).tagIds).toEqual([keep.id]);
  }
});

test('read-only access does not grant bulk actions', async ({ page, adminApi, request }) => {
  const name = 'Reader-' + randomUUID().slice(0, 8);
  const role = await create(adminApi, 'role', { name, description: 'Inventory reader', permissions: ['application:read', 'tags:read'] });
  const user = { userName: name, password: 'DisposableTest123!' };
  const login = await create(adminApi, 'security/accounts', { ...user, isAdmin: false, roleIds: [role.id] });
  try {
    const session = await signIn(page, request, user);
    await page.goto('/applications');
    await expect(page.getByRole('textbox', { name: 'Search applications' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Bulk edit' })).toHaveCount(0);
    await expect(page.getByRole('checkbox', { name: 'Select this page' })).toHaveCount(0);
    const headers = { Authorization: 'Bearer ' + session.token };
    expect((await request.post('/api/inventory/bulk-edit', { headers, data: { rows: [], preview: false } })).status()).toBe(403);
  } finally {
    await adminApi.delete('/api/security/accounts/' + login.id);
    await adminApi.delete('/api/role/' + role.id);
  }
});

test('revoking update permission after preview prevents the write and preserves the reviewed record', async ({ page, adminApi, request }) => {
  const name = 'Editor-' + randomUUID().slice(0, 8);
  const read = ['application:read', 'tags:read'];
  const roleData = { name, description: 'Inventory editor', permissions: [...read, 'application:update'] };
  const role = await create(adminApi, 'role', roleData);
  const user = { userName: name, password: 'DisposableTest123!' };
  const login = await create(adminApi, 'security/accounts', { ...user, isAdmin: false, roleIds: [role.id] });
  const app = await create(adminApi, 'application', { name });
  const tag = await create(adminApi, 'tag', { name, color: 'Purple' });
  try {
    await signIn(page, request, user);
    await page.goto('/applications');
    await page.getByRole('textbox', { name: 'Search applications' }).fill(name);
    await page.getByRole('checkbox', { name: 'Select ' + app.name }).click();
    const dialog = await reviewTag(page, tag.name);
    const confirm = dialog.getByRole('button', { name: 'Add tag to 1 application' });
    await expect(confirm).toBeEnabled();
    const revoke = await adminApi.put('/api/role/' + role.id, { data: { ...roleData, permissions: read } });
    expect(revoke.ok(), await revoke.text()).toBeTruthy();
    const response = page.waitForResponse(r => r.url().endsWith('/api/Inventory/bulk-edit'));
    await confirm.click();
    expect((await response).status()).toBe(403);
    await expect(dialog.getByRole('alert')).toContainText('Nothing was saved.');
    await expect(confirm).toHaveCount(0);
    expect((await (await adminApi.get('/api/application/' + app.id)).json()).tagIds).toEqual([]);
  } finally {
    await adminApi.delete('/api/security/accounts/' + login.id);
    await adminApi.delete('/api/role/' + role.id);
  }
});

test('after losing a save response, a fresh review verifies the write without replaying it', async ({ authenticatedPage: page, adminApi }) => {
  const name = 'Delivery-' + randomUUID().slice(0, 8);
  const app = await create(adminApi, 'application', { name });
  const tag = await create(adminApi, 'tag', { name, color: 'Teal' });
  await page.goto('/applications');
  await page.getByRole('textbox', { name: 'Search applications' }).fill(name);
  await page.getByRole('checkbox', { name: 'Select ' + name }).click();
  const dialog = await reviewTag(page, tag.name);
  let writes = 0;
  await page.route('**/api/Inventory/bulk-edit', async route => {
    if (route.request().postDataJSON().preview) return route.continue();
    writes++;
    const result = await route.fetch();
    expect((await result.json()).results[0].status).toBe('Updated');
    await route.abort();
  });
  await dialog.getByRole('button', { name: 'Add tag to 1 application' }).click();
  await expect(dialog).toContainText('Save not confirmed');
  await dialog.getByRole('button', { name: 'Review latest values' }).click();
  await expect(dialog).toContainText('Already tagged');
  await expect(dialog).toContainText('No changes to save');
  await dialog.getByRole('button', { name: 'Done' }).click();
  expect(writes).toBe(1);
  expect((await (await adminApi.get('/api/application/' + app.id)).json()).tagIds).toEqual([tag.id]);
});
