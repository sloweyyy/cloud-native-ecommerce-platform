import { expect, test } from '@playwright/test';

import { mockNetwork, mockSignedInUser } from './mocks';
import { watchOutsideScripts } from './outsideScripts';

// The host page loads only the code of the other apps, not their index.html.
const apps = [
  { name: 'host', port: 4200 },
  { name: 'store', port: 4201 },
  { name: 'checkout', port: 4202 },
  { name: 'account', port: 4203 },
  { name: 'admin', port: 4204 },
];

for (const { name, port } of apps) {
  test(`${name} index.html loads no script from another host`, async ({
    page,
  }) => {
    const outsideScripts = watchOutsideScripts(page);
    await mockNetwork(page);
    await mockSignedInUser(page);
    await page.goto(`http://localhost:${port}/`);
    await expect(page.locator('#root')).toBeAttached();
    expect(outsideScripts).toEqual([]);
  });
}
