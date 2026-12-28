import { randomUUID } from 'node:crypto';
import type { APIRequestContext } from '@playwright/test';
import { test, expect } from '../fixtures/auth';

async function create(api: APIRequestContext, path: string, data: object) {
  const response = await api.post(`/api/${path}`, { data });
  expect(response.ok(), await response.text()).toBeTruthy();
  return response.json();
}

test('instance documentation puts operating details first and keeps the catalogue and relationship links', async ({ authenticatedPage: page, adminApi }, testInfo) => {
  const app = await create(adminApi, 'application', {
    name: 'Payments API',
    description: 'Processes customer payments and records their settlement status.',
  });
  const environment = await create(adminApi, 'environment', { name: 'Production', description: 'Live payments environment' });
  const vaultId = randomUUID();
  const configId = randomUUID();
  const instance = await create(adminApi, `application/${app.id}/instances`, {
    environmentId: environment.id,
    version: '2.4.1',
    baseUri: 'https://payments.example.test',
    apiKey: { kind: 'AzureKeyVault', azureKeyVault: { providerId: vaultId, secretName: 'payments-api-key' } },
  });
  const datastore = await create(adminApi, 'dataStore', {
    name: 'Payments database', kind: 'SQL Server', environmentId: environment.id,
  });
  const account = await create(adminApi, 'account', {
    targetKind: 'DataStore', targetId: datastore.id, authKind: 'UserPassword',
    userName: 'payments_app', secretBinding: { kind: 'None' }, grants: [],
  });
  const dependency = await create(adminApi, `application/${app.id}/instances/${instance.id}/dependencies`, {
    targetKind: 'DataStore', targetId: datastore.id, port: 1433,
    authKind: 'Account', accountId: account.id, severity: 'Partial',
  });
  // Azure is not available in the disposable server. The other inventory records are real.
  await page.route(/\/api\/Application\/?$/i, async route => {
    const response = await route.fetch();
    const applications: { id: string; instances?: { id: string; appConfigurationProviderId?: string; appConfigurationKeySuffix?: string }[] }[] = await response.json();
    const fixture = applications.find(item => item.id === app.id)?.instances?.find(item => item.id === instance.id);
    expect(fixture).toBeDefined();
    Object.assign(fixture!, { appConfigurationProviderId: configId, appConfigurationKeySuffix: 'Payments:' });
    await route.fulfill({ response, json: applications });
  });
  let configReads = 0;
  await page.route('**/api/SecretProvider', route => route.fulfill({ json: [
    { id: vaultId, name: 'Payments Key Vault', integrationKind: 'KeyVault', capabilities: 'Check, Read' },
    { id: configId, name: 'Production App Configuration', integrationKind: 'AppConfiguration', capabilities: 'Check' },
  ] }));
  await page.route(/\/api\/Application\/[^/]+\/instances\/[^/]+\/access$/i, route => route.fulfill({ json: { rows: [{
    dependencyId: dependency.id, provider: 'sql', targetName: 'Payments database',
    principalId: account.id, principalName: 'payments_app', status: 'Matched',
    expected: ['SELECT on ledger'], observed: ['SELECT on ledger'], checkedAt: '2026-12-16T16:30:00Z',
  }] } }));
  await page.route(new RegExp(`/api/SecretProvider/${configId}/app-configuration(?:\\?|$)`, 'i'), route => {
    configReads++;
    return route.fulfill({ json: [
      { key: 'Payments:RetryLimit', value: '3', label: 'Production', lastModified: '2026-12-16T15:10:00Z' },
      { key: 'Unrelated:Example', value: 'Not for this instance' },
    ] });
  });
  try {
    const origin = '/view?q=Payments&type=app';
    await page.goto(`/view/instance/${instance.id}?from=${encodeURIComponent(origin)}`);
    const header = page.getByRole('heading', { name: 'Payments API — Production', exact: true });
    await expect(header).toHaveCount(1);
    await expect(header).toHaveJSProperty('tagName', 'H1');
    await expect(header.locator('..')).toContainText(app.description);
    const trail = page.getByRole('navigation', { name: 'Breadcrumb' });
    await expect(trail.getByRole('link', { name: 'Documentation' })).toHaveAttribute('href', origin);
    await expect(trail.locator('[aria-current="page"]').getByText('Production', { exact: true })).toBeVisible();
    await trail.getByRole('link', { name: 'Payments API' }).click();
    await expect(page).toHaveURL(url => url.pathname === `/view/app/${app.id}` && url.searchParams.get('from') === origin);
    await expect(page.getByRole('link', { name: 'Back to catalogue' })).toHaveAttribute('href', origin);
    await page.getByRole('region', { name: 'Deployments' })
      .locator(`a[href^="/view/instance/${instance.id}"]`).click();
    await expect(header).toBeVisible();

    const main = page.getByRole('main', { name: 'Resource details' });
    const essentials = main.getByRole('region', { name: 'Instance essentials' });
    await expect(essentials.getByRole('region', { name: 'Credentials' })).toContainText('payments-api-key');
    await expect(essentials.getByRole('button', { name: 'View API key' })).toBeVisible();
    const configuration = essentials.getByRole('region', { name: 'App Configuration' });
    await expect(configuration).toContainText('Production App Configuration');
    const access = essentials.getByRole('region', { name: 'Instance access' });
    await expect(access.getByRole('link', { name: 'payments_app' })).toHaveAttribute('href', `/view/account/${account.id}`);
    await expect(access.getByText('Matches expectation')).toBeVisible();
    await expect(access.getByRole('button', { name: 'Check now' })).toHaveCount(0);
    expect(configReads).toBe(0);

    await page.setViewportSize({ width: 1440, height: 1000 });
    const related = page.getByRole('complementary', { name: 'Related resources' });
    const detailsBox = await main.boundingBox();
    const relatedBox = await related.boundingBox();
    expect(detailsBox!.width).toBeGreaterThan(900);
    expect(relatedBox!.y).toBeGreaterThanOrEqual(detailsBox!.y + detailsBox!.height);
    await expect(related.locator(`a[href^="/view/dependency/${dependency.id}"]`)).toHaveCount(1);
    await expect(page.getByRole('link', { name: 'View in graph' })).toHaveAttribute('href', `/graph?node=appi-${instance.id}`);
    await expect(page.getByRole('link', { name: 'Back to catalogue' })).toHaveAttribute('href', origin);
    await page.screenshot({ path: testInfo.outputPath('instance-documentation-desktop.png'), animations: 'disabled' });

    await page.setViewportSize({ width: 390, height: 900 });
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
    const credentialsBox = await essentials.getByRole('region', { name: 'Credentials' }).boundingBox();
    const configurationBox = await configuration.boundingBox();
    expect(configurationBox!.y).toBeGreaterThanOrEqual(credentialsBox!.y + credentialsBox!.height);
    await page.screenshot({ path: testInfo.outputPath('instance-documentation-mobile.png'), animations: 'disabled' });

    await configuration.getByRole('button', { name: 'Show Configuration' }).click();
    await expect(configuration.getByText('Payments:RetryLimit', { exact: true })).toBeVisible();
    await expect(configuration.getByText('Not for this instance')).toHaveCount(0);
    await expect(configuration.getByText(/^Updated /)).toBeVisible();
    expect(configReads).toBe(1);
    await configuration.getByRole('button', { name: 'Hide Configuration' }).click();

    await related.locator(`a[href^="/view/dependency/${dependency.id}"]`).click();
    await expect(page).toHaveURL(new RegExp(`/view/dependency/${dependency.id}`));

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(origin);
    const match = page.locator(`.search-results a[href^="/view/app/${app.id}"]`);
    await match.click();
    await page.getByRole('region', { name: 'Deployments' }).getByRole('link', { name: /Production/ }).click();
    await access.getByRole('link', { name: 'payments_app' }).click();
    await expect(page).toHaveURL(url => url.pathname === `/view/account/${account.id}` && url.searchParams.get('from') === origin);
    await trail.getByRole('link', { name: 'Documentation' }).click();
    await expect(page).toHaveURL(origin);
    await expect(page.getByRole('textbox', { name: 'Search documentation' })).toHaveValue('Payments');
    await expect(match).toBeVisible();
  } finally {
    await adminApi.delete('/api/application/' + app.id);
    await adminApi.delete('/api/account/' + account.id);
    await adminApi.delete('/api/dataStore/' + datastore.id);
    await adminApi.delete('/api/environment/' + environment.id);
  }
});

test('a busy instance keeps its account checks visible and explains the connection on a phone', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const { id: environmentId } = await create(adminApi, 'environment', { name: 'Checks ' + suffix });
  const host = await create(adminApi, 'platform', { displayName: 'Host ' + suffix, kind: 'ContainerHost', os: 'Linux' });
  const app = await create(adminApi, 'application', { name: 'Fulfilment ' + suffix });
  const instance = await create(adminApi, 'application/' + app.id + '/instances', { environmentId, platformId: host.id });
  const caller = await create(adminApi, 'application', { name: 'Checkout ' + suffix });
  const client = await create(adminApi, 'application/' + caller.id + '/instances', { environmentId });
  await create(adminApi, 'application/' + caller.id + '/instances/' + client.id + '/dependencies', {
    targetKind: 'Application', targetId: instance.id, authKind: 'None', severity: 'Full'
  });
  const db = await create(adminApi, 'dataStore', { name: 'Shipping ' + suffix, kind: 'PostgreSql', environmentId });
  const login = await create(adminApi, 'account', {
    targetKind: 'DataStore', targetId: db.id, authKind: 'UserPassword', userName: 'ship_reader', secretBinding: { kind: 'None' }, grants: []
  });
  await create(adminApi, 'application/' + app.id + '/instances/' + instance.id + '/dependencies', {
    targetKind: 'DataStore', targetId: db.id, authKind: 'Account', accountId: login.id, severity: 'Full'
  });
  // Manual review only. No provider request is needed to establish the relationship.
  const connection = await create(adminApi, 'PostgreSqlIntegration', {
    name: 'Shipping connection ' + suffix, dataStoreId: db.id, endpoint: 'postgresql://shipping.invalid:5432/orders', username: 'inspector'
  });
  const review = await create(adminApi, 'IntegrationReviews', {
    name: 'Read shipping details ' + suffix,
    input: { provider: 'postgresql', integrationId: connection.id, kind: 'table-access', accountId: login.id,
      fields: { schema: 'app', table: 'orders', privilege: 'SELECT', expected: 'allow' } }
  });
  await page.goto('/view/instance/' + instance.id);
  const explorer = page.getByRole('region', { name: 'Inventory relationships' });
  const checks = explorer.getByRole('button', { name: /Show checks relationships/ });
  await expect(checks).toContainText('Pending · ' + review.name);
  for (const group of ['runs on', 'used by', 'depends on', 'access']) {
    await expect(explorer.getByRole('button', { name: new RegExp('Show ' + group + ' relationships') })).toBeVisible();
  }
  await page.setViewportSize({ width: 375, height: 812 });
  await expect(checks).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  await checks.click();
  await expect(explorer.getByRole('button', { name: 'Checks', exact: true })).toHaveAttribute('aria-pressed', 'true');
  const linked = explorer.getByRole('button', { name: /Explore Read shipping details/ });
  await expect(linked).toContainText('Via account · ship_reader');
  await linked.click();
  await expect(explorer.getByRole('heading', { name: review.name })).toBeVisible();
  await expect(explorer.getByRole('link', { name: 'Open record' })).toHaveAttribute('href', '/integration-reviews?review=' + review.id);
});
