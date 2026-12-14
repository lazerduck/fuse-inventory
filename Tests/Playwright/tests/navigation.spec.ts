import { test, expect } from '../fixtures/auth';

test('mobile navigation contains keyboard focus until dismissed', async ({ authenticatedPage: page }) => {
  await page.setViewportSize({ width: 360, height: 800 });
  await page.goto('/tags');
  const toggle = page.getByRole('button', { name: 'Toggle navigation' });
  const drawer = page.getByRole('navigation', { name: 'Primary' });
  const home = drawer.getByRole('link', { name: 'Home', exact: true });
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await toggle.focus();
  await page.keyboard.press('Enter');
  await expect(home).toBeFocused();
  await expect(home).toBeInViewport();
  await page.keyboard.press('Shift+Tab');
  await expect(home).not.toBeFocused();
  await expect.poll(() => drawer.evaluate(element => element.contains(document.activeElement))).toBe(true);
  await page.keyboard.press('Tab');
  await expect(home).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(toggle).toBeFocused();
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('link', { name: 'Fuse Inventory home' })).toBeFocused();
});

test('a stale link provides a working route to the overview', async ({ authenticatedPage: page }) => {
  await page.goto('/retired/inventory/page?old=1');
  await expect(page.getByRole('heading', { name: 'Page not found' })).toBeVisible();
  await page.getByRole('link', { name: 'Return to overview' }).click();
  await expect(page.getByRole('heading', { name: 'Estate overview' })).toBeVisible();
});
