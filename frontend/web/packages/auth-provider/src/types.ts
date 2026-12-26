/** The signed-in person. Only `sub` identifies them; the rest is for display. */
export interface AuthUser {
  /** The `sub` claim. The APIs use it as the owner of baskets and orders. */
  sub: string;
  username: string;
  displayName: string;
  email?: string;
  firstName?: string;
  lastName?: string;
  /** For display only. The APIs have to check the access token themselves. */
  roles: string[];
}

export interface AuthSnapshot {
  user: AuthUser | null;
  /** True until a sign-in or a silent sign-in after a reload has finished. */
  isLoading: boolean;
  error: Error | null;
}

/**
 * - `renewed`: there is a new access token.
 * - `signed-out`: the provider did not accept the session any more.
 * - `unavailable`: the provider did not answer, so the session may be fine.
 */
export type RenewalResult = 'renewed' | 'signed-out' | 'unavailable';

/**
 * The one session of the page. The host creates it and gives it to the remote
 * apps, so all of them share the same token and the same renewal.
 */
export interface AuthSession {
  getSnapshot: () => AuthSnapshot;
  subscribe: (listener: () => void) => () => void;
  /** Returns a token that is still valid, or null for a guest. */
  getAccessToken: () => Promise<string | null>;
  /** Pass the token that an API rejected, so it is renewed only once. */
  renew: (rejectedToken: string | null) => Promise<RenewalResult>;
  /** Goes to the sign-in page, and then back to `returnTo`. Fails if it can't. */
  login: (returnTo?: string) => Promise<void>;
  /** Like `login`, but does nothing if it already ran a moment ago. */
  loginAfterRejection: (returnTo: string) => Promise<void>;
  logout: () => Promise<void>;
}
