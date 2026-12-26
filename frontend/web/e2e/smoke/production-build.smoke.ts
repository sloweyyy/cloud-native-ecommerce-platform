import { expect, test } from '@playwright/test';
import { watchOutsideScripts } from './outsideScripts';

import { mockNetwork, mockSignedInUser } from './mocks';

const pages = [
  { name: 'host', path: '/', text: 'Shop by Category' },
  { name: 'store', path: '/store', text: 'Smoke Lamp', port: 4201 },
  { name: 'checkout', path: '/checkout', text: 'Order Summary', port: 4202 },
  { name: 'account', path: '/account', text: 'My Profile', port: 4203 },
  { name: 'order history', path: '/account/orders', text: '#7', port: 4203 },
  { name: 'admin', path: '/admin', text: 'Total Products', port: 4204 },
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
    await mockSignedInUser(page);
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
