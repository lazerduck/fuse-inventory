import { randomUUID } from 'node:crypto';
import type { APIRequestContext } from '@playwright/test';
import { test, expect, signIn } from '../fixtures/auth';

const dummyKey = 'demo-only-not-a-live-credential';

async function createInstance(api: APIRequestContext, apiKey: object, label: string) {
  const environment = (await (await api.get('/api/environment')).json())[0];
  const created = await api.post('/api/application', {
    data: { name: label, description: 'Demo service for payment processing.' },
  });
  expect(created.ok(), await created.text()).toBeTruthy();
  const app = await created.json();
  const response = await api.post(`/api/application/${app.id}/instances`, {
    data: { environmentId: environment.id, apiKey },
  });
  expect(response.ok(), await response.text()).toBeTruthy();
  return { app, instance: await response.json() };
}

test('opens the instance key from its credentials section without fetching on page load', async ({ authenticatedPage: page, adminApi }, testInfo) => {
  const { app, instance } = await createInstance(adminApi, { kind: 'PlainReference', plainReference: dummyKey }, 'Payments demo');
  try {
    const endpoint = `/api/application/${app.id}/instances/${instance.id}/api-key`;
    let requests = 0;
    page.on('request', request => {
      if (new URL(request.url()).pathname.toLowerCase() === endpoint.toLowerCase()) requests++;
    });
    await page.goto(`/view/app/${app.id}`);
    await page.locator(`a[href^="/view/instance/${instance.id}"]`).first().click();
    const credentials = page.getByRole('region', { name: 'Credentials' });
    await expect(credentials).toContainText('API key · Stored reference');
    await expect(credentials).not.toContainText(dummyKey);
    await page.screenshot({ path: testInfo.outputPath('credentials-overview.png') });
    await credentials.getByRole('button', { name: 'View API key' }).click();
    let dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('Payments demo');
    expect(requests).toBe(0);
    const response = page.waitForResponse(r => new URL(r.url()).pathname.toLowerCase() === endpoint.toLowerCase());
    await dialog.getByRole('button', { name: 'Reveal API key' }).click();
    expect((await response).headers()['cache-control']).toContain('no-store');
    await expect(dialog.getByLabel('API key', { exact: true })).toHaveValue(dummyKey);
    await dialog.getByRole('button', { name: 'Hide API key' }).click();
    await expect(dialog.getByLabel('API key', { exact: true })).toHaveAttribute('type', 'password');
    await page.keyboard.press('Escape');
    await expect(dialog).toHaveCount(0);
    await credentials.getByRole('button', { name: 'View API key' }).click();
    dialog = page.getByRole('dialog');
    await expect(dialog.getByLabel('API key', { exact: true })).toHaveCount(0);
    expect(requests).toBe(1);
    await dialog.getByRole('button', { name: 'Close', exact: true }).last().click();
    await page.goto(`/applications/${app.id}/instances/${instance.id}?tab=dependencies`);
    await expect(page.getByRole('region', { name: 'Credentials' })).toBeVisible();
    expect(requests).toBe(1);
  } finally {
    await adminApi.delete('/api/application/' + app.id);
  }
});

test('an inventory reader can see the key type but has no reveal action', async ({ page, request, adminApi }, testInfo) => {
  const { app, instance } = await createInstance(adminApi, { kind: 'PlainReference', plainReference: dummyKey }, 'Payments reader demo');
  const suffix = randomUUID().slice(0, 8);
  const roleResponse = await adminApi.post('/api/role', {
    data: { name: `Credential reader ${suffix}`, description: 'Read instance inventory without access to stored keys', permissions: ['application:read', 'environments:read'] },
  });
  expect(roleResponse.ok(), await roleResponse.text()).toBeTruthy();
  const role = await roleResponse.json();
  let userId: string | undefined;
  try {
    const user = { userName: `CredentialsReader-${suffix}`, password: randomUUID() + 'Q!9a' };
    const response = await adminApi.post('/api/security/accounts', { data: { ...user, roleIds: [role.id], isAdmin: false } });
    expect(response.ok(), await response.text()).toBeTruthy();
    userId = (await response.json()).id;
    const session = await signIn(page, request, user);
    await page.goto(`/view/instance/${instance.id}`);
    const credentials = page.getByRole('region', { name: 'Credentials' });
    await expect(credentials).toContainText('API key · Stored reference');
    await expect(credentials).toContainText('isn’t available with your current access');
    await expect(credentials.getByRole('button', { name: 'View API key' })).toHaveCount(0);
    await expect(page.locator('input').evaluateAll(inputs => inputs.map(input => (input as HTMLInputElement).value))).resolves.not.toContain(dummyKey);
    await page.setViewportSize({ width: 390, height: 844 });
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
    await page.screenshot({ path: testInfo.outputPath('credentials-reader-mobile.png') });
    const denied = await request.get(`/api/application/${app.id}/instances/${instance.id}/api-key`, {
      headers: { Authorization: `Bearer ${session.token}` },
    });
    expect(denied.status()).toBe(403);
  } finally {
    if (userId) await adminApi.delete('/api/security/accounts/' + userId);
    await adminApi.delete('/api/role/' + role.id);
    await adminApi.delete('/api/application/' + app.id);
  }
});

test('a vault-backed key uses the referenced provider and pinned version, only after confirmation', async ({ authenticatedPage: page, adminApi }, testInfo) => {
  const providerId = randomUUID();
  const secretName = 'payments-production-api-key';
  const version = 'abcdef0123456789abcdef0123456789';
  const { app, instance } = await createInstance(adminApi, {
    kind: 'AzureKeyVault', azureKeyVault: { providerId, secretName, version },
  }, 'Payments vault demo');
  const providers = '**/api/SecretProvider';
  const reveal = `**/api/SecretProvider/${providerId}/secrets/${secretName}/reveal?*`;
  let reads = 0;
  let capabilities = 'Check, Read';
  await page.route(providers, route => route.fulfill({ json: [
    { id: providerId, name: 'Demo Key Vault', integrationKind: 'KeyVault', capabilities },
  ] }));
  await page.route(reveal, async route => {
    reads++;
    expect(route.request().method()).toBe('POST');
    expect(new URL(route.request().url()).searchParams.get('version')).toBe(version);
    await route.fulfill({ json: { value: dummyKey } });
  });
  try {
    await page.goto(`/view/instance/${instance.id}`);
    const credentials = page.getByRole('region', { name: 'Credentials' });
    await expect(credentials).toContainText(secretName);
    await expect(credentials).toContainText('Demo Key Vault');
    await expect(credentials).toContainText('Pinned version');
    await page.screenshot({ path: testInfo.outputPath('credentials-vault.png') });
    await credentials.getByRole('button', { name: 'View API key' }).click();
    expect(reads).toBe(0);
    const dialog = page.getByRole('dialog');
    await expect(dialog).toContainText('recorded in the audit log');
    await page.screenshot({ path: testInfo.outputPath('credentials-reveal.png'), animations: 'disabled' });
    await dialog.getByRole('button', { name: 'Reveal API key' }).click();
    await expect(dialog.getByLabel('API key', { exact: true })).toHaveValue(dummyKey);
    expect(reads).toBe(1);
    capabilities = 'Check';
    await page.reload();
    await expect(credentials).toContainText('Demo Key Vault');
    await expect(credentials.getByRole('button', { name: 'View API key' })).toHaveCount(0);
    expect(reads).toBe(1);
  } finally {
    await adminApi.delete('/api/application/' + app.id);
  }
});
