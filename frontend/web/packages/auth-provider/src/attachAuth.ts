import type {
  AxiosError,
  AxiosInstance,
  InternalAxiosRequestConfig,
} from 'axios';

import type { AuthSession } from './types';

let session: AuthSession | null = null;

/** Each app has its own copy of this module, so each app connects it. */
export function connectAuthSession(next: AuthSession): void {
  session = next;
}

function isApiRequest(url: string, apiBaseUrl: string): boolean {
  const target = new URL(url, window.location.origin);
  const api = new URL(apiBaseUrl, window.location.origin);
  const apiPath = api.pathname.replace(/\/*$/, '/');
  return (
    target.origin === api.origin && `${target.pathname}/`.startsWith(apiPath)
  );
}

/** Removes the header, so a logged error or response never shows the token. */
function takeToken(config?: InternalAxiosRequestConfig): string | null {
  const header = config?.headers?.get('Authorization');
  config?.headers?.delete('Authorization');
  return typeof header === 'string' ? header.replace(/^Bearer /, '') : null;
}

/**
 * Sends the access token with requests to the API, and with no other request.
 * On a 401 it renews the token and tries again once. If that does not help, it
 * goes to the sign-in page. Call it before you add other interceptors.
 */
export function attachAuth(client: AxiosInstance, apiBaseUrl: string): void {
  client.interceptors.request.use(async (config) => {
    if (session && isApiRequest(client.getUri(config), apiBaseUrl)) {
      const token = await session.getAccessToken();
      if (token) {
        config.headers.set('Authorization', `Bearer ${token}`);
      }
    }
    return config;
  });

  client.interceptors.response.use(
    (response) => {
      takeToken(response.config);
      return response;
    },
    async (error: AxiosError) => {
      const { config } = error;
      const rejectedToken = takeToken(config);
      if (
        !session ||
        !config ||
        error.response?.status !== 401 ||
        !isApiRequest(client.getUri(config), apiBaseUrl)
      ) {
        throw error;
      }

      // A lost session can change the page, so remember where the person was.
      const { pathname, search, hash } = window.location;
      const result = await session.renew(rejectedToken);
      if (result === 'unavailable') {
        throw error;
      }
      const token =
        result === 'renewed' ? await session.getAccessToken() : null;
      if (token) {
        config.headers.set('Authorization', `Bearer ${token}`);
        try {
          // A new client has no interceptors, so this cannot start a loop.
          const response = await client.create().request(config);
          takeToken(response.config);
          return response;
        } catch (retryError) {
          const { config: retryConfig, response } = retryError as AxiosError;
          takeToken(retryConfig);
          takeToken(config);
          if (response?.status !== 401) {
            throw retryError;
          }
        }
      }

      try {
        await session.loginAfterRejection(pathname + search + hash);
      } catch {
        // The session shows this error. The caller gets the 401 below.
      }
      throw error;
    }
  );
}
