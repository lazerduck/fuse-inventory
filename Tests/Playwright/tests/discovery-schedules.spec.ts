import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

test('a schedule starts in review mode and needs a trusted record to enable automatic links', async ({ authenticatedPage: page }) => {
  const source = { id: randomUUID(), provider: 'postgresql', name: 'Orders database' };
  const trusted = { id: randomUUID(), name: 'orders_reader', scope: 'cluster' };
  const id = randomUUID();
  let revision = randomUUID();
  const saved: Record<string, unknown>[] = [];
  await page.route('**/api/Discovery', route => route.fulfill({ json: [{
    source, options: [trusted], canConfigure: true, canAutomate: true, findings: [],
    schedule: saved.length ? { ...saved.at(-1), id, revision } : undefined
  }] }));
  await page.route('**/api/Discovery/schedules', route => {
    expect(route.request().method()).toBe('PUT');
    saved.push(route.request().postDataJSON());
    revision = randomUUID();
    return route.fulfill({ status: 204 });
  });
  await page.goto('/discovery?tab=schedules');
  await page.getByRole('button', { name: 'Set up', exact: true }).click();
  const dialog = page.getByRole('dialog');
  const automatic = dialog.getByRole('switch', { name: 'Auto-accept links' });
  const save = dialog.getByRole('button', { name: 'Save schedule' });
  await expect(automatic).not.toBeChecked();
  await expect(dialog).toContainText('Daily');
  await save.click();
  expect(saved[0]).toMatchObject({ integrationId: source.id, intervalMinutes: 1440, autoAcceptAfter: 0, trustedIds: [] });
  const expected = revision;
  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await automatic.click();
  await expect(save).toBeDisabled();
  await dialog.getByRole('combobox', { name: 'Trusted logins' }).press('Enter');
  await page.getByRole('option', { name: /orders_reader/ }).click();
  await page.keyboard.press('Escape');
  await page.setViewportSize({ width: 360, height: 780 });
  await expect(save).toBeInViewport();
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await save.click();
  await expect(dialog).toHaveCount(0);
  expect(saved[1]).toMatchObject({ autoAcceptAfter: 2, trustedIds: [trusted.id], expectedRevision: expected });
  await expect(page.getByRole('article')).toContainText('Auto-accept · 2 checks');
});

test('review queue explains evidence and prevents stale or dismissed previews from confirming', async ({ authenticatedPage: page }) => {
  const source = { id: randomUUID(), provider: 'rabbitmq', name: 'Events', targetId: randomUUID() };
  const id = randomUUID(), instanceId = randomUUID(), inventoryId = randomUUID();
  const item = { kind: 'queue', name: 'orders.created', scope: 'east', coverage: 'complete' };
  let revision = randomUUID(), decision = 'Pending', confirmations = 0;
  const checkedAt = new Date().toISOString();
  await page.route('**/api/relationships', route => route.fulfill({ json: { resources: [], links: [], readableKinds: [] } }));
  await page.route('**/api/Discovery', route => route.fulfill({ json: [{
    source, canDecide: true, schedule: { id: randomUUID(), intervalMinutes: 15, autoAcceptAfter: 2 },
    findings: [{
      id, revision, decision, firstSeen: checkedAt, lastSeen: checkedAt, current: true, sightings: 3, consecutive: 1,
      candidate: { item, match: 'Linked', inventoryId },
      link: { item, application: 'Order Worker', destination: 'Events', instanceId, observations: 2, disposition: 'Suggested' }
    }]
  }] }));
  await page.route('**/api/Discovery/findings/**', route => {
    const body = route.request().postDataJSON();
    expect(body.revision).toBe(revision);
    decision = body.dismiss ? 'Dismissed' : 'Pending';
    revision = randomUUID();
    return route.fulfill({ status: 204 });
  });
  await page.route('**/api/IntegrationReviews/imports/preview', route => {
    const selection = route.request().postDataJSON();
    expect(selection).toMatchObject({ findingId: id, findingRevision: revision, requireEvidence: true, instanceId, interaction: 'Consumes' });
    return route.fulfill({ json: { selection, destination: 'Events', existingId: inventoryId, linkDependency: true, confirmationToken: 'proof' } });
  });
  await page.route('**/api/IntegrationReviews/imports/confirm', route => {
    confirmations++;
    return route.fulfill({ status: 409, json: { error: 'This finding changed. Refresh the review queue.' } });
  });
  await page.goto('/discovery?tab=queue');
  const queue = page.getByRole('region', { name: 'Review queue' });
  const finding = queue.getByRole('article');
  await expect(finding).toContainText('1 of 2 checks');
  await finding.getByRole('button', { name: 'Evidence' }).click();
  await expect(finding).toContainText('2 active consumers');
  await finding.getByRole('button', { name: 'Dismiss orders.created' }).click();
  await expect(finding).toHaveCount(0);
  await queue.getByRole('button', { name: /Dismissed 1/ }).click();
  await expect(finding.getByRole('button', { name: 'Review', exact: true })).toHaveCount(0);
  await finding.getByRole('button', { name: 'Reopen' }).click();
  await expect(finding).toHaveCount(0);
  await queue.getByRole('button', { name: /To review 1/ }).click();
  await page.setViewportSize({ width: 360, height: 800 });
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
  await finding.getByRole('button', { name: 'Review', exact: true }).click();
  const dialog = page.getByRole('dialog');
  const confirm = dialog.getByRole('button', { name: 'Confirm link' });
  await confirm.click();
  await expect(dialog.getByRole('alert')).toContainText('This finding changed');
  await expect(confirm).toHaveCount(0);
  expect(confirmations).toBe(1);
});

test('inspection opens the matching schedule, and a decision link opens the accepted evidence', async ({ authenticatedPage: page }) => {
  const source = { id: randomUUID(), provider: 'postgresql', name: 'Orders database', targetId: randomUUID() };
  const instanceId = randomUUID(), findingId = randomUUID(), dependencyId = randomUUID();
  const accountId = randomUUID(), checkedAt = new Date().toISOString();
  const item = { name: 'orders_reader', kind: 'account', scope: 'cluster', coverage: 'complete' };
  const candidate = { item, match: 'Linked', inventoryId: accountId };
  const from = 'appi-' + instanceId;
  await page.route('**/api/Discovery', route => route.fulfill({ json: [{
    source, canConfigure: true, canAutomate: true, schedule: { id: randomUUID(), revision: randomUUID(), intervalMinutes: 60 },
    findings: [{
      id: findingId, revision: randomUUID(), candidate, decision: 'AutoAccepted', decidedAt: checkedAt,
      link: { item, instanceId, application: 'Order Worker', observations: 2, disposition: 'Suggested' },
      ruleNote: 'Verified again after 2 scheduled scans.'
    }]
  }] }));
  await page.route('**/api/IntegrationReviews/catalog', route => route.fulfill({ json: [{ provider: source.provider, sources: [source] }] }));
  await page.route('**/api/IntegrationReviews/imports/compare?**', route => route.fulfill({ json: {
    coverage: 'complete', checkedAt, candidates: [candidate]
  } }));
  await page.route('**/api/relationships', route => route.fulfill({ json: {
    resources: [
      { key: from, kind: 'Instance', name: 'Order Worker', id: instanceId },
      { key: 'ds-' + source.targetId, kind: 'DataStore', name: 'Orders', id: source.targetId }
    ], readableKinds: ['Instance', 'DataStore'], links: [{
      source: from, target: 'ds-' + source.targetId, type: 'DependsOn', dependencyId,
      dependency: { id: dependencyId, targetKind: 'DataStore', targetId: source.targetId, discoveryConfirmedAt: checkedAt },
      discovery: { findingId, automatic: true }
    }]
  } }));
  await page.goto('/discovery');
  await page.getByRole('button', { name: 'Inspect', exact: true }).click();
  await page.getByRole('link', { name: 'Edit schedule' }).click();
  await expect(page.getByRole('dialog')).toContainText('Orders database');
  await expect(page).toHaveURL(/\/discovery\?tab=schedules$/);
  await page.getByRole('button', { name: 'Cancel', exact: true }).click();
  await page.reload();
  await expect(page.getByRole('article', { name: 'Schedule for Orders database' })).toBeVisible();
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await page.goto('/relationships?focus=' + from);
  const evidence = page.getByRole('link', { name: 'View discovery evidence for Orders' });
  await expect(evidence).toHaveAttribute('href', '/discovery?tab=queue&finding=' + findingId);
  await evidence.click();
  const finding = page.getByRole('article', { name: 'Finding for orders_reader' });
  await expect(finding).toContainText('Verified again after 2 scheduled scans.');
  await page.reload();
  await expect(finding).toContainText('Auto-accepted');
  await expect(finding.getByRole('button', { name: 'Evidence' })).toHaveAttribute('aria-expanded', 'true');
});
