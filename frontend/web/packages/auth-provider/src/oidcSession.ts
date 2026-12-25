import {
  ErrorResponse,
  InMemoryWebStorage,
  UserManager,
  WebStorageStateStore,
} from 'oidc-client-ts';
import type { User } from 'oidc-client-ts';

import { toSafeReturnPath } from './returnPath';
import type {
  AuthSession,
  AuthSnapshot,
  AuthUser,
  RenewalResult,
} from './types';

export interface OidcConfig {
  /** Issuer URL of any standard OpenID Connect provider. */
  authority: string;
  clientId: string;
  scopes: string;
  /** Page for the sign-in response, and for the silent one after a reload. */
  redirectUri: string;
  postLogoutRedirectUri: string;
}

export interface OidcSession extends AuthSession {
  /** Finishes a sign-in, or signs in silently after a reload. Runs once. */
  start: () => Promise<void>;
  /** Where to go after the sign-in response was handled. */
  getReturnPath: () => string;
  /** Call this on the redirect page when it runs in the hidden iframe. */
  handleSilentCallback: () => Promise<void>;
}

const RENEW_BEFORE_EXPIRY_SECONDS = 60;
const SILENT_TIMEOUT_SECONDS = 5;
const REJECTION_LOGIN_PAUSE_MS = 60_000;

// Not a token: it only says that a silent sign-in is worth a try, so guests do
// not wait for one on each page.
const SIGNED_IN_BEFORE_KEY = 'auth:signed-in-before';
const REJECTION_LOGIN_KEY = 'auth:last-login-after-rejection';

export function toAuthUser(profile: User['profile']): AuthUser {
  const { sub, name, email, given_name, family_name } = profile;
  const username = profile.preferred_username ?? email ?? sub;
  const roles = Array.isArray(profile.roles) ? profile.roles : [];
  return {
    sub,
    username,
    displayName: name ?? username,
    email,
    firstName: given_name,
    lastName: family_name,
    roles: roles.filter((role): role is string => typeof role === 'string'),
  };
}

function toError(error: unknown): Error {
  return error instanceof Error ? error : new Error(String(error));
}

export function createOidcSession(config: OidcConfig): OidcSession {
  const manager = new UserManager({
    authority: config.authority,
    client_id: config.clientId,
    redirect_uri: config.redirectUri,
    silent_redirect_uri: config.redirectUri,
    post_logout_redirect_uri: config.postLogoutRedirectUri,
    response_type: 'code',
    scope: config.scopes,
    // Tokens stay in memory. A script that reads the storage finds none.
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    // The PKCE verifier has to survive the redirect, but not the tab.
    stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
    // renew() does this. The built-in one could run at the same time and use
    // the same refresh token twice, which the provider rejects.
    automaticSilentRenew: false,
    accessTokenExpiringNotificationTimeInSeconds: RENEW_BEFORE_EXPIRY_SECONDS,
    silentRequestTimeoutInSeconds: SILENT_TIMEOUT_SECONDS,
  });

  let snapshot: AuthSnapshot = { user: null, isLoading: true, error: null };
  let returnPath = '/';
  let starting: Promise<void> | null = null;
  let renewing: Promise<RenewalResult> | null = null;
  let redirecting: Promise<void> | null = null;
  const listeners = new Set<() => void>();

  function update(next: AuthSnapshot) {
    // A renewal does not change the user. Keep the object, so nothing renders.
    if (JSON.stringify(next.user) === JSON.stringify(snapshot.user)) {
      next.user = snapshot.user;
    }
    if (
      next.user === snapshot.user &&
      next.isLoading === snapshot.isLoading &&
      next.error === snapshot.error
    ) {
      return;
    }
    snapshot = next;
    listeners.forEach((listener) => listener());
  }

  manager.events.addUserLoaded(({ profile }) => {
    window.localStorage.setItem(SIGNED_IN_BEFORE_KEY, '1');
    update({ ...snapshot, user: toAuthUser(profile), error: null });
  });
  manager.events.addUserUnloaded(() => {
    window.localStorage.removeItem(SIGNED_IN_BEFORE_KEY);
    update({ ...snapshot, user: null });
  });
  manager.events.addAccessTokenExpiring(() => void getAccessToken());

  async function restore() {
    let error: Error | null = null;
    if (window.location.pathname === new URL(config.redirectUri).pathname) {
      try {
        const user = await manager.signinRedirectCallback();
        returnPath = toSafeReturnPath(
          (user.state as { returnTo?: unknown } | undefined)?.returnTo
        );
      } catch (cause) {
        error = toError(cause);
      }
    } else if (window.localStorage.getItem(SIGNED_IN_BEFORE_KEY)) {
      try {
        await manager.signinSilent();
      } catch {
        // The session has ended, or the browser blocks the provider's cookie.
        // Both mean that the person is a guest until they sign in again.
        window.localStorage.removeItem(SIGNED_IN_BEFORE_KEY);
      }
    }
    update({ ...snapshot, isLoading: false, error });
  }

  function start() {
    starting ??= restore();
    return starting;
  }

  async function runRenewal(user: User): Promise<RenewalResult> {
    if (user.refresh_token) {
      try {
        await manager.signinSilent();
        return 'renewed';
      } catch (error) {
        if (!(error instanceof ErrorResponse)) {
          return 'unavailable';
        }
      }
    }
    // Without a usable refresh token, the provider's own session can still help.
    try {
      await manager.signinSilent({ forceIframeAuth: true });
      return 'renewed';
    } catch {
      await manager.removeUser();
      return 'signed-out';
    }
  }

  async function renew(rejectedToken: string | null): Promise<RenewalResult> {
    await start();
    if (renewing) {
      return renewing;
    }
    const user = await manager.getUser();
    if (!user) {
      return 'signed-out';
    }
    // Another request with the same old token already renewed it.
    if (user.access_token !== rejectedToken && !user.expired) {
      return 'renewed';
    }
    // Checked again, because the lines above wait.
    renewing ??= runRenewal(user).finally(() => {
      renewing = null;
    });
    return renewing;
  }

  async function getAccessToken(): Promise<string | null> {
    let user = await manager.getUser();
    if (
      user?.expires_in !== undefined &&
      user.expires_in <= RENEW_BEFORE_EXPIRY_SECONDS
    ) {
      await renew(user.access_token);
      user = await manager.getUser();
    }
    return user && !user.expired ? user.access_token : null;
  }

  function login(returnTo?: string): Promise<void> {
    const { pathname, search, hash } = window.location;
    redirecting ??= manager
      .signinRedirect({
        state: {
          returnTo: toSafeReturnPath(returnTo ?? pathname + search + hash),
        },
      })
      .catch((error) => {
        update({ ...snapshot, error: toError(error) });
        throw error;
      })
      .finally(() => {
        redirecting = null;
      });
    return redirecting;
  }

  async function loginAfterRejection(returnTo: string) {
    if (redirecting) {
      return redirecting;
    }
    // An API that rejects each new token would send the page to the sign-in and
    // back for ever, because the provider signs the person in without a prompt.
    const last = Number(window.sessionStorage.getItem(REJECTION_LOGIN_KEY));
    if (Date.now() - last < REJECTION_LOGIN_PAUSE_MS) {
      return;
    }
    window.sessionStorage.setItem(REJECTION_LOGIN_KEY, String(Date.now()));
    await login(returnTo);
  }

  return {
    start,
    renew,
    login,
    loginAfterRejection,
    getAccessToken,
    getSnapshot: () => snapshot,
    getReturnPath: () => returnPath,
    subscribe: (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    handleSilentCallback: () => manager.signinSilentCallback(),
    logout: () => manager.signoutRedirect(),
  };
}
