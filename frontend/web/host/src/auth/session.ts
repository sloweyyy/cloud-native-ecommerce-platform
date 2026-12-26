import {
  connectAuthSession,
  createOidcSession,
} from '@ecommerce-platform/auth-provider';

import { env } from '../config';

export const AUTH_CALLBACK_PATH = '/auth/callback';

/** The one session of the page. The remote apps get it through appContext. */
export const authSession = createOidcSession({
  authority: env.oidcAuthority,
  clientId: env.oidcClientId,
  scopes: env.oidcScopes,
  redirectUri: window.location.origin + AUTH_CALLBACK_PATH,
  postLogoutRedirectUri: `${window.location.origin}/`,
});

connectAuthSession(authSession);
