import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { test, expect } from '../fixtures/auth';

type RecordFixture = {
  id: string; name?: string; title?: string; displayName?: string; dnsName?: string;
  userName?: string; ownerInstanceId?: string; targetId?: string; instances?: Array<{
    id: string; environmentId: string; dependencies?: Array<{ id: string }>;
  }>;
};

function demo(file: string): RecordFixture[] {
  return JSON.parse(readFileSync(resolve(__dirname, `../../../test-data/${file}.json`), 'utf8'));
}

test('every documentation detail page shows one heading and a usable trail without overflowing on a phone', async ({ authenticatedPage: page }, testInfo) => {
  test.setTimeout(90_000);
  const records = {
    application: demo('applications'),
    environment: demo('environments'),
    datastore: demo('datastores'),
    dependency: [],
    account: demo('accounts'),
    identity: demo('identities'),
    externalresource: demo('externalresources'),
    messagebroker: demo('messagebrokers'),
    platform: demo('platforms'),
    position: demo('positions'),
    risk: demo('risks'),
    tag: demo('tags'),
  };
  await page.route(/\/api\/[a-z]+\/?$/i, route => {
    const category = new URL(route.request().url()).pathname.split('/').filter(Boolean).at(-1)?.toLowerCase() as keyof typeof records;
    return Object.hasOwn(records, category) && route.request().method() === 'GET'
      ? route.fulfill({ json: records[category] })
      : route.continue();
  });

  const app = records.application.find(item => item.instances?.some(i => i.dependencies?.length))!;
  const instance = app.instances!.find(i => i.dependencies?.length)!;
  const dependency = instance.dependencies![0]!;
  const ownedIdentity = records.identity.find(item => !!item.ownerInstanceId)!;
  const datastoreIds = new Set(records.datastore.map(item => item.id));
  const account = records.account.find(item => datastoreIds.has(item.targetId!))!;
  const origin = '/view?q=payments&type=app';
  const pages = [
    { slug: 'app', id: app.id, title: app.name!, parents: [] },
    { slug: 'instance', id: instance.id, title: app.name!, parents: ['/view/app/' + app.id] },
    { slug: 'dependency', id: dependency.id, title: 'Dependency:', parents: ['/view/app/' + app.id, '/view/instance/' + instance.id] },
    { slug: 'datastore', id: records.datastore[0]!.id, title: records.datastore[0]!.name!, parents: [] },
    { slug: 'account', id: account.id, title: account.userName!, parents: ['/view/datastore/' + account.targetId] },
    { slug: 'identity', id: ownedIdentity.id, title: ownedIdentity.name!, parents: ['/view/instance/' + ownedIdentity.ownerInstanceId] },
    { slug: 'external', id: records.externalresource[0]!.id, title: records.externalresource[0]!.name!, parents: [] },
    { slug: 'message-broker', id: records.messagebroker[0]!.id, title: records.messagebroker[0]!.name!, parents: [] },
    { slug: 'platform', id: records.platform[0]!.id, title: (records.platform[0]!.displayName || records.platform[0]!.dnsName)!, parents: [] },
    { slug: 'risk', id: records.risk[0]!.id, title: records.risk[0]!.title!, parents: [] },
    { slug: 'position', id: records.position[0]!.id, title: records.position[0]!.name!, parents: [] },
    { slug: 'tag', id: records.tag[0]!.id, title: records.tag[0]!.name!, parents: [] },
  ];

  await page.setViewportSize({ width: 390, height: 844 });
  for (const sample of pages) {
    await test.step(sample.slug, async () => {
      await page.goto(`/view/${sample.slug}/${sample.id}?from=${encodeURIComponent(origin)}`);
      const title = page.locator('h1');
      await expect(title).toHaveCount(1);
      await expect(title).toContainText(sample.title);
      const trail = page.getByRole('navigation', { name: 'Breadcrumb' });
      await expect(trail.getByRole('link', { name: 'Documentation' })).toHaveAttribute('href', origin);
      await expect(trail.locator('[aria-current="page"]')).toBeVisible();
      for (const parent of sample.parents) {
        const link = trail.locator(`a[href^="${parent}?"]`);
        await expect(link).toHaveCount(1);
        const url = new URL((await link.getAttribute('href'))!, page.url());
        expect(url.searchParams.get('from')).toBe(origin);
      }
      await expect(page.getByRole('link', { name: 'Back to catalogue' })).toHaveAttribute('href', origin);
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
    });
  }

  await page.setViewportSize({ width: 1440, height: 1000 });
  await page.goto(`/view/app/${app.id}?from=${encodeURIComponent(origin)}`);
  const deployments = page.getByRole('region', { name: 'Deployments' });
  await expect(deployments.getByRole('link')).toHaveCount(app.instances!.length);
  await expect(page.getByRole('complementary', { name: 'Resource context' })).toHaveCount(0);
  await page.screenshot({ path: testInfo.outputPath('documentation-application.png'), animations: 'disabled' });
  await deployments.locator(`a[href^="/view/instance/${instance.id}"]`).click();
  await expect(page).toHaveURL(url => url.pathname === `/view/instance/${instance.id}` && url.searchParams.get('from') === origin);
  await page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('link', { name: app.name!, exact: true }).click();
  await expect(page).toHaveURL(url => url.pathname === `/view/app/${app.id}` && url.searchParams.get('from') === origin);
});
