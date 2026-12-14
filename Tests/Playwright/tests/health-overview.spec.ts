import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

const endpoint = '**/api/health-monitoring';
const item = {
  applicationName: 'Parcel tracking', instanceId: randomUUID(), applicationId: randomUUID(),
  environmentId: randomUUID(), environmentName: 'Test', provider: 'Kuma', state: 'Unhealthy',
  checkedAt: new Date().toISOString(), healthUrl: 'https://parcel.test/Health',
};
const overview = {
  provider: 'Kuma', providerAvailable: true, healthy: 0, unhealthy: 1, unknown: 0, results: [item],
};
const unavailable = { status: 503, json: { error: 'Temporarily unavailable' } };

test.beforeEach(async ({ authenticatedPage: page }) => {
  await page.route(/\/api\/appsettings\/?$/i, async route => {
    const response = await route.fetch();
    await route.fulfill({ response, json: { ...await response.json(), healthCheckProvider: 'Kuma' } });
  });
});

test('Service Health separates a failed read from a verified empty inventory', async ({ authenticatedPage: page }) => {
  let calls = 0;
  await page.route(endpoint, route => ++calls === 1
    ? route.fulfill(unavailable)
    : route.fulfill({ json: { ...overview, unhealthy: 0, results: [] } }));
  await page.goto('/health');
  const cards = page.locator('.summary-card .text-h4');
  await expect(page.getByText(/Health data is unavailable/i)).toBeVisible();
  await expect(cards).toHaveCount(0);
  await expect(page.getByText(/No health results/)).toHaveCount(0);
  await page.getByRole('button', { name: 'Retry', exact: true }).click();
  await expect(cards).toHaveText(['0', '0', '0', '0']);
});

test('Service Health hides a previous result when refresh fails', async ({ authenticatedPage: page }) => {
  let failed = false;
  await page.route(endpoint, route => route.fulfill(failed ? unavailable : { json: overview }));
  await page.goto('/health');
  const service = page.getByText(item.applicationName);
  await expect(service).toBeVisible();
  failed = true;
  await page.getByRole('button', { name: 'Refresh service health' }).click();
  await expect(page.getByText(/Health data is unavailable/i)).toBeVisible();
  await expect(service).toHaveCount(0);
  await expect(page.locator('.summary-card')).toHaveCount(0);
  failed = false;
  await page.getByRole('button', { name: 'Retry', exact: true }).click();
  await expect(service).toBeVisible();
});

test('an unavailable Kuma provider cannot report a previous check as current', async ({ authenticatedPage: page }) => {
  await page.route(endpoint, route => route.fulfill({ json: {
    ...overview, providerAvailable: false, unavailableReason: 'No Uptime Kuma integration is configured.',
  } }));
  await page.goto('/health');
  await expect(page.getByText(/No Uptime Kuma integration/)).toBeVisible();
  await expect(page.locator('.summary-card')).toHaveCount(0);
  await expect(page.getByText(item.applicationName)).toHaveCount(0);
});

test('a failed Kuma poll explains the outage while other readings stay visible', async ({ authenticatedPage: page }) => {
  const other = { ...item, instanceId: randomUUID(), applicationName: 'Warehouse', state: 'Healthy' };
  const missing = { ...item, state: 'Unknown', failureCategory: 'kuma-unavailable', checkedAt: undefined };
  let failed = true;
  await page.route(endpoint, route => route.fulfill({ json: {
    ...overview, healthy: 1, unhealthy: failed ? 0 : 1, unknown: failed ? 1 : 0,
    results: [failed ? missing : item, other],
  } }));
  await page.route(endpoint + '/instances/*/history', route => route.fulfill({ json: [] }));
  await page.goto('/health');
  const alert = page.getByRole('alert').filter({ hasText: 'Kuma metrics are unavailable' });
  const row = page.locator('.q-expansion-item').filter({ hasText: item.applicationName });
  await expect(alert).toBeVisible();
  await expect(page.locator('.summary-card .text-h4')).toHaveText(['1', '0', '1', '2']);
  await expect(page.locator('.q-expansion-item').filter({ hasText: 'Warehouse' })).toContainText('Healthy');
  await row.getByRole('button', { name: /Parcel tracking.*Unknown.*No reading/ }).click();
  await expect(row.getByText(/check the Kuma connection/i)).toBeVisible();
  await expect(row.getByText(/exactly one Kuma monitor|kuma-unavailable/)).toHaveCount(0);

  failed = false;
  await page.getByRole('button', { name: 'Refresh service health' }).click();
  await expect(alert).toHaveCount(0);
  await expect(row.getByText('Unhealthy', { exact: true })).toBeVisible();
  await expect(row.getByText('No reading', { exact: true })).toHaveCount(0);
});

test('a missing Kuma match is unknown without a fabricated check time', async ({ authenticatedPage: page }) => {
  const missing = { ...item, state: 'Unknown', failureCategory: 'monitor-not-found', checkedAt: undefined };
  await page.route(endpoint, route => route.fulfill({ json: {
    ...overview, unhealthy: 0, unknown: 1, results: [missing],
  } }));
  await page.route(endpoint + '/instances/*/history', route => route.fulfill({ json: [] }));
  await page.goto('/health');
  const row = page.locator('.q-expansion-item').filter({ hasText: item.applicationName });
  await expect(row.getByText('Unknown', { exact: true })).toBeVisible();
  await expect(row.getByText('No reading', { exact: true })).toBeVisible();
  await expect(row.getByText('Pending', { exact: true })).toHaveCount(0);
  await row.getByRole('button', { name: /Parcel tracking.*Unknown.*No reading/ }).click();
  await expect(row.getByText(/exactly one Kuma monitor/)).toBeVisible();
  await expect(row.getByText('monitor-not-found')).toHaveCount(0);
});

test('Service Health distinguishes a pending check from a failure and updates the expanded row', async ({ authenticatedPage: page }) => {
  const pending = { ...item, state: 'Unknown', failureCategory: 'pending', checkedAt: undefined };
  await page.route(endpoint, route => route.fulfill({ json: {
    ...overview, results: [{ ...item, failureCategory: 'timeout' }],
  } }));
  await page.route(endpoint, route => route.fulfill({ json: {
    ...overview, unhealthy: 0, unknown: 1, results: [pending],
  } }), { times: 1 });
  let reads = 0;
  await page.route(endpoint + '/instances/*/history', route => route.fulfill({ json: ++reads === 1 ? [] : [
    { id: randomUUID(), instanceId: item.instanceId, previousState: 'Healthy', state: 'Unhealthy', checkedAt: item.checkedAt },
  ] }));
  await page.goto('/health');
  await page.getByText(item.applicationName).click();
  const row = page.locator('.q-expansion-item').filter({ hasText: item.applicationName });
  await expect(row.getByText('Pending', { exact: true })).toBeVisible();
  await expect.soft(row.getByText('Failure', { exact: true })).toHaveCount(0, { timeout: 1000 });
  await expect(row.getByText('No state changes recorded.')).toBeVisible();
  await page.getByRole('button', { name: 'Refresh service health' }).click();
  await expect(row.getByText('Unhealthy', { exact: true })).toBeVisible();
  await expect(row.getByText('Pending', { exact: true })).toHaveCount(0);
  await expect(row).toContainText('timeout');
  await expect(row.getByText('Healthy → Unhealthy')).toBeVisible();
});

test('Service Health restores the list when the search clear button is used', async ({ authenticatedPage: page }) => {
  await page.route(endpoint, route => route.fulfill({ json: overview }));
  await page.goto('/health');
  await expect(page.getByText(item.applicationName)).toBeVisible();
  await page.getByPlaceholder('Search applications or instances').fill('No such application');
  await expect(page.getByText('No health results match these filters.')).toBeVisible();
  await page.locator('.q-input .q-field__focusable-action').click();
  await expect(page.getByText(item.applicationName)).toBeVisible();
});

test('Service Health retries a failed history request before saying there were no changes', async ({ authenticatedPage: page }) => {
  await page.route(endpoint, route => route.fulfill({ json: overview }));
  let calls = 0;
  await page.route(endpoint + '/instances/*/history', route =>
    route.fulfill(++calls === 1 ? unavailable : { json: [] }));
  await page.goto('/health');
  await page.getByText(item.applicationName).click();
  await expect(page.getByText(/State history is unavailable/i)).toBeVisible();
  await expect(page.getByText('No state changes recorded.')).toHaveCount(0);
  await page.getByRole('button', { name: 'Retry', exact: true }).click();
  await expect(page.getByText('No state changes recorded.')).toBeVisible();
});

test('Service Health buttons identify the monitor and open only its history from the keyboard', async ({ authenticatedPage: page }) => {
  const live = {
    ...item, instanceId: randomUUID(), environmentName: 'Live', environmentId: randomUUID(),
    healthUrl: 'https://parcel.test/health', state: 'Healthy',
  };
  await page.route(endpoint, route => route.fulfill({ json: { ...overview, healthy: 1, results: [item, live] } }));
  const histories: string[] = [];
  await page.route(endpoint + '/instances/*/history', route => {
    histories.push(route.request().url().split('/').at(-2)!);
    return route.fulfill({ json: [] });
  });
  await page.goto('/health');
  await expect(page.getByText(item.applicationName, { exact: true })).toHaveCount(2);
  const failed = page.getByRole('button', { name: /Parcel tracking.*Test.*parcel\.test\/Health.*Unhealthy/ });
  const healthy = page.getByRole('button', { name: /Parcel tracking.*Live.*parcel\.test\/health.*Healthy/ });
  await expect(failed).toHaveAttribute('aria-expanded', 'false');
  await expect(healthy).toHaveAttribute('aria-expanded', 'false');
  await failed.focus();
  await page.keyboard.press('Enter');
  await expect(failed).toHaveAttribute('aria-expanded', 'true');
  await expect(page.getByText('No state changes recorded.')).toBeVisible();
  expect(histories).toEqual([item.instanceId]);
  await expect(healthy).toHaveAttribute('aria-expanded', 'false');
  await page.keyboard.press('Space');
  await expect(failed).toHaveAttribute('aria-expanded', 'false');
});
