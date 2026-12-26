import http from 'k6/http';
import encoding from 'k6/encoding';
import { Counter } from 'k6/metrics';
import { ENV, getEndpoint } from './config.js';

/**
 * Sign-in for the load tests, with the local Keycloak and its client ecommerce-scripts.
 *
 * setup() returns signInUsers(), and each VU calls currentUser(data) before a request. The
 * user name of a basket or an order is always the "sub" claim of the token.
 *
 * Never print the data of setup() or a session: both hold tokens.
 */

const authRejected = new Counter('auth_rejected');

/** Every script adds this to its thresholds: one 401 or 403 fails the test. */
export const AUTH_THRESHOLDS = { auth_rejected: ['count==0'] };

// Each VU has its own copy, with the tokens that it renewed.
const sessions = {};

function signIn(account) {
  // The passwords are in the local realm file and are valid only there.
  const response = http.post(
    `${ENV.keycloakUrl}/realms/ecommerce/protocol/openid-connect/token`,
    {
      grant_type: 'password',
      client_id: 'ecommerce-scripts',
      scope: 'openid',
      username: account,
      password: `${account}-local-only`,
    },
    { tags: { service: 'keycloak', name: 'sign-in' } },
  );
  if (response.status !== 200) {
    authRejected.add(1);
    throw new Error(`Sign-in of ${account} failed: HTTP ${response.status} ${response.error}`);
  }

  const { access_token: token, expires_in: lifetime } = response.json();
  const claims = JSON.parse(encoding.b64decode(token.split('.')[1], 'rawurl', 's'));
  return { token, userName: claims.sub, lifetime, expiresAt: Date.now() + lifetime * 1000 };
}

/** For setup(): signs in each account ("customer" or "admin") once. */
export function signInUsers(...accounts) {
  authRejected.add(0); // The metric exists even when nothing is rejected.
  const users = {};
  for (const account of accounts) users[account] = signIn(account);
  return users;
}

/** The session of this VU. Signs in again before the token ends. */
export function currentUser(data, account = 'customer') {
  const session = sessions[account] || data[account];
  // The VUs renew at different times, so that they do not all call Keycloak at once.
  const reserve = session.lifetime * (0.1 + 0.3 * ((__VU % 100) / 100));
  sessions[account] =
    Date.now() < session.expiresAt - reserve * 1000 ? session : signIn(account);
  return sessions[account];
}

function withToken(user, params) {
  return {
    ...params,
    headers: { ...params.headers, Authorization: `Bearer ${user.token}` },
  };
}

function countRejected(response) {
  if (response.status === 401 || response.status === 403) authRejected.add(1);
  return response;
}

export function getAs(user, url, params = {}) {
  return countRejected(http.get(url, withToken(user, params)));
}

export function postAs(user, url, body, params = {}) {
  return countRejected(http.post(url, JSON.stringify(body), withToken(user, {
    ...params,
    headers: { ...params.headers, 'Content-Type': 'application/json' },
  })));
}

/** One read request to a service. Reading the catalog is public, so it gets no token. */
export function readService(serviceName, data, tags) {
  if (serviceName === 'catalog') {
    return http.get(getEndpoint('catalog', 'getAllProducts'), { tags });
  }
  const user = currentUser(data);
  const endpoint = serviceName === 'basket' ? 'getBasket' : 'getOrders';
  return getAs(user, getEndpoint(serviceName, endpoint, user.userName), { tags });
}
