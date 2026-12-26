import type { Page } from '@playwright/test';

import { B2C_CONFIG } from '../../host/src/auth/msal/config';

const product = {
  id: 'p1',
  name: 'Smoke Lamp',
  summary: 'Summary',
  description: 'Description',
  imageFile: '',
  price: 10,
  brands: { id: 'b1', name: 'Smoke Brand' },
  types: { id: 't1', name: 'Smoke Type' },
};

const orderLine = {
  productId: 'p1',
  productName: 'Smoke Lamp',
  price: 10,
  quantity: 2,
};

// The fields that the web apps use from OrderResponse.cs.
const order = {
  id: 7,
  userName: 'smoke@example.com',
  totalPrice: 20.5,
  firstName: 'Smoke',
  lastName: 'User',
  emailAddress: 'smoke@example.com',
  addressLine: null,
  country: null,
  state: null,
  zipCode: null,
  paymentMethod: null,
};

const responses: [RegExp, unknown][] = [
  [
    /\/Catalog\/GetAllProducts/,
    { pageIndex: 1, pageSize: 10, count: 1, data: [product] },
  ],
  [/\/Catalog\/GetAllBrands/, [product.brands]],
  [/\/Catalog\/GetAllTypes/, [product.types]],
  [/\/Basket\//, { userName: 'smoke', items: [orderLine] }],
  [/\/Order\//, [order]],
  [
    /\/Activity/,
    { items: [], totalCount: 0, pageIndex: 0, pageSize: 10, totalPages: 0 },
  ],
];

const cors = {
  'access-control-allow-headers': '*',
  'access-control-allow-methods': '*',
  'access-control-allow-origin': '*',
};

/** Collects the scripts that a page asks for from any host except localhost. */
export function watchOutsideScripts(page: Page) {
  const urls: string[] = [];
  page.on('request', (request) => {
    if (
      request.resourceType() === 'script' &&
      new URL(request.url()).hostname !== 'localhost'
    ) {
      urls.push(request.url());
    }
  });
  return urls;
}

/** Answers API calls and blocks every other request that leaves localhost. */
export async function mockNetwork(page: Page) {
  await page.route('**/*', (route) => {
    const url = new URL(route.request().url());
    if (url.hostname === 'localhost' && /^420[0-4]$/.test(url.port)) {
      return route.continue();
    }
    if (route.request().method() === 'OPTIONS') {
      return route.fulfill({ status: 204, headers: cors });
    }
    const match = responses.find(([pattern]) => pattern.test(url.pathname));
    return match
      ? route.fulfill({ json: match[1], headers: cors })
      : route.abort();
  });
}

/** Puts a fake account in the MSAL cache, so protected routes open. */
export async function mockSignedInUser(page: Page) {
  const account = {
    homeAccountId: 'smoke-user.smoke-tenant',
    environment: B2C_CONFIG.B2C_DOMAIN,
    realm: 'smoke-tenant',
    localAccountId: 'smoke-user',
    username: 'smoke@example.com',
    authorityType: 'MSSTS',
    name: 'Smoke User',
  };
  await page.addInitScript((entity) => {
    const key = `${entity.homeAccountId}-${entity.environment}-${entity.realm}`;
    localStorage.setItem(key, JSON.stringify(entity));
    localStorage.setItem('msal.account.keys', JSON.stringify([key]));
  }, account);
}
