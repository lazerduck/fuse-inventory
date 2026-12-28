import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

test('discovery keeps partial results, isolates failed sources and previews a scoped import before saving', async ({ authenticatedPage: page }) => {
  const source = { provider: 'rabbitmq', id: randomUUID(), targetId: randomUUID(), name: 'Broker' };
  const cache = { provider: 'redis', id: randomUUID(), targetId: randomUUID(), name: 'Cache' };
  const auth = { provider: 'keycloak', id: randomUUID(), name: 'Login' };
  const sample = { kind: 'queue', scope: 'east', name: 'orders.created', coverage: 'limited' };
  const checkedAt = new Date().toISOString();
  const inventoryId = randomUUID();
  const instance = randomUUID();
  const visits: string[] = [];
  let confirmed = false;
  await page.route('**/api/IntegrationReviews/catalog', route => route.fulfill({ json: [
    { provider: source.provider, sources: [source] }, { provider: cache.provider, sources: [cache] },
    { provider: auth.provider, sources: [auth] }
  ] }));
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [{ key: 'appi-' + instance, kind: 'Instance', name: 'Order worker', id: instance, environmentName: 'East' }],
    links: [], readableKinds: ['Instance']
  } }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => {
    const id = new URL(route.request().url()).searchParams.get('integrationId')!;
    visits.push(id);
    if (id === auth.id) return route.fulfill({ json: { coverage: 'denied', checkedAt, candidates: [] } });
    if (id === cache.id) return route.fulfill({ json: { coverage: 'unavailable', checkedAt, candidates: [] } });
    return route.fulfill({ json: {
      coverage: 'limited', checkedAt, candidates: [
        { item: sample, match: confirmed ? 'Linked' : 'New', inventoryId: confirmed ? inventoryId : undefined },
        { item: { ...sample, name: 'other' }, match: 'Conflict', reason: 'Different scope' },
        { item: { ...sample, name: 'outdated' }, match: 'Unobserved', inventoryId: randomUUID() }
      ]
    } });
  });
  await page.route('**/api/IntegrationReviews/imports/preview', route => {
    const selection = route.request().postDataJSON();
    expect(selection).toMatchObject({ integrationId: source.id, instanceId: instance, item: sample, interaction: 'Consumes' });
    return route.fulfill({ json: { selection, destination: 'Inventory broker', linkDependency: true, confirmationToken: 'proof' } });
  });
  await page.route('**/api/IntegrationReviews/imports/confirm', route => {
    expect(route.request().postDataJSON().confirmationToken).toBe('proof');
    confirmed = true;
    return route.fulfill({ json: { inventoryId, created: true, linked: true } });
  });
  await page.goto('/discovery');
  await page.getByRole('button', { name: 'Inspect', exact: true }).click();
  await expect(page.getByText(/Limited visibility/)).toBeVisible();
  await expect(page.getByText(/Unavailable · Check/)).toBeVisible();
  await expect(page.getByText(/Access denied · Check/)).toBeVisible();
  await page.getByRole('button', { name: /Check manually/ }).click();
  await expect(page.getByText('Different scope')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Review', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: /To review/ }).click();
  await page.getByRole('button', { name: 'Review', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: /Application instance/ }).fill('East worker');
  await page.getByRole('option', { name: /Order worker/ }).click();
  await dialog.getByRole('combobox', { name: /Queue interaction/ }).click();
  await page.getByRole('option', { name: 'Consumes from' }).click();
  await dialog.getByRole('button', { name: 'Preview import' }).click();
  await expect(dialog).toContainText('Inventory broker');
  await expect(dialog).toContainText('consumes from');
  expect(confirmed).toBe(false);
  await dialog.getByRole('button', { name: 'Confirm import' }).click();
  await expect(dialog.getByRole('link', { name: 'Explore relationships' }))
    .toHaveAttribute('href', '/relationships?focus=channel-' + source.targetId + '-' + inventoryId);
  await dialog.getByRole('button', { name: 'Done' }).click();
  await page.getByRole('button', { name: /Linked 1/ }).click();
  await expect(page.getByText('orders.created', { exact: true })).toBeVisible();
  expect(visits).toEqual([source.id, cache.id, auth.id, source.id]);
  await page.setViewportSize({ width: 360, height: 800 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
});

test('Docker discovery disambiguates instances and prevents a stale report from offering a link', async ({ authenticatedPage: page }) => {
  const platformId = randomUUID();
  const instanceId = randomUUID();
  const otherId = randomUUID();
  const containerId = '0'.repeat(64);
  const host = 'Container host';
  const now = new Date().toISOString();
  const candidate = {
    containerId, name: 'checkout-1', image: 'demo/checkout:v2', project: 'shop', service: 'checkout',
    match: 'Ambiguous', options: [instanceId, otherId], reason: 'Choose the correct environment.'
  };
  let state = 'limited';
  let saved = false;
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [instanceId, otherId].map((id, i) => ({ key: 'appi-' + id, id, kind: 'Instance', name: 'Checkout',
      environmentName: i ? 'Test' : 'Production' })), links: [], readableKinds: ['Instance']
  } }));
  await page.route('**/api/discovery/docker', route => route.fulfill({ json: [{
    platform: host, target: { platformId }, coverage: state, lastSeenAt: now, observedAt: now,
    unobserved: state === 'complete' ? [{ instanceId, count: 1, lastConfirmedAt: now }] : [],
    candidates: state === 'complete' ? [] : [state === 'stale' ? { ...candidate, match: 'Inactive' } :
      saved ? { ...candidate, instanceId, match: 'Linked', reason: 'Confirmed association.' } : candidate]
  }] }));
  await page.route('**/api/discovery/docker/preview', route => {
    expect(route.request().postDataJSON()).toMatchObject({ target: { platformId }, containerId, instanceId });
    return route.fulfill({ json: { workload: candidate.name, image: candidate.image, platform: host,
      application: 'Checkout', setPlatform: true, confirmationToken: 'example-token' } });
  });
  await page.route('**/api/discovery/docker/confirm', route => {
    expect(route.request().postDataJSON()).toEqual({ confirmationToken: 'example-token' });
    saved = true;
    return route.fulfill({ json: { instanceId, platformId, linked: true } });
  });
  await page.goto('/discovery?tab=docker');
  await expect(page.getByText(/Only part of the inventory/)).toBeVisible();
  await page.getByRole('button', { name: 'Match instance' }).click();
  const dialog = page.getByRole('dialog');
  const preview = dialog.getByRole('button', { name: 'Preview link' });
  await expect(preview).toBeDisabled();
  await dialog.getByRole('combobox', { name: 'Application instance' }).click();
  await page.getByRole('option', { name: /Production/ }).click();
  await preview.click();
  await expect(dialog).toContainText('Runs on');
  await expect(dialog).toContainText('Checkout · Production');
  await expect(dialog).toContainText(host);
  expect(saved).toBe(false);
  await dialog.getByRole('button', { name: 'Confirm link' }).click();
  await expect(dialog.getByRole('link', { name: 'Explore relationships' })).toHaveAttribute('href', '/relationships?focus=appi-' + instanceId);
  await dialog.getByRole('button', { name: 'Done' }).click();
  await expect(page.getByText('Confirmed association.')).toBeVisible();
  state = 'complete';
  await page.getByRole('button', { name: 'Refresh', exact: true }).click();
  const absent = page.getByRole('article', { name: /Unobserved workloads for Checkout/ });
  await expect(absent).toContainText('Hosting is unchanged');
  await expect(absent.getByRole('link', { name: 'Explore instance' })).toHaveAttribute('href', '/relationships?focus=appi-' + instanceId);
  await expect(page.getByRole('button', { name: /Review link|Match instance/ })).toHaveCount(0);
  state = 'stale';
  await page.getByRole('button', { name: 'Refresh', exact: true }).click();
  await expect(page.getByText(/No recent report/)).toBeVisible();
  await expect(absent).toHaveCount(0);
  await expect(page.getByRole('button', { name: /Review link|Match instance/ })).toHaveCount(0);
  await page.getByText('Set up Docker discovery').click();
  await page.getByRole('combobox', { name: /Instance for label/ }).click();
  await page.getByRole('option', { name: /Production/ }).click();
  await expect(page.getByText(/io.fuse-inventory.instance-id/)).toContainText(instanceId);
  await page.setViewportSize({ width: 375, height: 812 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
});

test('account import previews name the service, destination and credential before confirmation', async ({ authenticatedPage: page }) => {
  const source = { provider: 'postgresql', id: randomUUID(), targetId: randomUUID(), name: 'Orders SQL' };
  const item = { kind: 'account', name: 'billing_reader', scope: 'cluster', coverage: 'complete' };
  const instance = randomUUID();
  let confirmations = 0;
  await page.route('**/api/IntegrationReviews/catalog', route => route.fulfill({ json: [{ provider: source.provider, sources: [source] }] }));
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [{ key: 'appi-' + instance, kind: 'Instance', name: 'Invoice worker', id: instance, environmentName: 'Live' }],
    links: [], readableKinds: ['Instance']
  } }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => route.fulfill({ json: {
    coverage: 'complete', checkedAt: new Date().toISOString(), candidates: [{ item, match: 'New' }]
  } }));
  await page.route('**/api/IntegrationReviews/imports/preview', route => {
    const selection = route.request().postDataJSON();
    expect(selection).toMatchObject({ integrationId: source.id, instanceId: instance, item });
    return route.fulfill({ json: { selection, destination: 'Orders', linkDependency: true, confirmationToken: 'proof' } });
  });
  await page.route('**/api/IntegrationReviews/imports/confirm', route => {
    confirmations++;
    return route.fulfill({ status: 409 });
  });
  await page.goto('/discovery');
  await page.getByRole('button', { name: 'Inspect', exact: true }).click();
  await page.getByRole('button', { name: 'Review', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: 'Application instance' }).fill('Live Invoice');
  await page.getByRole('option', { name: /Invoice worker/ }).click();
  await dialog.getByRole('button', { name: 'Preview import' }).click();
  await expect(dialog).toContainText('Invoice worker · Live will connect to Orders as billing_reader.');
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toBeHidden();
  expect(confirmations).toBe(0);
});
