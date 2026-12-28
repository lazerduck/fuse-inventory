import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

test('a scoped publish link can be followed from graph to queue to impact', async ({ authenticatedPage: page, adminApi }) => {
  const create = async (path: string, data: object) => {
    const response = await adminApi.post('/api/' + path, { data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  };
  const suffix = randomUUID().slice(0, 8);
  const env = await create('environment', { name: 'Channels ' + suffix });
  const broker = await create('messageBroker', {
    name: 'Events ' + suffix, kind: 'RabbitMQ', environmentId: env.id, queues: [{ name: 'orders.created' }, { name: 'invoices.created' }]
  });
  const app = await create('application', { name: 'Publisher ' + suffix });
  const instance = await create('application/' + app.id + '/instances', { environmentId: env.id });
  const worker = await create('application', { name: 'Billing ' + suffix });
  const other = await create('application/' + worker.id + '/instances', { environmentId: env.id });
  await create('application/' + worker.id + '/instances/' + other.id + '/dependencies', {
    targetKind: 'MessageBroker', targetId: broker.id, channelId: broker.queues[1].id, interaction: 'Consumes', authKind: 'None'
  });
  const errors: string[] = [];
  page.on('pageerror', err => errors.push(err.message));
  await page.goto('/graph?node=appi-' + instance.id);
  await page.getByRole('button', { name: 'Add dependency', exact: true }).click();
  const dialog = page.getByRole('dialog');
  for (const [field, option] of [
    ['Target kind', 'Message broker'], ['Target resource', broker.name], ['Interaction', 'Publishes to'],
    ['Queue or topic', 'orders.created'], ['Dependency severity', 'Partial']
  ]) {
    await dialog.getByRole('combobox', { name: field, exact: true }).click();
    await page.getByRole('option').filter({ hasText: option }).click();
  }
  await dialog.getByRole('textbox', { name: 'Purpose (optional)' }).fill('Sends a receipt');
  await dialog.getByRole('button', { name: 'Add dependency', exact: true }).click();
  await expect(dialog).toBeHidden();
  const inspector = page.getByRole('complementary', { name: 'Graph inspector' });
  await expect(inspector).toContainText('orders.created');
  await expect(inspector).toContainText('Sends a receipt');
  await expect(inspector.getByRole('link', { name: /orders.created/ })).toHaveAttribute('href',
    '/relationships?focus=channel-' + broker.id + '-' + broker.queues[0].id);
  const saved = await (await adminApi.get('/api/application/' + app.id)).json();
  expect(saved.instances[0].dependencies[0]).toMatchObject({
    channelId: broker.queues[0].id, interaction: 'Publishes', severity: 'Partial', purpose: 'Sends a receipt'
  });

  await page.goto('/view/instance/' + instance.id);
  const explorer = page.getByRole('region', { name: 'Inventory relationships' });
  await expect(explorer.getByRole('button', { name: /Show depends on relationships/ })).toContainText('orders.created');
  await explorer.getByRole('button', { name: /Show depends on relationships/ }).click();
  await expect(explorer.getByRole('button', { name: 'Dependencies', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await explorer.getByRole('button', { name: /Explore orders.created/ }).click();
  await expect(explorer.getByRole('heading', { name: 'orders.created' })).toBeVisible();
  await expect(explorer).not.toContainText(worker.name);
  await explorer.getByRole('link', { name: 'Full explorer' }).click();
  await expect(page).toHaveURL(/\/relationships\?focus=channel-/);
  await page.reload();
  await expect(explorer.getByRole('heading', { name: 'orders.created' })).toBeVisible();
  await expect(explorer.getByRole('button', { name: 'Explore ' + app.name })).toBeVisible();
  await explorer.getByRole('button', { name: 'Trace connection' }).click();
  await explorer.getByRole('combobox', { name: 'Connect to' }).fill(worker.name + ' ' + env.name);
  await page.getByRole('option').filter({ hasText: worker.name }).click();
  const path = page.getByRole('region', { name: 'Connection path' });
  await expect(path.getByRole('listitem')).toHaveCount(4);
  await expect(path.getByRole('listitem').nth(1)).toContainText(broker.name);
  await expect(path.getByRole('listitem').nth(2)).toContainText('invoices.created');
  await expect(path.getByRole('listitem').nth(3)).toContainText(worker.name);
  await page.reload();
  await expect(path.getByRole('listitem')).toHaveCount(4);
  await page.setViewportSize({ width: 375, height: 812 });
  await explorer.getByRole('button', { name: 'Reverse path' }).click();
  await expect(path.getByRole('listitem').first()).toContainText(worker.name);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  await path.getByRole('button', { name: 'Explore orders.created from path' }).click();
  await expect(path).toBeHidden();
  await page.getByRole('button', { name: 'Switch to dark theme' }).click();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(375);
  await explorer.getByRole('link', { name: 'Preview impact' }).click();
  await expect(page.getByText('Degraded', { exact: true })).toBeVisible();
  await expect(page.locator('.affected-card')).toHaveCount(1);
  await expect(page.locator('.affected-card')).toContainText(app.name);
  expect(errors).toEqual([]);
});

test('a subscription outage only affects its own consumers, while the topic includes publishers', async ({ authenticatedPage: page, adminApi }) => {
  const create = async (path: string, data: object) => {
    const response = await adminApi.post('/api/' + path, { data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  };
  const suffix = randomUUID().slice(0, 8);
  const environmentId = (await create('environment', { name: 'Topic ' + suffix })).id;
  const broker = await create('messageBroker', {
    name: 'Service Bus ' + suffix, kind: 'AzureServiceBus', environmentId,
    topics: [{ name: 'orders', subscribers: ['invoices', 'notifications'] }]
  });
  for (const [name, subscription] of [['Checkout', undefined], ['Invoice processor', 'invoices'], ['Notifier', 'notifications']]) {
    const app = await create('application', { name: name + ' ' + suffix });
    const instance = await create('application/' + app.id + '/instances', { environmentId });
    await create('application/' + app.id + '/instances/' + instance.id + '/dependencies', {
      targetKind: 'MessageBroker', targetId: broker.id, channelId: broker.topics[0].id, subscription,
      interaction: subscription ? 'Consumes' : 'Publishes', authKind: 'None', severity: 'Full'
    });
  }
  await page.goto('/view/message-broker/' + broker.id);
  await expect(page.getByText('1 documented publisher · 2 consumers')).toBeVisible();
  await page.getByRole('link', { name: 'invoices', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'invoices', exact: true })).toBeVisible();
  const subscriptionUrl = new URL(page.url());
  const preview = page.getByRole('link', { name: 'Preview impact' });
  await preview.click();
  await expect(page.locator('.selection-context')).toContainText('orders · ' + broker.name);
  await expect(page.getByRole('link', { name: 'Explore relationships' })).toHaveAttribute('href',
    '/relationships?focus=' + subscriptionUrl.searchParams.get('focus'));
  await expect(page.locator('.affected-card')).toHaveCount(1);
  await expect(page.locator('.affected-card')).toContainText('Invoice processor ' + suffix);
  await page.goBack();
  await page.getByRole('button', { name: /^Explore orders ·/ }).click();
  await expect(page.getByRole('heading', { name: 'orders', exact: true })).toBeVisible();
  await preview.click();
  await expect(page.locator('.affected-card')).toHaveCount(3);
});

test('a risk distinguishes its owner from its assigned approver in both directions', async ({ authenticatedPage: page, adminApi }) => {
  const create = async (path: string, data: object) => {
    const response = await adminApi.post('/api/' + path, { data });
    expect(response.ok(), await response.text()).toBeTruthy();
    return response.json();
  };
  const suffix = randomUUID().slice(0, 8);
  const application = await create('application', { name: 'Shop ' + suffix });
  const owner = await create('position', { name: 'Service owner ' + suffix });
  const approver = await create('position', { name: 'Change lead ' + suffix });
  const risk = await create('risk', {
    title: 'Recovery ' + suffix, impact: 'High', likelihood: 'Low', status: 'Identified',
    ownerPositionId: owner.id, approverPositionId: approver.id, targetType: 'Application', targetId: application.id
  });
  await page.goto('/view/risk/' + risk.id);
  const explorer = page.getByRole('region', { name: 'Inventory relationships' });
  await expect(explorer.getByRole('button', { name: /^Show risk owner relationships/ })).toContainText(owner.name);
  await expect(explorer.getByRole('button', { name: /^Show affects relationships/ })).toContainText(application.name);
  await explorer.getByRole('button', { name: /^Show risk approver relationships/ }).click();
  await expect(explorer.getByRole('button', { name: /Explore Service owner .*Owns risk/ })).toBeVisible();
  await explorer.getByRole('button', { name: /Explore Change lead .*Approver for/ }).click();
  await expect(explorer.getByRole('heading', { name: approver.name })).toBeVisible();
  await expect(explorer.getByRole('button', { name: /Explore Recovery .*Approver for/ })).toBeVisible();
  await explorer.getByRole('link', { name: 'Open record' }).click();
  await expect(page).toHaveURL(new RegExp('/view/position/' + approver.id));
  await expect(explorer.getByRole('button', { name: /^Show risks for approval relationships/ })).toContainText(risk.title);
});
