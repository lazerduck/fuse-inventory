import { type Locator } from '@playwright/test';
import { randomUUID } from 'node:crypto';
import { test, expect } from '../fixtures/auth';

async function expectInsideScreen(dialog: Locator) {
  await expect(dialog).toBeVisible();
  await expect.poll(() => dialog.evaluate(root => {
    // Fixed dialogs can clip on both edges without widening the document.
    const elements = root.querySelectorAll('.q-dialog__inner > *, button, input, textarea, [role=checkbox]');
    return Array.from(elements).filter(element => {
      const box = element.getBoundingClientRect();
      return box.width > 2 && (box.left < -1 || box.right > window.innerWidth + 1);
    }).map(element => element.getAttribute('aria-label') || element.tagName);
  })).toEqual([]);
}

for (const [path, action] of [
  ['/applications', 'Create Application'], ['/data-stores', 'Create Data Store'],
  ['/roles', 'Create Role'], ['/tags', 'Create Tag'],
  ['/kuma-integrations', 'Add Integration'], ['/sql-integrations', 'Add Integration'],
]) {
  test('creation dialog stays usable on a narrow phone at ' + path, async ({ authenticatedPage: page }) => {
    await page.setViewportSize({ width: 320, height: 680 });
    await page.goto(path);
    await page.getByRole('button', { name: action, exact: true }).click();
    const dialog = page.getByRole('dialog');
    await expectInsideScreen(dialog);
    await dialog.getByRole('button', { name: 'Cancel', exact: true }).click();
    await expect(dialog).toBeHidden();
  });
}

test('phone toolbar stays aligned and a tag draft survives width changes', async ({ authenticatedPage: page, adminApi }) => {
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  const writes: string[] = [];
  page.on('request', request => {
    if (request.method() === 'POST' && /\/api\/tag$/i.test(request.url())) writes.push(request.url());
  });
  await page.setViewportSize({ width: 320, height: 800 });
  await page.goto('/tags');
  const create = page.getByRole('button', { name: 'Create Tag', exact: true });
  await expect(create).toBeVisible();
  await expect(page.getByTestId('auth-button')).toHaveAccessibleName('Log out');
  const aligned = () => expect.poll(() => page.locator('.app-header .q-toolbar').evaluate(toolbar => {
    const centres = Array.from(toolbar.querySelectorAll('button')).map(button => {
      const bounds = button.getBoundingClientRect();
      return bounds.y + bounds.height / 2;
    });
    return Math.max(...centres) - Math.min(...centres);
  })).toBeLessThan(1);
  await aligned();
  const name = 'Resize ' + randomUUID().slice(0, 8);
  const form = page.getByRole('dialog').first();
  const field = form.getByLabel('Name', { exact: true });
  await create.click();
  await field.fill(name);
  for (const width of [360, 768, 320]) {
    await page.setViewportSize({ width, height: 800 });
    await expectInsideScreen(form);
    await aligned();
    await expect(field).toHaveValue(name);
  }
  await form.getByRole('button', { name: 'Cancel', exact: true }).click();
  await page.getByRole('button', { name: 'Keep editing' }).click();
  await expect(field).toHaveValue(name);
  await form.getByRole('button', { name: 'Cancel', exact: true }).click();
  await page.getByRole('button', { name: 'Discard changes' }).click();
  await expect(form).toBeHidden();
  expect(writes).toHaveLength(0);

  await create.click();
  await field.fill(name);
  const [response] = await Promise.all([
    page.waitForResponse(r => r.request().method() === 'POST' && /\/api\/tag$/i.test(r.url())),
    form.getByRole('button', { name: 'Create', exact: true }).click(),
  ]);
  expect(response.ok()).toBe(true);
  const tag = await response.json();
  try {
    await expect(form).toBeHidden();
    expect(tag.name).toBe(name);
    expect(writes).toHaveLength(1);
    expect(errors).toEqual([]);
  } finally {
    expect((await adminApi.delete('/api/tag/' + tag.id)).ok()).toBe(true);
  }
});

test('a dialog does not leave a desktop gutter after resizing to a phone', async ({ authenticatedPage: page }) => {
  await page.setViewportSize({ width: 1024, height: 710 });
  await page.goto('/platforms');
  const toggle = page.getByRole('button', { name: 'Toggle navigation' });
  await expect(toggle).toHaveAttribute('aria-expanded', 'true');
  await page.getByRole('button', { name: 'Create Platform' }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog).toBeVisible();
  await page.setViewportSize({ width: 360, height: 820 });
  await expectInsideScreen(dialog);
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(toggle).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('.q-page-container')).toHaveCSS('padding-left', '0px');
});

for (const kind of ['account', 'identity']) {
  test(kind + ' clone recovers after target lookup fails on a phone', async ({ authenticatedPage: page, adminApi }) => {
    const cleanup: string[] = [];
    const suffix = randomUUID().slice(0, 8);
    async function create(path: string, data: object) {
      const response = await adminApi.post('/api/' + path, { data });
      expect(response.ok()).toBeTruthy();
      const { id } = await response.json();
      if (!path.includes('/instances')) cleanup.push('/api/' + path + '/' + id);
      return id as string;
    }
    try {
      const source = await create('environment', { name: 'Live ' + suffix });
      const target = await create('environment', { name: 'Test ' + suffix });
      const app = await create('application', { name: 'Client ' + suffix });
      const instances = 'application/' + app + '/instances';
      const origin = await create(instances, { environmentId: source, version: '1' });
      await create(instances, { environmentId: target, version: '1' });
      const id = await create(kind, kind === 'account'
        ? { userName: 'User' + suffix, targetKind: 'Application', targetId: origin, authKind: 'UserPassword', secretBinding: { kind: 'None' }, grants: [] }
        : { name: 'Worker' + suffix, kind: 'Custom', ownerInstanceId: origin, assignments: [] });
      await page.route('**/' + id + '/clone-targets', route => route.fulfill({ status: 503, json: {} }), { times: 1 });
      await page.setViewportSize({ width: 360, height: 740 });
      await page.goto('/' + (kind === 'account' ? 'accounts' : 'identities') + '/' + id + '/edit');
      await page.getByRole('button', { name: 'Clone across environments', exact: true }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog.getByRole('alert')).toContainText('Could not load');
      const submit = dialog.getByRole('button', { name: kind === 'account' ? /^Review .*cop/ : 'Clone', exact: true });
      await expect(submit).toBeDisabled();
      await dialog.getByRole('button', { name: 'Retry' }).click();
      await dialog.getByRole('checkbox', { name: 'Test ' + suffix }).click();
      await expect(submit).toBeEnabled();
      await expectInsideScreen(dialog);
      await dialog.getByRole('button', { name: 'Cancel' }).click();
      if (kind === 'account') await page.getByRole('button', { name: 'Discard changes' }).click();
      await expect(dialog).toBeHidden();
    } finally {
      for (const path of cleanup.reverse()) expect((await adminApi.delete(path)).ok()).toBeTruthy();
    }
  });
}
