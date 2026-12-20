import { test, expect } from '../fixtures/auth';
import { randomUUID } from 'node:crypto';
test('application, instance and pipeline persist independently of details edits', async ({ authenticatedPage: page, adminApi }) => {
  const name = `App-${randomUUID().slice(0, 8)}`;
  await page.goto('/applications');
  await page.getByRole('button', { name: 'Create Application', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel(/^Name\*?$/).fill(name);
  await dialog.getByLabel('Version', { exact: true }).fill('1.0');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  await expect(page).toHaveURL(/\/applications\/[0-9a-f-]+$/);
  const id = page.url().split('/').pop();
  await page.getByRole('tab', { name: 'Instances', exact: true }).click();
  await page.getByRole('button', { name: 'Add Instance', exact: true }).click();
  await dialog.getByLabel('Environment*', { exact: true }).click();
  await page.getByRole('option', { name: 'UI test environment', exact: true }).click();
  await dialog.getByLabel('Version', { exact: true }).fill('instance-v1');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(page).toHaveURL(/\/instances\/[0-9a-f-]+$/);
  await expect(page.getByLabel('Version', { exact: true })).toHaveValue('instance-v1');
  const instanceUrl = page.url();
  const targetResponse = await adminApi.post('/api/externalResource', { data: { name: `${name}-dependency` } });
  expect(targetResponse.ok()).toBeTruthy();
  const target = await targetResponse.json();
  await page.goto(instanceUrl + '?tab=access');
  await expect(page).toHaveURL(instanceUrl + '?tab=details');
  await expect(page.getByRole('tab', { name: 'Details', exact: true })).toHaveAttribute('aria-selected', 'true');
  await expect(page.getByRole('tab', { name: 'Access', exact: true })).toHaveCount(0);
  const versionField = page.getByLabel('Version', { exact: true });
  await versionField.fill('unsaved draft');
  await page.getByRole('tab', { name: 'Dependencies (0)', exact: true }).click();
  await page.getByRole('tab', { name: 'Details', exact: true }).click();
  await expect(versionField).toHaveValue('unsaved draft');
  await versionField.fill('instance-v1');
  await page.getByRole('tab', { name: 'Dependencies (0)', exact: true }).click();
  await page.getByRole('button', { name: 'Add Dependency', exact: true }).click();
  const draft = page.locator('tbody tr').filter({ has: page.getByRole('combobox') });
  await expect(draft.getByRole('spinbutton', { name: 'Port', exact: true })).toBeVisible();
  await expect(draft.getByRole('combobox', { name: 'Severity', exact: true })).toBeVisible();
  await expect(draft.getByRole('combobox', { name: 'Authentication kind', exact: true })).toBeVisible();
  await expect(draft.getByRole('button', { name: 'Discard dependency changes', exact: true })).toBeVisible();
  await draft.getByRole('combobox', { name: 'Target kind', exact: true }).click();
  await page.getByRole('option', { name: /External/ }).click();
  await draft.getByRole('combobox', { name: 'Target', exact: true }).click();
  await page.getByRole('option', { name: `${name}-dependency`, exact: true }).click();
  await draft.getByRole('button', { name: 'Save dependency', exact: true }).click();
  await expect(page.getByRole('row').filter({ hasText: `${name}-dependency` })).toBeVisible();
  const dependencyRow = page.getByRole('row').filter({ hasText: `${name}-dependency` });
  await expect(dependencyRow.getByRole('button', { name: 'Edit dependency', exact: true })).toBeEnabled();
  await expect(dependencyRow.getByRole('button', { name: 'Delete dependency', exact: true })).toBeEnabled();
  await page.reload();
  await expect(page.getByRole('row').filter({ hasText: `${name}-dependency` })).toBeVisible();
  await expect(page.getByRole('tab', { name: 'Dependencies (1)', exact: true })).toHaveAttribute('aria-selected', 'true');
  await page.getByRole('link', { name: 'View in graph', exact: true }).click();
  await expect(page.getByRole('complementary', { name: 'Graph inspector' }).getByRole('heading', { name, exact: true })).toBeVisible();
  await expect(page).toHaveURL(new RegExp('node=appi-' + instanceUrl.split('/').pop()));
  await page.goto(`/blast-radius?kind=External&id=${target.id}`);
  await expect(page.getByRole('link', { name: 'View Instance', exact: true })).toBeVisible();
  await page.getByRole('link', { name: 'View Instance', exact: true }).click();
  await expect(page).toHaveURL(instanceUrl);
  await page.goto(`/applications/${id}`);
  await page.getByRole('tab', { name: 'Pipelines', exact: true }).click();
  await page.getByRole('button', { name: 'Add Pipeline', exact: true }).click();
  await dialog.getByLabel('Name', { exact: true }).fill('Build pipeline');
  await dialog.getByLabel('Pipeline URI', { exact: true }).fill('https://example.test/build');
  await dialog.getByRole('button', { name: 'Create', exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByRole('row').filter({ hasText: 'Build pipeline' })).toBeVisible();
  await page.getByRole('tab', { name: 'Details', exact: true }).click();
  await page.getByLabel('Version', { exact: true }).fill('2.0');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Application updated', { exact: true })).toBeVisible();
  await page.reload();
  await expect(page.getByLabel('Version', { exact: true })).toHaveValue('2.0');
  const saved = await (await adminApi.get(`/api/application/${id}`)).json();
  expect(saved.instances).toHaveLength(1);
  expect(saved.instances[0].version).toBe('instance-v1');
  expect(saved.pipelines).toHaveLength(1);
  expect(saved.pipelines[0].name).toBe('Build pipeline');
  expect(saved.instances[0].dependencies).toHaveLength(1);
  expect(saved.instances[0].dependencies[0].targetId).toBe(target.id);
  await page.getByRole('tab', { name: 'History', exact: true }).click();
  const update = page.getByRole('row').filter({ hasText: 'Application Updated' }).first();
  await update.getByRole('button', { name: 'Undo', exact: true }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'OK', exact: true }).click();
  await expect(page.getByText('Change reverted successfully', { exact: true })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('tab', { name: 'History', exact: true })).toHaveAttribute('aria-selected', 'true');
  await page.getByRole('tab', { name: 'Details', exact: true }).click();
  await expect(page.getByLabel('Version', { exact: true })).toHaveValue('1.0');
  await page.getByRole('button', { name: 'Delete Application', exact: true }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'OK', exact: true }).click();
  await expect(page).toHaveURL('/applications');
  expect((await adminApi.get(`/api/application/${id}`)).status()).toBe(404);
  expect((await adminApi.get(`/api/externalResource/${target.id}`)).status()).toBe(200);
});

test('instance API keys offer only vaults and save the selected reference', async ({ authenticatedPage: page, adminApi }) => {
  const vaultId = randomUUID();
  await page.route('**/api/SecretProvider', route => route.fulfill({ json: [
    { id: vaultId, name: 'Team vault', vaultUri: 'https://team.vault.azure.net/' },
    { id: randomUUID(), name: 'Legacy configuration', vaultUri: 'https://legacy.azconfig.io/' },
    { id: randomUUID(), name: 'Named configuration', integrationKind: 'AppConfiguration', vaultUri: 'https://custom.example.test/' },
  ] }));
  const environment = (await (await adminApi.get('/api/environment')).json())[0];
  const app = await (await adminApi.post('/api/application', { data: { name: 'Vault picker ' + vaultId } })).json();
  const instance = await (await adminApi.post(`/api/application/${app.id}/instances`, { data: { environmentId: environment.id } })).json();
  await page.goto(`/applications/${app.id}/instances/${instance.id}`);
  await page.getByLabel('API Key Type', { exact: true }).click();
  await page.getByRole('option', { name: 'Azure Key Vault', exact: true }).click();
  await page.getByLabel('Key Vault', { exact: true }).click();
  await expect(page.getByRole('option')).toHaveText(['Team vault']);
  await page.getByRole('option', { name: 'Team vault', exact: true }).click();
  await page.getByLabel('Secret Name', { exact: true }).fill('instance-key');
  await page.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Instance updated', { exact: true })).toBeVisible();
  await page.reload();
  await expect(page.getByLabel('Key Vault', { exact: true })).toHaveValue('Team vault');
  await expect(page.getByLabel('Secret Name', { exact: true })).toHaveValue('instance-key');
  await page.getByLabel('App Configuration Integration', { exact: true }).click();
  await expect(page.getByRole('option')).toHaveText(['Legacy configuration', 'Named configuration']);
});

test('a stale application draft can be compared, merged and saved again', async ({ authenticatedPage: page, adminApi }) => {
  const name = 'Review-' + randomUUID().slice(0, 8);
  const response = await adminApi.post('/api/application', { data: { name, owner: 'Operations', version: '1.0' } });
  expect(response.ok()).toBeTruthy();
  const app = await response.json();
  const path = '/api/application/' + app.id;
  const version = page.getByLabel('Version', { exact: true });
  const owner = page.getByLabel('Owner', { exact: true });
  async function save(status: number) {
    const written = page.waitForResponse(r => r.request().method() === 'PUT' && r.url().endsWith(app.id));
    await page.getByRole('button', { name: 'Save', exact: true }).click();
    expect((await written).status()).toBe(status);
  }
  try {
    await page.goto('/applications/' + app.id);
    await expect(owner).toHaveValue('Operations');
    await version.fill('1.1');
    expect((await adminApi.put(path, { data: { ...app, owner: 'Finance' } })).ok()).toBeTruthy();
    await save(409);
    await expect(page.getByText(/Saved as Finance/)).toBeVisible();
    await expect(version).toHaveValue('1.1');
    expect(await (await adminApi.get(path)).json()).toMatchObject({ owner: 'Finance', version: '1.0' });

    await page.getByRole('button', { name: 'Keep my edits' }).click();
    await expect(owner).toHaveValue('Finance');
    await expect(version).toHaveValue('1.1');
    await save(200);
    await version.fill('1.2');
    await save(200);
    const saved = await (await adminApi.get(path)).json();
    expect(saved).toMatchObject({ owner: 'Finance', version: '1.2' });

    await owner.fill('Purchasing');
    expect((await adminApi.put(path, { data: { ...saved, owner: 'Logistics' } })).ok()).toBeTruthy();
    await save(409);
    await expect(page.getByText(/Saved as Logistics/)).toBeVisible();
    await expect(page.getByText(/Your edit is Purchasing/)).toBeVisible();
    await page.getByRole('button', { name: 'Discard my edits' }).click();
    await expect(owner).toHaveValue('Logistics');
    await expect(version).toHaveValue('1.2');
  } finally {
    await adminApi.delete(path);
  }
});

test('a missing application cannot be edited', async ({ authenticatedPage: page }) => {
  await page.goto('/applications/' + randomUUID());
  await expect(page.getByText('Application not found', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Save', exact: true })).toHaveCount(0);
});
