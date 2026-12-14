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
