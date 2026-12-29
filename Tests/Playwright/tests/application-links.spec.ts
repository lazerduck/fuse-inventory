import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

test('discovery reviews the observed queue direction, rejects stale evidence and rechecks before confirming', async ({ authenticatedPage: page }) => {
  const source = { provider: 'rabbitmq', id: randomUUID(), targetId: randomUUID(), name: 'Reporting broker' };
  const sample = { kind: 'queue', scope: 'reporting', name: 'reports', coverage: 'observed' };
  const checkedAt = new Date().toISOString();
  const instanceId = randomUUID();
  const inventoryId = randomUUID();
  let previews = 0;
  let confirmations = 0;
  await page.route('**/api/IntegrationReviews/catalog', route => route.fulfill({ json: [{ provider: source.provider, sources: [source] }] }));
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [{ key: 'appi-' + instanceId, kind: 'Instance', name: 'Report worker', id: instanceId, environmentName: 'Shop' }],
    links: [], readableKinds: ['Instance']
  } }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => route.fulfill({ json: {
    coverage: 'limited', checkedAt, candidates: [{ item: sample, match: confirmations === 2 ? 'Linked' : 'New', inventoryId }],
    applicationLinks: { coverage: 'visible', checkedAt, ambiguous: 1, unmatched: 2, matches: [
      { item: sample, application: 'Report worker', instanceId, destination: 'Reports', observations: 1,
        disposition: confirmations === 2 ? 'Documented' : 'Suggested' }
    ] }
  } }));
  await page.route('**/api/IntegrationReviews/imports/preview', route => {
    const selection = route.request().postDataJSON();
    expect(selection).toMatchObject({ provider: 'rabbitmq', integrationId: source.id, instanceId, item: sample,
      requireEvidence: true, interaction: 'Consumes' });
    return route.fulfill({ json: { selection, destination: 'Reports', linkDependency: true, confirmationToken: 'proof-' + ++previews } });
  });
  await page.route('**/api/IntegrationReviews/imports/confirm', route => {
    const body = route.request().postDataJSON();
    expect(body.selection.requireEvidence).toBe(true);
    expect(body.confirmationToken).toBe('proof-' + ++confirmations);
    return confirmations === 1
      ? route.fulfill({ status: 409, json: { error: 'The evidence no longer identifies this link.' } })
      : route.fulfill({ json: { inventoryId, created: true, linked: true } });
  });
  await page.goto('/discovery');
  await page.getByRole('button', { name: 'Inspect', exact: true }).click();
  const links = page.getByRole('region', { name: 'Application links' });
  await expect(links).toContainText('1 inferred');
  await links.getByRole('button', { name: 'How matching works' }).click();
  await expect(links).toContainText('2 unmatched');
  await links.getByRole('button', { name: 'Evidence' }).click();
  await expect(links).toContainText('active consumer');
  await page.setViewportSize({ width: 360, height: 800 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  expect(previews).toBe(0);
  await links.getByRole('button', { name: 'Review link' }).click();
  const dialog = page.getByRole('dialog');
  const confirm = dialog.getByRole('button', { name: 'Confirm link' });
  await expect(dialog).toContainText('consumes from');
  await expect(dialog.getByRole('combobox')).toHaveCount(0);
  expect(confirmations).toBe(0);
  await confirm.click();
  await expect(dialog.getByRole('alert')).toContainText('no longer identifies');
  await expect(confirm).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Check again' }).click();
  await confirm.click();
  await expect(dialog.getByRole('link', { name: 'Explore relationships' })).toHaveAttribute('href', '/relationships?focus=appi-' + instanceId);
  await dialog.getByRole('button', { name: 'Done' }).click();
  await expect(links).toContainText('1 documented');
  await expect(links.getByRole('button', { name: 'Review link' })).toHaveCount(0);
  expect(previews).toBe(2);
  expect(confirmations).toBe(2);
});

test('Relationships checks only the focused environment on request and keeps tentative matches out of the map', async ({ authenticatedPage: page }) => {
  const instanceId = randomUUID();
  const other = randomUUID();
  const source = randomUUID();
  const hidden = randomUUID();
  const target = randomUUID();
  const elsewhere = randomUUID();
  const east = randomUUID(), west = randomUUID();
  const checkedAt = new Date().toISOString();
  const item = { name: 'reader', scope: 'cluster', kind: 'account', coverage: 'observed' };
  const visits: string[] = [];
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [
      { key: 'appi-' + instanceId, kind: 'Instance', name: 'Order worker', id: instanceId, environmentName: 'East', environmentId: east },
      { key: 'appi-' + other, kind: 'Instance', name: 'Importer', id: other, environmentName: 'East', environmentId: east },
      { key: 'ds-' + target, kind: 'DataStore', name: 'Orders', id: target, environmentId: east },
      { key: 'ds-' + elsewhere, kind: 'DataStore', name: 'Warehouse', id: elsewhere, environmentId: west },
      ...[source, hidden].map(id => ({ key: 'integration-postgresql-' + id, id, name: 'DB', kind: 'Integration', provider: 'postgresql' }))
    ],
    links: [
      { source: 'integration-postgresql-' + source, target: 'ds-' + target, type: 'Inspects' },
      { source: 'integration-postgresql-' + hidden, target: 'ds-' + elsewhere, type: 'Inspects' }
    ], readableKinds: ['Instance', 'Integration', 'DataStore']
  } }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => {
    visits.push(new URL(route.request().url()).searchParams.get('integrationId')!);
    return route.fulfill({ json: {
      checkedAt, coverage: 'complete', candidates: [{ item, match: 'New' }],
      applicationLinks: { checkedAt, coverage: 'visible', matches: [
        { item, application: 'Order worker', instanceId, destination: 'Orders', disposition: 'Suggested', observations: 2 },
        { item, application: 'Importer', instanceId: other, destination: 'Orders', disposition: 'Suggested', observations: 1 }
      ] }
    } });
  });
  await page.goto('/relationships?focus=appi-' + instanceId);
  const check = page.getByRole('button', { name: 'Find links', exact: true });
  await expect(check).toBeVisible();
  expect(visits).toEqual([]);
  await check.click();
  const panel = page.getByRole('region', { name: 'Find application links' });
  await expect(panel).toContainText('Order worker');
  await expect(panel).toContainText('2 sessions');
  await expect(panel).not.toContainText('Importer');
  expect(visits).toEqual([source]);
  await expect(page.getByRole('region', { name: 'Outgoing' })).toContainText('No visible outgoing links');
  await panel.getByRole('button', { name: 'Close link check' }).click();
  await expect(panel).toHaveCount(0);
  await expect(check).toBeVisible();
});
