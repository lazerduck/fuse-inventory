import { randomUUID } from 'node:crypto';
import type { Locator } from '@playwright/test';
import { test, expect } from '../fixtures/auth';

// These checks use opaque text on solid surfaces. Fail explicitly on translucent
// backgrounds, which would require compositing before comparing luminance.
async function contrastRatio(label: Locator) {
  return label.evaluate(element => {
    function luminance(value: string) {
      const rgb = value.match(/^rgb\((\d+), (\d+), (\d+)\)$/);
      if (!rgb) throw new Error('Expected opaque sRGB, received ' + value);
      const [red, green, blue] = rgb.slice(1).map(channel => Number(channel) / 255)
        .map(c => c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
      return 0.2126 * red + 0.7152 * green + 0.0722 * blue;
    }
    let surface: Element | null = element;
    while (surface && getComputedStyle(surface).backgroundColor === 'rgba(0, 0, 0, 0)') {
      surface = surface.parentElement;
    }
    if (!surface) throw new Error('No opaque surface');
    const text = luminance(getComputedStyle(element).color);
    const background = luminance(getComputedStyle(surface).backgroundColor);
    return (Math.max(text, background) + 0.05) / (Math.min(text, background) + 0.05);
  });
}

for (const theme of ['light', 'dark']) {
  test('audit text and instance actions are readable in ' + theme + ' mode', async ({ authenticatedPage: page, adminApi }) => {
    const suffix = randomUUID().slice(0, 8);
    const app = await (await adminApi.post('/api/application', { data: { name: 'Review ' + suffix } })).json();
    const env = await (await adminApi.post('/api/environment', { data: { name: 'Inspection ' + suffix } })).json();
    const instance = await (await adminApi.post('/api/application/' + app.id + '/instances', {
      data: { environmentId: env.id, version: '1.0' },
    })).json();

    await page.addInitScript(value => localStorage.setItem('fuse-theme-preference', value), theme);
    await page.goto('/audit-logs');
    const subtitle = page.getByText('View and search all audit events in the system', { exact: true });
    await expect(subtitle).toBeVisible();
    await expect.soft.poll(() => contrastRatio(subtitle), { timeout: 2000 }).toBeGreaterThanOrEqual(4.5);

    await page.goto('/insights/documentation-completeness');
    await page.getByPlaceholder('Search alerts...').fill(suffix);
    const row = page.getByRole('row').filter({ hasText: app.name }).filter({ hasText: 'Health URI is not set' });
    const action = row.getByRole('button', { name: /Open Instance/ });
    await expect(action).toBeEnabled();
    await expect.soft.poll(() => contrastRatio(action), { timeout: 2000 }).toBeGreaterThanOrEqual(4.5);
    await action.focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(new RegExp('/applications/' + app.id + '/instances/' + instance.id + '$'));
  });
}

test('a yellow tag uses readable text in both themes', async ({ authenticatedPage: page, adminApi }) => {
  const name = 'Harness-' + randomUUID().slice(0, 8);
  const tag = await (await adminApi.post('/api/tag', { data: { name, color: 'Yellow' } })).json();
  const app = await adminApi.post('/api/application', { data: { name: 'Card reader ' + name, tagIds: [tag.id] } });
  expect(app.ok()).toBeTruthy();
  await page.goto('/applications');
  await page.getByRole('textbox', { name: 'Search applications' }).fill(name);
  const chip = page.locator('tbody .tag-chip').getByText(name, { exact: true });
  await expect(chip).toBeVisible();
  await expect.poll(() => contrastRatio(chip)).toBeGreaterThanOrEqual(4.5);
  await page.getByRole('button', { name: 'Switch to dark theme', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Switch to light theme' })).toBeVisible();
  await expect.poll(() => contrastRatio(chip)).toBeGreaterThanOrEqual(4.5);
});
