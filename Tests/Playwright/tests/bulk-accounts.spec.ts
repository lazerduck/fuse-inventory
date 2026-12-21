import { randomUUID } from 'node:crypto';
import type { APIRequestContext } from '@playwright/test';
import { test, expect, signIn } from '../fixtures/auth';

type Grant = { id?: string, database: string, privileges: string[] };
type Account = {
  id: string, userName: string, targetId: string, updatedAt: string, grants: Grant[],
  secretBinding: { kind: string, plainReference?: string }
};

async function create(api: APIRequestContext, path: string, data: object) {
  const response = await api.post('/api/' + path, { data });
  expect(response.ok(), await response.text()).toBeTruthy();
  return response.json();
}

async function setup(api: APIRequestContext) {
  const name = 'Orders-' + randomUUID().slice(0, 8);
  const env = await create(api, 'environment', { name: 'Test-' + name });
  const other = await create(api, 'environment', { name: 'Stage-' + name });
  const db = await create(api, 'datastore', { name, environmentId: env.id, kind: 'SQL Server' });
  const second = await create(api, 'datastore', { name, environmentId: other.id, kind: 'SQL Server' });
  async function accounts(): Promise<Account[]> {
    return (await (await api.get('/api/account')).json()).filter((a: Account) => [db.id, second.id].includes(a.targetId));
  }
  async function add(userName: string, grants: Grant[], reference?: string): Promise<Account> {
    return create(api, 'account', {
      userName, grants, targetId: db.id, targetKind: 'DataStore', authKind: 'UserPassword',
      secretBinding: reference ? { kind: 'PlainReference', plainReference: reference } : { kind: 'None' }
    });
  }
  async function cleanup() {
    for (const a of await accounts()) await api.delete('/api/account/' + a.id);
    for (const store of [db, second]) await api.delete('/api/datastore/' + store.id);
    for (const environment of [env, other]) await api.delete('/api/environment/' + environment.id);
  }
  return { db, second, env, other, add, accounts, cleanup };
}

test('create reviews two environments, skips a duplicate and safely retries after a lost save response', async ({ authenticatedPage: page, adminApi }) => {
  const { db, second, env, other, add, accounts, cleanup } = await setup(adminApi);
  try {
    const original = await add('reader', [], 'original/reference');
    await page.goto('/accounts');
    await page.getByRole('button', { name: 'Create multiple', exact: true }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Usernames', { exact: true }).fill('reader\tdata/reader\nwriter');
    await dialog.getByRole('combobox', { name: 'Targets' }).click();
    for (const environment of [env, other]) {
      await page.getByRole('option').filter({ hasText: environment.name }).click();
    }
    await page.keyboard.press('Escape');
    await expect(dialog).toContainText('4 accounts to review');
    await dialog.getByRole('button', { name: 'Review accounts' }).click();
    const save = dialog.getByRole('button', { name: 'Create 3 accounts' });
    await expect(save).toBeDisabled();
    await expect(dialog).not.toContainText('Saved in Fuse');
    expect(await accounts()).toEqual([original]);
    await dialog.getByRole('checkbox', { name: 'Skip 1 duplicate' }).click();
    await dialog.getByRole('button', { name: 'Edit writer on ' + db.name + ' — ' + other.name }).click();
    await dialog.getByLabel('Username', { exact: true }).fill('stage_writer');
    await dialog.getByRole('button', { name: 'Update review' }).click();
    await expect(save).toBeEnabled();

    // The server commits, but the first response never reaches the client.
    await page.route('**/api/Account/bulk', async route => {
      const response = await route.fetch();
      expect((await response.json()).applied).toBe(true);
      await route.abort();
    }, { times: 1 });
    await save.click();
    await expect(dialog).toContainText('retry these same changes');
    await save.click();
    await expect(dialog.getByRole('button', { name: 'Done' })).toBeVisible();
    const saved = await accounts();
    expect(saved).toHaveLength(4);
    expect(saved.find(a => a.id === original.id)).toEqual(original);
    expect(saved.find(a => a.targetId !== db.id && a.userName === 'reader')?.secretBinding.plainReference).toBe('data/reader');
    expect(saved.find(a => a.userName === 'stage_writer')?.targetId).toBe(second.id);
    await dialog.getByRole('button', { name: 'Done' }).click();
    await expect(page.getByText('stage_writer', { exact: true })).toBeVisible();
  } finally { await cleanup(); }
});

test('grant review shows the exact additions and preserves existing IDs and privileges on a phone', async ({ authenticatedPage: page, adminApi }) => {
  const { env, add, accounts, cleanup } = await setup(adminApi);
  try {
    const reader = await add('reader', [{ database: 'Orders', privileges: ['Select'] }]);
    const writer = await add('writer', [{ database: 'Orders', privileges: ['Insert'] }]);
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto('/accounts');
    await page.getByRole('button', { name: 'Add grants', exact: true }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('combobox', { name: 'Target' }).click();
    await page.getByRole('option').filter({ hasText: env.name }).click();
    await dialog.getByRole('checkbox', { name: 'Select all' }).click();
    await dialog.getByRole('button', { name: 'Choose grants' }).click();
    await expect(dialog.getByLabel(/Schema/)).toHaveCount(0);
    await dialog.getByLabel('Databases', { exact: true }).fill('Orders');
    await dialog.getByRole('checkbox', { name: 'Select', exact: true }).click();
    await dialog.getByRole('button', { name: 'Review grants' }).click();
    await expect(dialog).toContainText('Already has all requested privileges');
    await expect(dialog).toContainText('Add Select on Orders');
    expect(await dialog.locator('.batch-body').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
    expect(await accounts()).toEqual([reader, writer]);
    await dialog.getByRole('button', { name: 'Add grants to 1 account' }).click();
    await expect(dialog).toContainText('1 account updated');
    const result = await accounts();
    expect(result.find(a => a.id === reader.id)).toEqual(reader);
    const updated = result.find(a => a.id === writer.id)!;
    expect(updated.grants).toHaveLength(1);
    expect(updated.grants[0].id).toBe(writer.grants[0].id);
    expect(updated.grants[0].privileges.sort()).toEqual(['Insert', 'Select']);
  } finally { await cleanup(); }
});

test('clone uses the saved account, keeps the grants and requires an explicit secret choice', async ({ authenticatedPage: page, adminApi }) => {
  const { other, add, accounts, cleanup } = await setup(adminApi);
  try {
    const original = await add('reporter', [{ database: 'Orders', privileges: ['Select'] }], 'prod/reporter');
    await page.goto('/accounts/' + original.id + '/edit');
    await page.getByLabel('Username', { exact: true }).fill('unsaved');
    await page.getByRole('button', { name: 'Clone across environments' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Only the saved settings will be copied');
    await dialog.getByRole('checkbox', { name: other.name }).click();
    await dialog.getByRole('button', { name: 'Review 1 copy' }).click();
    await expect(dialog).toContainText('No secret reference');
    await expect(dialog).not.toContainText('prod/reporter');
    expect(await accounts()).toEqual([original]);
    await dialog.getByRole('button', { name: 'Edit reporter', exact: false }).click();
    await dialog.getByLabel('Secret type', { exact: true }).click();
    await page.getByRole('option', { name: 'Plain reference' }).click();
    await dialog.getByLabel('Secret reference', { exact: true }).fill('stage/reporter');
    await dialog.getByRole('button', { name: 'Update review' }).click();
    await expect(dialog).toContainText('stage/reporter');
    await dialog.getByRole('button', { name: 'Create 1 account' }).click();
    await dialog.getByRole('button', { name: 'Done' }).click();
    await expect(page.getByLabel('Username', { exact: true })).toHaveValue('unsaved');
    const saved = await accounts();
    expect(saved.find(a => a.id === original.id)).toEqual(original);
    const copy = saved.find(a => a.id !== original.id)!;
    expect(copy.userName).toBe('reporter');
    expect(copy.grants[0].id).not.toEqual(original.grants[0].id);
    expect(copy.grants[0].privileges).toEqual(['Select']);
    expect(copy.secretBinding.plainReference).toBe('stage/reporter');
  } finally { await cleanup(); }
});

test('read-only users cannot open or submit account batches', async ({ page, request, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const role = await create(adminApi, 'role', { name: 'Reader-' + suffix, description: 'Read-only account test', permissions: ['accounts:read'] });
  const user = { userName: 'Reader-' + suffix, password: 'DisposableTest123!' };
  const account = await create(adminApi, 'security/accounts', { ...user, isAdmin: false, roleIds: [role.id] });
  try {
    const session = await signIn(page, request, user);
    await page.goto('/accounts');
    await expect(page.getByRole('button', { name: 'Create multiple' })).toBeDisabled();
    await expect(page.getByRole('button', { name: 'Add grants' })).toHaveCount(0);
    const headers = { Authorization: 'Bearer ' + session.token };
    for (const path of ['bulk', 'bulk-grants']) {
      expect((await request.post('/api/account/' + path, { headers, data: { preview: false } })).status()).toBe(403);
    }
  } finally {
    await adminApi.delete('/api/security/accounts/' + account.id);
    await adminApi.delete('/api/role/' + role.id);
  }
});

test('a concurrent edit blocks the whole grant batch and refreshing keeps the draft', async ({ authenticatedPage: page, adminApi }) => {
  const { env, add, accounts, cleanup } = await setup(adminApi);
  try {
    const first = await add('first', []);
    const second = await add('second', []);
    await page.goto('/accounts');
    await page.getByRole('button', { name: 'Add grants', exact: true }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByRole('combobox', { name: 'Target' }).click();
    await page.getByRole('option').filter({ hasText: env.name }).click();
    await dialog.getByRole('checkbox', { name: 'Select all' }).click();
    const choose = dialog.getByRole('button', { name: 'Choose grants' });
    await choose.click();
    await dialog.getByLabel('Databases', { exact: true }).fill('Orders');
    await dialog.getByRole('checkbox', { name: 'Select', exact: true }).click();
    const review = dialog.getByRole('button', { name: 'Review grants' });
    await review.click();
    const save = dialog.getByRole('button', { name: 'Add grants to 2 accounts' });
    await expect(save).toBeEnabled();
    await create(adminApi, 'account/' + second.id + '/grant', { database: 'Reporting', privileges: ['Update'] });
    await save.click();
    await expect(dialog).toContainText('This account changed');
    expect((await accounts()).find(a => a.id === first.id)!.grants).toEqual([]);
    await dialog.getByRole('button', { name: 'Refresh accounts' }).click();
    await choose.click();
    await expect(dialog.getByLabel('Databases', { exact: true })).toHaveValue('Orders');
    await review.click();
    await save.click();
    await expect(dialog).toContainText('2 accounts updated');
    const saved = await accounts();
    expect(saved.find(a => a.id === first.id)!.grants).toHaveLength(1);
    expect(saved.find(a => a.id === second.id)!.grants).toHaveLength(2);
  } finally { await cleanup(); }
});

test('the accounts list carries one target into grants and explains a mixed selection', async ({ authenticatedPage: page, adminApi }) => {
  const { db, second, env, add, accounts, cleanup } = await setup(adminApi);
  try {
    const chosen = await add('selected-reader', []);
    await add('leave-alone', []);
    await create(adminApi, 'account', {
      userName: 'other-target', grants: [], targetId: second.id, targetKind: 'DataStore',
      authKind: 'UserPassword', secretBinding: { kind: 'None' }
    });
    await page.goto('/accounts');
    await page.getByRole('textbox', { name: 'Search accounts' }).fill(db.name);
    await expect(page.locator('tbody tr')).toHaveCount(3);
    const other = page.getByRole('checkbox', { name: /Select other-target/ });
    await page.getByRole('checkbox', { name: /Select selected-reader/ }).click();
    await other.click();
    await expect(page.getByText(/selection spans multiple targets/)).toBeVisible();
    await expect(page.getByRole('button', { name: 'Add grants (2)' })).toBeDisabled();
    await other.click();
    await page.getByRole('button', { name: 'Add grants (1)' }).click();
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText(env.name);
    await expect(dialog.getByRole('paragraph').filter({ hasText: 'selected-reader' })).toBeVisible();
    await expect(dialog.getByText('leave-alone', { exact: true })).not.toBeVisible();
    await dialog.getByLabel('Databases', { exact: true }).fill('Orders');
    await dialog.getByRole('checkbox', { name: 'Select', exact: true }).click();
    await dialog.getByRole('button', { name: 'Review grants' }).click();
    await dialog.getByRole('button', { name: 'Add grants to 1 account' }).click();
    await expect(dialog).toContainText('1 account updated');
    await dialog.getByRole('button', { name: 'Done' }).click();
    await expect(page.getByRole('button', { name: 'Add grants', exact: true })).toBeEnabled();
    expect((await accounts()).filter(a => a.grants.length).map(a => a.id)).toEqual([chosen.id]);
  } finally { await cleanup(); }
});

test('filtering an account preview explains how many records will be created', async ({ authenticatedPage: page, adminApi }) => {
  const { env, cleanup } = await setup(adminApi);
  try {
    await page.goto('/accounts');
    await page.getByRole('button', { name: 'Create multiple', exact: true }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByLabel('Usernames', { exact: true }).fill(Array.from({ length: 100 }, (_, n) => 'batch-' + n).join('\n'));
    await dialog.getByRole('combobox', { name: 'Targets' }).click();
    await page.getByRole('option').filter({ hasText: env.name }).click();
    await page.keyboard.press('Escape');
    await dialog.getByRole('button', { name: 'Review accounts' }).click();
    await dialog.getByLabel('Find by account or target').fill('batch-77');
    await expect(dialog.getByRole('article')).toHaveCount(1);
    await expect(dialog).toContainText('Showing 1 of 100. All 100 accounts will be created.');
    await expect(dialog.getByRole('button', { name: 'Create 100 accounts' })).toBeEnabled();
    await dialog.getByRole('button', { name: 'Show all' }).click();
    await expect(dialog.getByRole('article')).toHaveCount(100);
  } finally { await cleanup(); }
});
