import { expect, test } from '@playwright/test';
import { watchOutsideScripts } from './outsideScripts';

import {
  ACCESS_TOKEN,
  mockNetwork,
  mockProvider,
  mockSignedInUser,
} from './mocks';

const pages = [
  { name: 'host', path: '/', text: 'Shop by Category' },
  { name: 'store', path: '/store', text: 'Smoke Lamp', port: 4201 },
  { name: 'checkout', path: '/checkout', text: 'Order Summary', port: 4202 },
  { name: 'account', path: '/account', text: 'My Profile', port: 4203 },
  { name: 'order history', path: '/account/orders', text: '1 Smoke Street', port: 4203 },
  { name: 'admin', path: '/admin', text: 'Total Products', port: 4204 },
  { name: 'admin orders', path: '/admin/orders', text: '1 Smoke Street', port: 4204 },
];

for (const { name, path, text, port } of pages) {
  test(`${name} renders from the production build`, async ({ page }) => {
    const errors: string[] = [];
    const remoteEntries: string[] = [];
    const outsideScripts = watchOutsideScripts(page);
    page.on('pageerror', (error) => errors.push(error.message));
    page.on('console', (message) => {
      if (message.type() === 'error' && /Error loading/.test(message.text())) {
        errors.push(message.text());
      }
    });
    page.on('response', (response) => {
      if (response.ok() && response.url().endsWith('/remoteEntry.js')) {
        remoteEntries.push(response.url());
      }
    });

    await mockNetwork(page);
    await mockSignedInUser(page, ['customer', 'admin']);
    await page.goto(path);

    // Stop early on a crash, so the report shows the cause and not a timeout.
    await expect(async () => {
      const visible = await page.getByText(text).first().isVisible();
      expect(visible || errors.length > 0).toBe(true);
    }).toPass({ timeout: 20_000 });

    expect(errors).toEqual([]);
    await expect(page.getByText(text).first()).toBeVisible();
    await expect(page.getByText('Failed to Load Micro Frontend')).toHaveCount(
      0
    );
    if (port) {
      expect(remoteEntries).toContain(
        `http://localhost:${port}/remoteEntry.js`
      );
    }
    expect(outsideScripts).toEqual([]);
  });
}

test('only the API gets the access token', async ({ page }) => {
  const withToken: string[] = [];
  const withoutToken: string[] = [];
  page.on('request', (request) => {
    const { origin, pathname } = new URL(request.url());
    if (request.headers()['authorization'] === `Bearer ${ACCESS_TOKEN}`) {
      withToken.push(origin + pathname);
    } else {
      withoutToken.push(origin + pathname);
    }
  });

  await mockNetwork(page);
  await mockSignedInUser(page);
  await page.goto('/account/orders');
  await expect(page.getByText('#7').first()).toBeVisible({ timeout: 20_000 });

  expect(withToken).toContain('http://localhost:8010/Order/smoke-sub');
  expect(withToken).toContain(
    'http://localhost:8010/Basket/GetBasket/smoke-sub'
  );
  expect(
    withToken.filter((url) => !url.startsWith('http://localhost:8010/'))
  ).toEqual([]);
  expect(withoutToken.length).toBeGreaterThan(0);
});

test('a guest signs in from the store and comes back', async ({ page }) => {
  const apiCalls: string[] = [];
  page.on('request', (request) => {
    if (request.url().startsWith('http://localhost:8010/')) {
      apiCalls.push(new URL(request.url()).pathname);
    }
  });

  await mockNetwork(page);
  await mockProvider(page);
  await page.goto('/store');
  const addToCart = page.getByRole('button', { name: /add to cart/i }).first();
  await addToCart.click({ timeout: 20_000 });

  await expect(page.getByText('Smoke User')).toBeVisible({ timeout: 20_000 });
  await expect(page).toHaveURL('/store');
  // The product list works for guests, but there is no shared guest basket.
  expect(apiCalls.filter((path) => /guest|undefined/.test(path))).toEqual([]);
  const stored = await page.evaluate(() =>
    JSON.stringify([{ ...localStorage }, { ...sessionStorage }])
  );
  expect(stored).not.toContain('token');

  await addToCart.click();
  await expect(page.getByText('added to cart')).toBeVisible();
  expect(apiCalls).toContain('/Basket/CreateBasket');
});

test('a customer cannot open the admin app', async ({ page }) => {
  await mockNetwork(page);
  await mockSignedInUser(page);
  await page.goto('/admin');
  await expect(page.getByText('No access')).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Total Products')).toHaveCount(0);
});
