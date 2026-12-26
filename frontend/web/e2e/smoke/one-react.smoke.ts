import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { version } from 'react';

import { mockNetwork, mockSignedInUser } from './mocks';

type Renderer = {
  version: string;
  currentDispatcherRef: object;
};
type ShareScope = Record<string, Record<string, { loaded?: unknown }>>;
type TestWindow = typeof window & {
  renderers: Renderer[];
  __REACT_DEVTOOLS_GLOBAL_HOOK__: object;
  __FEDERATION__: {
    __INSTANCES__: {
      name: string;
      shareScopeMap: Record<string, ShareScope>;
    }[];
  };
};

/** Every copy of React DOM that starts reports itself to this hook. */
async function watchReactCopies(page: Page) {
  await page.addInitScript(() => {
    const target = window as unknown as TestWindow;
    target.renderers = [];
    target.__REACT_DEVTOOLS_GLOBAL_HOOK__ = {
      supportsFiber: true,
      renderers: new Map(),
      inject: (renderer: Renderer) => target.renderers.push(renderer),
      onCommitFiberRoot: () => undefined,
      onCommitFiberUnmount: () => undefined,
      onPostCommitFiberRoot: () => undefined,
      onScheduleFiberRoot: () => undefined,
      checkDCE: () => undefined,
    };
  });
}

/** Opens a page without a reload, so the other apps stay in memory. */
async function openInside(page: Page, path: string, text: string | RegExp) {
  await page.evaluate((url) => {
    window.history.pushState({}, '', url);
    window.dispatchEvent(new PopStateEvent('popstate', { state: {} }));
  }, path);
  await expect(page.getByText(text).first()).toBeVisible({ timeout: 8_000 });
}

test('all apps use one copy of React and the console stays clean', async ({
  page,
}) => {
  const messages: string[] = [];
  page.on('pageerror', (error) => messages.push(`crash: ${error.message}`));
  page.on('console', (message) => {
    // This test blocks pictures and fonts. The host removes the element of an
    // app before it unmounts the app, and the app reports that.
    const isKnown = /Failed to load resource|\[AppInjector\] Container/.test(
      message.text()
    );
    if (['warning', 'error'].includes(message.type()) && !isKnown) {
      messages.push(
        `${message.type()}: ${message.text()} ${message.location().url}`
      );
    }
  });
  await watchReactCopies(page);
  await mockNetwork(page);
  await mockSignedInUser(page, ['customer', 'admin']);

  await page.goto('/');
  await expect(page.getByText('Shop by Category')).toBeVisible({
    timeout: 20_000,
  });
  await openInside(page, '/store', 'Smoke Lamp');
  // antd shows this message with a React root of its own.
  await page
    .getByRole('button', { name: /add to cart/i })
    .first()
    .click();
  await expect(page.getByText('added to cart')).toBeVisible();
  await openInside(page, '/store/product/p1', 'Description');
  await openInside(page, '/checkout', 'Order Summary');
  await page.getByRole('button', { name: 'Place Order' }).click();
  await openInside(page, '/account', 'My Profile');
  await openInside(page, '/account/orders', '1 Smoke Street');
  await openInside(page, '/account/settings', 'Settings');
  await page.getByRole('switch').first().click();
  await expect(page.getByText(/Notifications (en|dis)abled/)).toBeVisible();
  await openInside(page, '/admin', 'Total Products');
  await openInside(page, '/admin/orders', '1 Smoke Street');
  await openInside(page, '/admin/products', 'Smoke Lamp');
  await openInside(page, '/admin/products/new', 'Product Name');
  await openInside(page, '/admin/brands-types', 'Smoke Brand');
  await openInside(page, '/admin/activities', 'Activit');
  await openInside(page, '/', 'Shop by Category');

  const found = await page.evaluate(() => {
    const { renderers, __FEDERATION__ } = window as unknown as TestWindow;
    const loaded = (library: string) => [
      ...new Set(
        __FEDERATION__.__INSTANCES__.flatMap(({ shareScopeMap }) =>
          Object.entries(shareScopeMap.default?.[library] ?? {})
            .filter(([, copy]) => copy.loaded)
            .map(([version]) => version)
        )
      ),
    ];
    return {
      apps: __FEDERATION__.__INSTANCES__.map(({ name }) => name).sort(),
      reactDom: renderers.map(({ version }) => version),
      reactCopies: new Set(
        renderers.map(({ currentDispatcherRef }) => currentDispatcherRef)
      ).size,
      loadedReact: loaded('react'),
      loadedReactDom: loaded('react-dom'),
    };
  });
  expect(found).toEqual({
    apps: ['account', 'admin', 'checkout', 'host', 'store'],
    reactDom: [version],
    reactCopies: 1,
    loadedReact: [version],
    loadedReactDom: [version],
  });
  expect(messages).toEqual([]);
});
