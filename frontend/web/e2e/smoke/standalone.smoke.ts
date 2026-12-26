import { expect, test } from '@playwright/test';

import { mockNetwork } from './mocks';

// Developers open the apps on their own ports, without the host. Two versions
// of a shared library stop an app here, but not inside the host. Nobody is
// signed in, so the checkout and the account have nothing to show.
for (const [app, port, text] of [
  ['store', 4201, 'Smoke Lamp'],
  ['checkout', 4202, 'load your cart'],
  ['account', 4203, 'My Profile'],
  ['admin', 4204, 'No access'],
] as const) {
  test(`${app} starts on its own port`, async ({ page }) => {
    const crashes: string[] = [];
    page.on('pageerror', (error) => crashes.push(error.message));
    await mockNetwork(page);

    await page.goto(`http://localhost:${port}/`);
    await expect(page.getByText(text).first()).toBeVisible({ timeout: 20_000 });
    expect(crashes).toEqual([]);
  });
}
