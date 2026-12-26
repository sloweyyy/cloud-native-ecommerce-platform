# @ecommerce-platform/auth-provider

Sign-in for the micro-frontends with any standard OpenID Connect provider. It uses the authorization code flow with PKCE through [oidc-client-ts](https://github.com/authts/oidc-client-ts). Keycloak is the default provider.

## How it fits together

- The host creates one session with `createOidcSession` and starts it (`host/src/auth/session.ts`).
- The host gives that session to the remote apps as `appContext.authSession`. All apps on the page share one token and one renewal.
- Each app wraps its components in `AuthProvider` and reads the user with `useAuth`.
- Each HTTP client calls `attachAuth(client, apiBaseUrl)`.

```tsx
const { user, isAuthenticated, isLoading, login, logout } = useAuth();
```

Use `user.sub` as the key in API calls. The name, the email and `user.roles` are for display only. The APIs have to check the roles in the access token.

## Settings

The host reads these at build time.

| Setting | Default |
| --- | --- |
| `NX_OIDC_AUTHORITY` | `http://localhost:8180/realms/ecommerce` |
| `NX_OIDC_CLIENT_ID` | `ecommerce-web` |
| `NX_OIDC_SCOPES` | `openid profile email` |

The provider needs:

- a public client with PKCE (S256)
- the redirect URI `<host address>/auth/callback`
- the post-logout redirect URI `<host address>/`
- the host address as an allowed CORS origin
- a `roles` claim in the ID token: a list that can contain `admin` and `customer`

Some providers only issue an access token for your API when you ask for an extra scope. Add it to `NX_OIDC_SCOPES`.

## Tokens

- **Where they are:** only in memory. The browser storage has the PKCE data of a sign-in that is in progress, and a flag that says that the person signed in before. It never has a token.
- **Where they go:** only the access token is sent, and only to the address in `NX_API_BASE_URL`.
- **Renewal:** 60 seconds before the token expires, or on a 401. Two renewals never run at the same time, because the provider accepts a refresh token only once.
- **After a 401:** the client renews once and repeats the request once. If that does not help, the page goes to the sign-in. This happens at most once a minute, so an API that rejects every token cannot cause a loop.

## After a page reload

A reload removes the tokens from memory. The app then asks the provider for new ones in a hidden iframe. This works while the person still has a session at the provider.

It needs the provider's cookie. A browser that blocks third-party cookies does not send it when the app and the provider are on different sites, for example `shop.example` and `login.other.example`. The person is then a guest and has to select "Sign In" again. The app does not retry on its own. To avoid this, put both on the same site, for example `shop.example` and `login.shop.example`.

The host must also allow its own pages in an iframe. If you send `X-Frame-Options`, use `SAMEORIGIN` and not `DENY`.

## Tests

```bash
npx nx test auth-provider
```
