import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

import { mockNetwork, mockSignedInUser } from './mocks';
import { readLive, watchPage } from './watchPage';

/** Pages that are only in the host. The admin app has no menu and footer. */
const HOST_PAGE = { path: '/no-such-app', text: 'is not available' };
// It sends a signed-in person to the home page.
const HOST_PAGE_WITHOUT_MENU = { path: '/login', text: 'Shop by Category' };

const REMOTE_APPS = [
  { path: '/store', text: 'Smoke Lamp' },
  { path: '/store/product/p1', text: 'Description' },
  { path: '/checkout', text: 'Order Summary' },
  { path: '/account/orders', text: '1 Smoke Street' },
  { path: '/admin', text: 'Total Products' },
  { path: '/admin/activities', text: 'Activit' },
];

/** Opens a page without a reload, as the links of the host do. */
async function openInside(page: Page, path: string, text: string) {
  await page.evaluate((url) => {
    window.history.pushState({}, '', url);
    window.dispatchEvent(new PopStateEvent('popstate', { state: {} }));
  }, path);
  await expect(page.getByText(text).first()).toBeVisible({ timeout: 8_000 });
}

async function openHome(page: Page) {
  await openInside(page, '/', 'Shop by Category');
  await expect(page.getByText('Smoke Lamp').first()).toBeVisible();
}

/**
 * The home page has long timers for its data. How long they are depends on the
 * age of the data, so this counts them without the time.
 */
async function readKinds(page: Page) {
  const live = await readLive(page);
  return live
    .map(({ what }) => what.replace(/^timeout \d+$/, 'timeout'))
    .sort();
}

/** Waits until the home page has started all its own timers. */
async function readSettled(page: Page) {
  let last = await readKinds(page);
  await expect(async () => {
    const previous = last;
    await page.waitForTimeout(400);
    last = await readKinds(page);
    expect(last).toEqual(previous);
  }).toPass({ timeout: 8_000 });
  return last;
}

test.beforeEach(async ({ page }) => {
  await watchPage(page);
  await mockNetwork(page);
  await mockSignedInUser(page, ['customer', 'admin']);
  await page.goto('/');
  await expect(page.getByText('Shop by Category')).toBeVisible({
    timeout: 20_000,
  });
  await expect(page.getByText('Smoke User').first()).toBeVisible();
});

for (const { path, text } of REMOTE_APPS) {
  test(`nothing of ${path} stays after the customer leaves it`, async ({
    page,
  }) => {
    // After another page, the home page keeps fewer timers of its own.
    const hostPage = path.startsWith('/admin')
      ? HOST_PAGE_WITHOUT_MENU
      : HOST_PAGE;
    await openInside(page, hostPage.path, hostPage.text);
    await openHome(page);
    const before = await readSettled(page);

    await openInside(page, path, text);
    // Without this, the test could pass because it sees nothing.
    await expect
      .poll(async () => (await readKinds(page)).join())
      .toMatch(/listener window popstate.*root mfe-/);
    await openHome(page);

    await expect.poll(() => readKinds(page)).toEqual(before);
  });
}

test('leaving an app stops the requests that load its data', async ({
  page,
}) => {
  // This request gets no answer.
  await page.route('**/Order/smoke-sub*', () => undefined);
  const failed = page.waitForEvent('requestfailed', (request) =>
    request.url().includes('/Order/smoke-sub')
  );
  const started = page.waitForRequest('**/Order/smoke-sub*');
  await openInside(page, '/account/orders', 'Order');
  await started;
  await openInside(page, '/', 'Shop by Category');

  expect((await failed).failure()?.errorText).toBe('net::ERR_ABORTED');
});
