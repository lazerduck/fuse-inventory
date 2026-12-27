import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

test('discovery keeps partial results, isolates failed sources and previews a scoped import before saving', async ({ authenticatedPage: page }) => {
  const source = { provider: 'rabbitmq', id: randomUUID(), targetId: randomUUID(), name: 'Broker' };
  const cache = { provider: 'redis', id: randomUUID(), targetId: randomUUID(), name: 'Cache' };
  const sample = { kind: 'queue', scope: 'east', name: 'orders.created', coverage: 'limited' };
  const checkedAt = new Date().toISOString();
  const inventoryId = randomUUID();
  const instance = randomUUID();
  const visits: string[] = [];
  let confirmed = false;
  await page.route('**/api/IntegrationReviews/catalog', route => route.fulfill({ json: [
    { provider: source.provider, sources: [source] }, { provider: cache.provider, sources: [cache] }
  ] }));
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [{ key: 'appi-' + instance, kind: 'Instance', name: 'Order worker', id: instance, environmentName: 'East' }],
    links: [], readableKinds: ['Instance']
  } }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => {
    const id = new URL(route.request().url()).searchParams.get('integrationId')!;
    visits.push(id);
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
  await page.getByRole('button', { name: /Check manually/ }).click();
  await expect(page.getByText('Different scope')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Review', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: /To review/ }).click();
  await page.getByRole('button', { name: 'Review', exact: true }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('combobox', { name: /Application instance/ }).click();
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
  expect(visits).toEqual([source.id, cache.id, source.id]);
  await page.setViewportSize({ width: 360, height: 800 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
});
