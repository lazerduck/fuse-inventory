import { test, expect } from '../fixtures/auth';

const stateRequest = /\/api\/security\/state\/?$/i;
const routes = [
  { path: '/activities', title: 'Activities', reads: ['activity'] },
  { path: '/audit-logs', title: 'Audit Logs', reads: ['audit', 'audit/actions', 'audit/areas'] },
  { path: '/logs', title: 'Logs', reads: ['logging', 'logging/counts', 'logging/areas'] },
  { path: '/', title: 'Estate overview', reads: ['activity', 'risk', 'application'] },
  { path: '/roles', title: 'Roles', reads: ['role'] },
  { path: '/security', title: 'Security', reads: ['role', 'security/accounts'] },
];

for (const { path, title, reads } of routes) {
  test('late session restoration loads ' + title + ' without a manual refresh', async ({ authenticatedPage: page }) => {
    let release!: () => void;
    const restored = new Promise<void>(resolve => { release = resolve; });
    await page.route(stateRequest, async route => {
      await restored;
      await route.continue();
    });
    const requests: string[] = [];
    page.on('response', response => {
      const route = new URL(response.url()).pathname.toLowerCase();
      if (response.ok() && response.request().method() === 'GET') requests.push(route);
    });
    try {
      await page.goto(path);
      await expect(page.locator('.q-page-container').getByText(title, { exact: true }).first()).toBeVisible();
    } finally {
      release();
    }
    await expect.poll(() => requests, { timeout: 5000 }).toEqual(expect.arrayContaining(reads.map(read => '/api/' + read)));
  });
}
