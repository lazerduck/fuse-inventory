import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

const integrations = '**/api/KumaIntegration';
const applications = '**/api/Application';
const instanceHealth = '**/instances/*/health';
const unavailable = { status: 503, json: { message: 'Unavailable' } };
const app = {
  id: randomUUID(), name: 'Dispatch',
  instances: [{ id: randomUUID(), healthUri: 'https://dispatch.test/health' }],
};

for (const source of ['applications', 'integrations']) {
  test('Kuma dashboard recovers from unavailable ' + source + ' without false empty states', async ({ authenticatedPage: page }) => {
    let failing = true;
    await page.route(integrations, route => route.fulfill(failing && source === 'integrations'
      ? unavailable : { json: [{ id: randomUUID(), name: 'Dispatch monitors' }] }));
    await page.route(applications, route => route.fulfill(failing && source === 'applications'
      ? unavailable : { json: [app] }));
    await page.route(instanceHealth, route => route.fulfill({ json: { status: 'Down' } }));
    await page.goto('/kuma-dashboard');
    const error = page.getByRole('alert').filter({ hasText: /unavailable/i });
    await expect(error).toBeVisible();
    await expect(page.getByText(/No Kuma integrations|No monitored services/)).toHaveCount(0);
    await expect(page.getByText('Down: 0', { exact: true })).toHaveCount(0);
    failing = false;
    await error.getByRole('button', { name: 'Retry' }).click();
    await expect(page.getByText('Down: 1', { exact: true })).toBeVisible();
    await expect(page.getByText(app.name, { exact: true })).toBeVisible();
    failing = true;
    await page.getByRole('button', { name: 'Refresh', exact: true }).click();
    await expect(error).toBeVisible();
    await expect(page.getByText('Down: 1', { exact: true })).toHaveCount(0);
  });
}

test('Kuma dashboard distinguishes unreadable observations from a missing sample and retries', async ({ authenticatedPage: page }) => {
  await page.route(integrations, route => route.fulfill({ json: [{ id: randomUUID() }] }));
  await page.route(applications, route => route.fulfill({ json: [app] }));
  let status = 503;
  await page.route(instanceHealth, route => route.fulfill({ status, json: status === 200 ? { status: 'Up' } : {} }));
  await page.goto('/kuma-dashboard');
  await expect(page.getByText('Unknown: 1', { exact: true })).toBeVisible();
  const error = page.getByRole('alert').filter({ hasText: /unavailable/i });
  await expect(error).toBeVisible();
  status = 404;
  await error.getByRole('button', { name: 'Retry' }).click();
  await expect(error).toHaveCount(0);
  await expect(page.getByText('Unknown: 1', { exact: true })).toBeVisible();
  status = 200;
  await page.getByRole('button', { name: 'Refresh', exact: true }).click();
  await expect(page.getByText('Up: 1', { exact: true })).toBeVisible();
  await expect(page.getByText('Unknown: 0', { exact: true })).toBeVisible();
});
