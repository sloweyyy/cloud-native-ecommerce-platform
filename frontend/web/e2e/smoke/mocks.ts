import type { Page } from '@playwright/test';

const PROVIDER = 'http://localhost:8180/realms/ecommerce';
export const ACCESS_TOKEN = 'smoke-access-token';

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
  userName: 'smoke-sub',
  totalPrice: 20.5,
  firstName: 'Smoke',
  lastName: 'User',
  emailAddress: 'smoke@example.com',
  addressLine: '1 Smoke Street',
  country: 'Vietnam',
  state: null,
  zipCode: null,
  paymentMethod: null,
};

const responses: [RegExp, unknown][] = [
  [
    /\/Catalog\/GetAllProducts/,
    { pageIndex: 1, pageSize: 10, count: 1, data: [product] },
  ],
  [/\/Catalog\/GetProductById\/p1$/, product],
  [/\/Catalog\/GetAllBrands/, [product.brands]],
  [/\/Catalog\/GetAllTypes/, [product.types]],
  [/\/Basket\//, { userName: 'smoke-sub', items: [orderLine] }],
  [/\/Order\//, [order]],
  // All orders, for admins. The total is higher than this page shows.
  [
    /\/Order$/,
    {
      items: [order],
      totalCount: 25,
      pageIndex: 0,
      pageSize: 10,
      totalPages: 3,
    },
  ],
  [
    /\/Activity/,
    { items: [], totalCount: 0, pageIndex: 0, pageSize: 10, totalPages: 0 },
  ],
];

export const cors = {
  'access-control-allow-headers': '*',
  'access-control-allow-methods': '*',
  'access-control-allow-origin': '*',
};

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

const base64Url = (value: unknown) =>
  Buffer.from(JSON.stringify(value)).toString('base64url');

/** Plays the OpenID Connect provider. It signs everybody in without a form. */
export async function mockProvider(page: Page, roles = ['customer']) {
  const claims = {
    iss: PROVIDER,
    aud: 'ecommerce-web',
    sub: 'smoke-sub',
    exp: Math.floor(Date.now() / 1000) + 300,
    iat: Math.floor(Date.now() / 1000),
    name: 'Smoke User',
    given_name: 'Smoke',
    family_name: 'User',
    email: 'smoke@example.com',
    roles,
  };
  await page.route(`${PROVIDER}/**`, (route) => {
    const url = new URL(route.request().url());
    if (url.pathname.endsWith('/openid-configuration')) {
      return route.fulfill({
        headers: cors,
        json: {
          issuer: PROVIDER,
          authorization_endpoint: `${PROVIDER}/auth`,
          token_endpoint: `${PROVIDER}/token`,
          end_session_endpoint: `${PROVIDER}/logout`,
        },
      });
    }
    if (url.pathname.endsWith('/auth')) {
      const callback = new URL(url.searchParams.get('redirect_uri') ?? '');
      callback.searchParams.set('code', 'smoke-code');
      callback.searchParams.set('state', url.searchParams.get('state') ?? '');
      return route.fulfill({
        status: 302,
        headers: { location: callback.href },
      });
    }
    if (url.pathname.endsWith('/token')) {
      return route.fulfill({
        headers: cors,
        json: {
          access_token: ACCESS_TOKEN,
          refresh_token: 'smoke-refresh-token',
          id_token: `${base64Url({ alg: 'none' })}.${base64Url(claims)}.x`,
          token_type: 'Bearer',
          expires_in: 300,
        },
      });
    }
    if (url.pathname.endsWith('/logout')) {
      const back = url.searchParams.get('post_logout_redirect_uri') ?? '';
      return route.fulfill({ status: 302, headers: { location: back } });
    }
    return route.abort();
  });
}

/** The person signed in before, so the app signs them in silently. */
export async function mockSignedInUser(page: Page, roles?: string[]) {
  await mockProvider(page, roles);
  await page.addInitScript(() => {
    // Only once per tab, so that signing out stays signed out after a reload.
    if (!sessionStorage.getItem('smoke:started')) {
      sessionStorage.setItem('smoke:started', '1');
      localStorage.setItem('auth:signed-in-before', '1');
    }
  });
}
