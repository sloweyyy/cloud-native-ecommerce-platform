import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

import { cors, mockNetwork, mockSignedInUser } from './mocks';

const STREET = '12 Hidden Lane';
type Answer = { status: number; json?: object };

/** Answers the checkout in this order, and then accepts the order. */
async function openCheckout(page: Page, answers: Answer[] = []) {
  const orders: Record<string, unknown>[] = [];
  let price = 10;
  await mockNetwork(page);
  await mockSignedInUser(page);
  await page.route('**/Basket/GetBasket/*', (route) =>
    route.request().method() === 'OPTIONS'
      ? route.fallback()
      : route.fulfill({
          headers: cors,
          json: {
            userName: 'smoke-sub',
            items: [
              {
                productId: 'p1',
                productName: 'Smoke Lamp',
                price,
                quantity: 2,
              },
            ],
          },
        })
  );
  await page.route('**/Basket/Checkout', (route) => {
    if (route.request().method() === 'OPTIONS') {
      return route.fallback();
    }
    orders.push(route.request().postDataJSON());
    const answer = answers.shift() ?? { status: 202 };
    if (answer.status === 409) {
      price = 15;
    }
    return route.fulfill({ ...answer, headers: cors });
  });
  await page.goto('/checkout');
  await expect(page.getByLabel('First name')).toHaveValue('Smoke', {
    timeout: 20_000,
  });
  return orders;
}

async function typeAddressWithKeyboard(page: Page) {
  await page.getByLabel('Email', { exact: true }).focus();
  await page.keyboard.press('Tab');
  await page.keyboard.type(STREET);
  await page.keyboard.press('Tab');
  await page.keyboard.type('Vietnam');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Tab');
  await page.keyboard.type('700000');
}

test('a customer orders with the keyboard only', async ({ page }) => {
  const logs: string[] = [];
  page.on('console', (message) => logs.push(message.text()));
  const orders = await openCheckout(page);
  await typeAddressWithKeyboard(page);
  await page.keyboard.press('Enter');

  await expect(page.getByText('Order placed successfully!')).toBeVisible();
  expect(orders).toEqual([
    {
      firstName: 'Smoke',
      lastName: 'User',
      emailAddress: 'smoke@example.com',
      addressLine: STREET,
      country: 'Vietnam',
      state: '',
      zipCode: '700000',
      paymentMethod: 0,
    },
  ]);
  const stored = await page.evaluate(() =>
    JSON.stringify([{ ...localStorage }, { ...sessionStorage }])
  );
  expect(stored + logs.join()).not.toMatch(/Hidden Lane|smoke@example/);
});

test('field errors get the focus', async ({ page }) => {
  const orders = await openCheckout(page, [
    { status: 400, json: { errors: { LastName: ['Last Name is required.'] } } },
  ]);
  await page.getByRole('button', { name: 'Place Order' }).click();
  await expect(page.getByText('Address is required.')).toBeVisible();
  await expect(page.getByLabel('Address', { exact: true })).toBeFocused();
  expect(orders).toHaveLength(0);

  await typeAddressWithKeyboard(page);
  await page.getByRole('button', { name: 'Place Order' }).click();
  await expect(page.getByText('Last Name is required.')).toBeVisible();
  await expect(page.getByLabel('Last name')).toBeFocused();
});

test('a price change needs a second confirmation', async ({ page }) => {
  const orders = await openCheckout(page, [
    { status: 409, json: { code: 'basket-price-changed', productIds: ['p1'] } },
  ]);
  await typeAddressWithKeyboard(page);
  const placeOrder = page.getByRole('button', { name: 'Place Order' });
  await placeOrder.click();

  await expect(page.getByText('The total is now $30.00.')).toBeVisible();
  await expect(page.getByLabel('Address', { exact: true })).toHaveValue(STREET);
  expect(orders).toHaveLength(1);
  await placeOrder.click();
  await expect(page.getByText('Order placed successfully!')).toBeVisible();
  expect(orders).toHaveLength(2);
});

test('a checkout waits for a save in another tab', async ({ page }) => {
  const orders = await openCheckout(page);
  await typeAddressWithKeyboard(page);

  const store = await page.context().newPage();
  await mockNetwork(store);
  await mockSignedInUser(store);
  let finishSave: () => void = () => undefined;
  const slowSave = new Promise<void>((resolve) => (finishSave = resolve));
  await store.route('**/Basket/CreateBasket', async (route) => {
    await slowSave;
    await route.fallback();
  });
  await store.goto('/store');
  const saving = store.waitForRequest(/CreateBasket/);
  const addToCart = store.getByRole('button', { name: /add to cart/i }).first();
  await addToCart.click({ timeout: 20_000 });
  await saving;

  await page.getByRole('button', { name: 'Place Order' }).click();
  await page.waitForTimeout(500);
  expect(orders).toHaveLength(0);
  finishSave();
  await expect(page.getByText('Order placed successfully!')).toBeVisible();
  expect(orders).toHaveLength(1);
});

test('the checkout fits a phone', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 740 });
  await openCheckout(page);

  const controls = [
    page.getByLabel('First name'),
    page.getByLabel('Postal code'),
    page.getByLabel('Increase quantity of Smoke Lamp'),
    page.getByRole('button', { name: 'Remove Smoke Lamp' }),
    page.getByRole('button', { name: 'Place Order' }),
  ];
  for (const control of controls) {
    await control.scrollIntoViewIfNeeded();
    await expect(control).toBeInViewport({ ratio: 0.9 });
    const box = await control.boundingBox();
    expect(box?.x).toBeGreaterThanOrEqual(0);
    expect((box?.x ?? 0) + (box?.width ?? 0)).toBeLessThanOrEqual(360);
  }
  // The button comes after the form, so nobody has to scroll back.
  const form = await page.getByLabel('Postal code').boundingBox();
  const button = await controls[4].boundingBox();
  expect(button?.y).toBeGreaterThan(form?.y ?? Infinity);
});
