import { test, expect, signIn } from '../fixtures/auth';
import { randomUUID } from 'node:crypto';
for (const [name, permissions, canCreate, canUpdate, canDelete] of [
  ['read-only', ['tags:read'], false, false, false],
  ['creator', ['tags:read', 'tags:create'], true, false, false],
  ['editor', ['tags:read', 'tags:update'], false, true, false],
  ['deleter', ['tags:read', 'tags:delete'], false, false, true],
  ['unrelated', ['tags:read', 'application:update'], false, false, false],
] as const) {
  test(`real role: ${name}`, async ({ page, request, adminApi }) => {
    const suffix = randomUUID().slice(0, 8);
    const roleResponse = await adminApi.post('/api/role', { data: { name: `${name}-${suffix}`, description: 'UI regression role', permissions } });
    expect(roleResponse.ok(), await roleResponse.text()).toBeTruthy();
    const role = await roleResponse.json();
    const user = { userName: `User-${suffix}`, password: 'DisposableTest123!' };
    const created = await adminApi.post('/api/security/accounts', { data: { ...user, isAdmin: false, roleIds: [role.id] } });
    expect(created.ok(), await created.text()).toBeTruthy();
    const tagResponse = await adminApi.post('/api/tag', { data: { name: `Role tag-${suffix}` } });
    expect(tagResponse.ok()).toBeTruthy();
    const tag = await tagResponse.json();
    const session = await signIn(page, request, user);
    await page.goto('/tags');
    await page.getByPlaceholder('Search...').fill(`Role tag-${suffix}`);
    const create = page.getByRole('button', { name: 'Create Tag', exact: true });
    if (canCreate) await expect(create).toBeEnabled(); else await expect(create).toBeDisabled();
    const row = page.getByRole('row').filter({ hasText: `Role tag-${suffix}` });
    await expect(row).toBeVisible();
    if (canUpdate) await expect(row.getByRole('button', { name: /^Edit / })).toBeEnabled(); else await expect(row.getByRole('button', { name: /^Edit / })).toBeDisabled();
    if (canDelete) await expect(row.getByRole('button', { name: /^Delete / })).toBeEnabled(); else await expect(row.getByRole('button', { name: /^Delete / })).toBeDisabled();
    const headers = { Authorization: `Bearer ${session.token}` };
    expect((await request.get('/api/tag', { headers })).status()).toBe(200);
    if (!canCreate) expect((await request.post('/api/tag', { headers, data: { name: 'Forbidden' } })).status()).toBe(403);
    if (!canUpdate) expect((await request.put(`/api/tag/${tag.id}`, { headers, data: { name: 'Forbidden' } })).status()).toBe(403);
    if (!canDelete) expect((await request.delete(`/api/tag/${tag.id}`, { headers })).status()).toBe(403);
  });
}

// UI-002 regression: own permissions are available without reading role definitions.
test('UI-002: a tag reader can view tags without administrative role-read permission', async ({ page, request, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const roleResponse = await adminApi.post('/api/role', { data: { name: `Minimal-${suffix}`, description: 'Minimal tag reader', permissions: ['tags:read'] } });
  expect(roleResponse.ok()).toBeTruthy();
  const role = await roleResponse.json();
  const user = { userName: `Minimal-${suffix}`, password: 'DisposableTest123!' };
  expect((await adminApi.post('/api/security/accounts', { data: { ...user, roleIds: [role.id], isAdmin: false } })).ok()).toBeTruthy();
  const session = await signIn(page, request, user);
  expect((await request.get('/api/tag', { headers: { Authorization: `Bearer ${session.token}` } })).status()).toBe(200);
  await page.goto('/tags');
  await expect(page.getByRole('heading', { name: 'Tags', exact: true })).toBeVisible();
  expect((await request.get('/api/role', { headers: { Authorization: `Bearer ${session.token}` } })).status()).toBe(403);
  expect((await request.get(`/api/role/${role.id}`, { headers: { Authorization: `Bearer ${session.token}` } })).status()).toBe(403);
  await expect(page.getByRole('table')).toBeVisible();
});
test('server revocation rejects an open create form and refresh updates controls', async ({ page, request, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const roleData = { name: `Revoked-${suffix}`, description: 'Revocation regression', permissions: ['tags:read', 'tags:create'] };
  const roleResponse = await adminApi.post('/api/role', { data: roleData });
  expect(roleResponse.ok()).toBeTruthy();
  const role = await roleResponse.json();
  const user = { userName: `Revoked-${suffix}`, password: 'DisposableTest123!' };
  expect((await adminApi.post('/api/security/accounts', { data: { ...user, roleIds: [role.id], isAdmin: false } })).ok()).toBeTruthy();
  await signIn(page, request, user);
  await page.goto('/tags');
  await page.getByRole('button', { name: 'Create Tag', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name', { exact: true }).fill(`Forbidden-${suffix}`);
  expect((await adminApi.put(`/api/role/${role.id}`, { data: { ...roleData, permissions: ['tags:read'] } })).ok()).toBeTruthy();
  const responsePromise = page.waitForResponse(response => response.url().endsWith('/api/Tag') && response.request().method() === 'POST');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  expect((await responsePromise).status()).toBe(403);
  await expect(dialog).toBeVisible();
  expect((await (await adminApi.get('/api/tag')).json()).some((tag: any) => tag.name === `Forbidden-${suffix}`)).toBe(false);
  await page.reload();
  await expect(page.getByRole('button', { name: 'Create Tag', exact: true })).toBeDisabled();
});

for (const grant of ['create', 'update', 'delete']) {
  test('nested actions respect only instance ' + grant, async ({ page, request, adminApi }) => {
    const suffix = randomUUID().slice(0, 8);
    const cleanup: string[] = [];
    async function create(resource: string, data: object, owned = true) {
      const response = await adminApi.post('/api/' + resource, { data });
      expect(response.ok(), resource).toBeTruthy();
      const { id } = await response.json();
      if (owned) cleanup.unshift('/api/' + resource + '/' + id);
      return id as string;
    }
    async function check(name: string, enabled: boolean) {
      const button = page.getByRole('button', { name, exact: true });
      if (enabled) await expect(button).toBeEnabled();
      else await expect(button).toBeDisabled();
    }
    try {
      const role = await create('role', {
        name: 'Instance ' + grant + ' ' + suffix, description: 'Temporary instance editor',
        permissions: ['application:read', 'application:instance:' + grant, 'environments:read', 'tags:read',
          'platforms:read', 'datastores:read', 'accounts:read', 'identities:read', 'externalresources:read',
          'messagebrokers:read', 'risks:read', 'positions:read', 'secretproviders:read']
      });
      const user = { userName: 'Instance' + suffix, password: randomUUID() + 'Xr2!' };
      await create('security/accounts', { ...user, roleIds: [role], isAdmin: false });
      const environmentId = await create('environment', { name: 'Warehouse ' + suffix });
      const targetId = await create('externalResource', { name: 'Supplier ' + suffix });
      const id = await create('application', { name: 'Shipping ' + suffix });
      const base = 'application/' + id;
      const instance = await create(base + '/instances', { environmentId, version: '1.0' }, false);
      await create(base + '/pipelines', { name: 'Publish' }, false);
      await create(base + '/instances/' + instance + '/dependencies', {
        targetKind: 'External', targetId, authKind: 'None', severity: 'Full'
      }, false);
      await signIn(page, request, user);
      await page.goto('/applications/' + id);
      await expect(page.getByLabel('Name', { exact: true })).not.toBeEditable();
      await page.getByRole('tab', { name: 'Instances', exact: true }).click();
      await check('Add Instance', grant === 'create');
      await check('Delete instance', grant === 'delete');
      await page.getByRole('tab', { name: 'Pipelines', exact: true }).click();
      await check('Add Pipeline', grant === 'create');
      await check('Edit pipeline', grant === 'update');
      await check('Delete pipeline', grant === 'delete');
      await page.goto('/applications/' + id + '/instances/' + instance);
      await expect(page.getByLabel('Version', { exact: true })).toHaveValue('1.0');
      await check('Save', grant === 'update');
      await check('Delete', grant === 'delete');
      await page.getByRole('tab', { name: /^Dependencies/ }).click();
      for (const name of ['Add Dependency', 'Edit dependency', 'Delete dependency']) {
        await check(name, grant === 'update');
      }
    } finally {
      for (const path of cleanup) expect((await adminApi.delete(path)).ok(), path).toBeTruthy();
    }
  });
}
