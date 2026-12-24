import { randomUUID } from 'node:crypto';
import { expect, test } from '../fixtures/auth';

test('environment search waits for labels and can recover from an incomplete lookup', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const name = 'West-' + suffix;
  const environment = await (await adminApi.post('/api/environment', { data: { name } })).json();
  const store = await adminApi.post('/api/datastore', {
    data: { name: 'Archive-' + suffix, environmentId: environment.id, kind: 'SQL' },
  });
  expect(store.ok(), await store.text()).toBeTruthy();
  let respond!: () => void;
  const pending = new Promise<void>(resolve => { respond = resolve; });
  await page.route(/\/api\/environment$/i, async route => {
    await pending;
    await route.fulfill({ status: 503, body: '' });
  });
  await page.goto('/data-stores');
  const search = page.getByRole('textbox', { name: 'Search data stores' });
  await search.fill(name);
  await expect(page.getByText('Loading data stores…')).toBeVisible();
  await expect(page.getByText('No data stores match your search.')).toHaveCount(0);
  respond();
  await expect(page.getByText(/Search results may be incomplete/)).toBeVisible({ timeout: 14000 });
  await page.unroute(/\/api\/environment$/i);
  await page.getByRole('button', { name: 'Retry', exact: true }).click();
  await expect(page.locator('tbody')).toContainText('Archive-' + suffix);
  await expect(search).toHaveValue(name);
  await expect(page.getByText(/Search results may be incomplete/)).toHaveCount(0);
});

test('list searches match visible labels, and clearing a miss restores results', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const create = async (path: string, data: object) => {
    const response = await adminApi.post('/api/' + path, { data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  };
  const tag = await create('tag', { name: 'Café ' + suffix, color: 'Yellow' });
  const env = await create('environment', { name: 'Production ' + suffix });
  const platform = await create('platform', { displayName: 'East ' + suffix, ipAddresses: [] });
  const app = await create('application', { name: 'Order manager ' + suffix, tagIds: [tag.id] });
  const instance = await create('application/' + app.id + '/instances', { environmentId: env.id });
  await create('identity', { name: 'Job ' + suffix, kind: 'AzureManagedIdentity', ownerInstanceId: instance.id });
  await create('datastore', { name: 'Warehouse ' + suffix, kind: 'SQL', environmentId: env.id, platformId: platform.id });
  await create('externalresource', { name: 'Mailer ' + suffix, tagIds: [tag.id] });

  for (const [path, label, query, expected] of [
    ['data-stores', 'data stores', 'EAST production', 'Warehouse'],
    ['identities', 'identities', 'order manager production', 'Job'],
    ['applications', 'applications', 'cafe', 'Order manager'],
    ['external-resources', 'external resources', 'CAFE', 'Mailer'],
  ] as const) {
    await page.goto('/' + path);
    const field = page.getByRole('textbox', { name: 'Search ' + label });
    await field.fill(query + ' ' + suffix);
    await expect(page.locator('tbody tr')).toHaveCount(1);
    await expect(page.locator('tbody')).toContainText(expected + ' ' + suffix);
    await page.setViewportSize({ width: 390, height: 844 });
    await expect(page.locator('tbody').getByRole('button', { name: /^Edit / })).toBeInViewport({ ratio: 1 });
    await expect.poll(() => page.locator('.q-table__middle').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
    await page.setViewportSize({ width: 1280, height: 768 });
    await field.fill('unknown-' + suffix);
    await expect(page.getByText('No ' + label + ' match your search.')).toBeVisible();
    await page.getByRole('button', { name: 'Clear search', exact: true }).click();
    await expect(field).toHaveValue('');
    await expect(page.locator('tbody tr').first()).toBeVisible();
  }
  await page.getByRole('link', { name: 'Find in inventory' }).click();
  const search = page.getByRole('textbox', { name: 'Search documentation' });
  await expect(search).toBeFocused();
  await search.fill('CAFE ' + suffix);
  await expect(page.locator('.catalogue-results')).toContainText(app.name);
});

test('narrow desktop and phone keep names, selection and edit controls in the same viewport', async ({ authenticatedPage: page, adminApi }) => {
  const suffix = randomUUID().slice(0, 8);
  const create = async (path: string, data: object) => {
    const response = await adminApi.post('/api/' + path, { data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  };
  const environment = await create('environment', { name: 'Production ' + suffix });
  const platform = await create('platform', { displayName: 'Cluster ' + suffix, dnsName: 'db.' + suffix + '.example.com', kind: 'Server', ipAddresses: ['10.0.0.10'] });
  await create('application', { name: 'Payments ' + suffix });
  const store = await create('datastore', { name: 'SQL ' + suffix, environmentId: environment.id, kind: 'SQL', platformId: platform.id });
  await create('account', { userName: 'reader', targetId: store.id, targetKind: 'DataStore', authKind: 'UserPassword', grants: [], secretBinding: { kind: 'None' } });
  for (const [path, label, query] of [
    ['applications', 'applications', 'payments'], ['data-stores', 'data stores', 'production'],
    ['platforms', 'platforms', 'cluster'], ['accounts', 'accounts', 'production SQL']
  ]) {
    await page.setViewportSize({ width: 1280, height: 768 });
    await page.goto('/' + path);
    await page.getByRole('textbox', { name: 'Search ' + label }).fill(query + ' ' + suffix);
    const row = page.locator('tbody tr');
    await expect(row).toHaveCount(1);
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 844 });
      await expect(row.getByRole('button', { name: /^Edit / })).toBeInViewport({ ratio: 1 });
      await expect(row.getByRole('checkbox')).toBeInViewport({ ratio: 1 });
      await expect.poll(() => page.locator('.q-table__middle').evaluate(el => el.scrollWidth <= el.clientWidth)).toBe(true);
    }
    await row.getByRole('checkbox').click();
    await expect(page.getByText('1 selected', { exact: true })).toBeVisible();
  }
});
