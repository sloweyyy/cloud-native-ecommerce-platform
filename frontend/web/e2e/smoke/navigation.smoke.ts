import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

import { cors, mockNetwork, mockSignedInUser } from './mocks';

const home = (page: Page) => page.getByText('Shop by Category');
const storeList = (page: Page) => page.getByTestId('product-card').first();
const product = (page: Page) =>
  page.getByRole('heading', { name: 'Smoke Lamp', level: 2 });
const checkout = (page: Page) => page.getByText('Order Summary');
const profile = (page: Page) => page.getByText('My Profile').first();
const loadError = (page: Page) =>
  page.getByText('Failed to Load Micro Frontend');

/** Counts full page loads. A full load drops the access token in memory. */
function countPageLoads(page: Page) {
  const loads: string[] = [];
  page.on('request', (request) => {
    if (request.isNavigationRequest() && request.frame() === page.mainFrame()) {
      loads.push(request.url());
    }
  });
  return loads;
}

const bodyColor = (page: Page) =>
  page.evaluate(() => getComputedStyle(document.body).backgroundColor);

async function openUserMenu(page: Page) {
  await page.getByText('Smoke User').first().click();
}

test.beforeEach(async ({ page }) => {
  await mockNetwork(page);
  await mockSignedInUser(page);
});

test('back and forward work across the apps', async ({ page }) => {
  await page.goto('/');
  await expect(home(page)).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Smoke User').first()).toBeVisible();
  const loads = countPageLoads(page);

  await page.getByRole('button', { name: 'Store', exact: true }).click();
  await expect(storeList(page)).toBeVisible();
  const color = await bodyColor(page);

  await page.getByTestId('product-cover').first().hover();
  await page.getByTestId('view-detail-button').click();
  await expect(product(page)).toBeVisible();
  await expect(page).toHaveURL('/store/product/p1');

  await page.getByRole('button', { name: /^Shopping cart/ }).click();
  await expect(checkout(page)).toBeVisible();
  await expect(page).toHaveURL('/checkout');

  await openUserMenu(page);
  await page.getByRole('menuitem', { name: 'My Account' }).click();
  await expect(profile(page)).toBeVisible();
  await expect(page).toHaveURL('/account');
  expect(await bodyColor(page)).toBe(color);

  await page.goBack();
  await expect(checkout(page)).toBeVisible();
  await page.goBack();
  await expect(product(page)).toBeVisible();
  await page.goBack();
  await expect(storeList(page)).toBeVisible();
  await page.goBack();
  await expect(home(page)).toBeVisible();
  await expect(page).toHaveURL('/');

  await page.goForward();
  await expect(storeList(page)).toBeVisible();
  await page.goForward();
  await expect(product(page)).toBeVisible();
  expect(loads).toEqual([]);
});

test('a product link works after a reload', async ({ page }) => {
  await page.goto('/store/product/p1?variant=blue');
  await expect(product(page)).toBeVisible({ timeout: 20_000 });

  await page.reload();
  await expect(product(page)).toBeVisible({ timeout: 20_000 });
  await expect(page).toHaveURL('/store/product/p1?variant=blue');

  await page.getByRole('button', { name: 'Back to Store' }).click();
  await expect(storeList(page)).toBeVisible();
});

test('the store filter stays in the address', async ({ page }) => {
  await page.goto('/store?cat=audio&sort=priceAsc');
  await expect(storeList(page)).toBeVisible({ timeout: 20_000 });
  await page.getByRole('button', { name: 'NextTech home' }).click();
  await expect(home(page)).toBeVisible();

  await page.goBack();
  await expect(storeList(page)).toBeVisible();
  const { searchParams } = new URL(page.url());
  expect(Object.fromEntries(searchParams)).toEqual({
    cat: 'audio',
    sort: 'priceAsc',
  });
});

test('Buy Now opens the checkout without a page load', async ({ page }) => {
  await page.goto('/store/product/p1');
  await expect(product(page)).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Smoke User').first()).toBeVisible();
  const loads = countPageLoads(page);

  await page.getByRole('button', { name: 'Buy Now' }).click();
  await expect(checkout(page)).toBeVisible();
  await expect(page).toHaveURL('/checkout');
  expect(loads).toEqual([]);
});

test('signing out reaches every app', async ({ page }) => {
  await page.goto('/store');
  await expect(storeList(page)).toBeVisible({ timeout: 20_000 });
  const providerLogout = page.waitForRequest(/\/realms\/ecommerce\/logout/);
  await openUserMenu(page);
  await page.getByRole('menuitem', { name: 'Sign Out' }).click();

  await providerLogout;
  await page.waitForURL('/');
  await expect(home(page)).toBeVisible({ timeout: 20_000 });
  await expect(page.getByText('Smoke User')).toHaveCount(0);
  await page.goto('/account');
  await expect(page).toHaveURL('/login');
  await expect(profile(page)).toHaveCount(0);
});

test('an app that does not load leaves the rest usable', async ({ page }) => {
  await page.route('http://localhost:4202/**', (route) => route.abort());
  await page.goto('/checkout');
  await expect(loadError(page)).toBeVisible({ timeout: 20_000 });

  await page.getByRole('button', { name: 'Store', exact: true }).click();
  await expect(storeList(page)).toBeVisible();
  await expect(loadError(page)).toHaveCount(0);
});

test('an unknown address shows an error page', async ({ page }) => {
  await page.goto('/non-existent-route');
  await expect(
    page.getByText('"non-existent-route" is not available')
  ).toBeVisible({ timeout: 20_000 });
});

test('the store recovers from an API error', async ({ page }) => {
  let isDown = true;
  await page.route('**/Catalog/GetAllProducts*', (route) =>
    isDown && route.request().method() === 'GET'
      ? route.fulfill({ status: 503, headers: cors, json: {} })
      : route.fallback()
  );
  await page.goto('/store');
  await expect(page.getByText('Error Loading Products')).toBeVisible({
    timeout: 20_000,
  });

  isDown = false;
  await page.getByRole('button', { name: 'Retry' }).click();
  await expect(storeList(page)).toBeVisible();
});
