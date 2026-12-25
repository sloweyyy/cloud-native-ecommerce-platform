import { ErrorResponse, UserManager } from 'oidc-client-ts';

import { createOidcSession, toAuthUser } from './oidcSession';

const config = {
  authority: 'https://id.example',
  clientId: 'web',
  scopes: 'openid',
  redirectUri: 'http://localhost/auth/callback',
  postLogoutRedirectUri: 'http://localhost/',
};
const HINT = 'auth:signed-in-before';
const profile = { sub: 's1', iss: '', aud: '', exp: 0, iat: 0 };

type FakeUser = {
  access_token: string;
  refresh_token?: string;
  expires_in: number;
  expired: boolean;
  profile: typeof profile;
  state?: unknown;
};

function user(token: string, changes: Partial<FakeUser> = {}): FakeUser {
  return {
    access_token: token,
    refresh_token: `refresh-${token}`,
    expires_in: 300,
    expired: false,
    profile,
    ...changes,
  };
}

const rejected = () => new ErrorResponse({ error: 'invalid_grant' });

/** Replaces the calls to the provider. Everything else is the real library. */
function setUp(current: FakeUser | null = null) {
  let stored = current;
  const load = (next: FakeUser) => {
    stored = next;
    return next as never;
  };
  jest
    .spyOn(UserManager.prototype, 'getUser')
    .mockImplementation(async () => stored as never);
  jest
    .spyOn(UserManager.prototype, 'removeUser')
    .mockImplementation(async () => {
      stored = null;
    });
  const silent = jest.spyOn(UserManager.prototype, 'signinSilent');
  const redirect = jest
    .spyOn(UserManager.prototype, 'signinRedirect')
    .mockResolvedValue();
  return { session: createOidcSession(config), silent, redirect, load };
}

describe('createOidcSession', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    window.history.replaceState(null, '', '/');
  });

  afterEach(() => {
    jest.restoreAllMocks();
    jest.useRealTimers();
  });

  describe('getAccessToken', () => {
    it('returns null for a guest', async () => {
      const { session, silent } = setUp();
      expect(await session.getAccessToken()).toBeNull();
      expect(silent).not.toHaveBeenCalled();
    });

    it('returns the current token without a renewal', async () => {
      const { session, silent } = setUp(user('a'));
      expect(await session.getAccessToken()).toBe('a');
      expect(silent).not.toHaveBeenCalled();
    });

    it('renews the token before it expires', async () => {
      const { session, silent, load } = setUp(user('a', { expires_in: 59 }));
      silent.mockImplementation(async () => load(user('b')));
      expect(await session.getAccessToken()).toBe('b');
    });

    it('keeps a valid token when the provider does not answer', async () => {
      const { session, silent } = setUp(user('a', { expires_in: 30 }));
      silent.mockRejectedValue(new TypeError('Failed to fetch'));
      expect(await session.getAccessToken()).toBe('a');
    });

    it('never returns an expired token', async () => {
      const { session, silent } = setUp(
        user('a', { expires_in: -1, expired: true })
      );
      silent.mockRejectedValue(new TypeError('Failed to fetch'));
      expect(await session.getAccessToken()).toBeNull();
    });
  });

  describe('renew', () => {
    it('runs one renewal for many calls at the same time', async () => {
      const { session, silent, load } = setUp(user('a', { expires_in: 10 }));
      silent.mockImplementation(async () => load(user('b')));

      await Promise.all([
        session.renew('a'),
        session.getAccessToken(),
        session.renew('a'),
        session.getAccessToken(),
        session.renew('a'),
      ]);
      // A late answer to a request that still had the old token.
      expect(await session.renew('a')).toBe('renewed');
      expect(silent).toHaveBeenCalledTimes(1);
    });

    it('tries the session of the provider when the refresh token is rejected', async () => {
      const { session, silent, load } = setUp(user('a'));
      silent
        .mockRejectedValueOnce(rejected())
        .mockImplementationOnce(async () => load(user('b')));
      expect(await session.renew('a')).toBe('renewed');
      expect(silent).toHaveBeenLastCalledWith({ forceIframeAuth: true });
    });

    it('signs the person out when the provider ended the session', async () => {
      const { session, silent } = setUp(user('a'));
      silent.mockRejectedValue(rejected());
      expect(await session.renew('a')).toBe('signed-out');
      expect(await session.getAccessToken()).toBeNull();
    });

    it('does not sign the person out when the network fails', async () => {
      const { session, silent } = setUp(user('a'));
      silent.mockRejectedValue(new TypeError('Failed to fetch'));
      expect(await session.renew('a')).toBe('unavailable');
      expect(await session.getAccessToken()).toBe('a');
    });
  });

  describe('start', () => {
    it('does not contact the provider for a new guest', async () => {
      const { session, silent } = setUp();
      await session.start();
      expect(silent).not.toHaveBeenCalled();
      expect(session.getSnapshot()).toEqual({
        user: null,
        isLoading: false,
        error: null,
      });
    });

    it('signs in silently after a reload', async () => {
      localStorage.setItem(HINT, '1');
      const { session, silent } = setUp();
      silent.mockResolvedValue(null);
      await session.start();
      expect(silent).toHaveBeenCalledTimes(1);
    });

    it('becomes a guest once when the silent sign-in fails', async () => {
      localStorage.setItem(HINT, '1');
      const { session, silent, redirect } = setUp();
      silent.mockRejectedValue(new Error('blocked cookie'));
      await session.start();
      expect(session.getSnapshot().isLoading).toBe(false);
      expect(session.getSnapshot().error).toBeNull();
      expect(redirect).not.toHaveBeenCalled();

      // The next page load does not try again.
      await setUp().session.start();
      expect(silent).toHaveBeenCalledTimes(1);
    });

    it('returns to the page where the sign-in started', async () => {
      window.history.replaceState(null, '', '/auth/callback?code=c&state=s');
      const { session } = setUp();
      jest
        .spyOn(UserManager.prototype, 'signinRedirectCallback')
        .mockResolvedValue(
          user('a', { state: { returnTo: '/store/product/1' } }) as never
        );
      await session.start();
      expect(session.getReturnPath()).toBe('/store/product/1');
    });

    it('does not return to another site', async () => {
      window.history.replaceState(null, '', '/auth/callback?code=c&state=s');
      const { session } = setUp();
      jest
        .spyOn(UserManager.prototype, 'signinRedirectCallback')
        .mockResolvedValue(
          user('a', { state: { returnTo: '//evil.example' } }) as never
        );
      await session.start();
      expect(session.getReturnPath()).toBe('/');
    });

    it('reports a sign-in response that is not valid', async () => {
      window.history.replaceState(null, '', '/auth/callback?code=c&state=s');
      const { session } = setUp();
      await session.start();
      expect(session.getSnapshot().user).toBeNull();
      expect(session.getSnapshot().error).toBeInstanceOf(Error);
    });
  });

  describe('login', () => {
    it('remembers the current page', async () => {
      window.history.replaceState(null, '', '/store?page=2#top');
      const { session, redirect } = setUp();
      await session.login();
      expect(redirect).toHaveBeenCalledWith({
        state: { returnTo: '/store?page=2#top' },
      });
    });

    it('does not remember another site', async () => {
      const { session, redirect } = setUp();
      await session.login('https://evil.example/');
      expect(redirect).toHaveBeenCalledWith({ state: { returnTo: '/' } });
    });

    it('does not start again and again when the API rejects each token', async () => {
      const { session, redirect } = setUp();
      await session.loginAfterRejection('/checkout');
      await session.loginAfterRejection('/checkout');
      // The page was loaded again after the sign-in.
      await setUp().session.loginAfterRejection('/checkout');
      expect(redirect).toHaveBeenCalledTimes(1);
    });
  });

  it('keeps the tokens out of the browser storage', async () => {
    jest.restoreAllMocks();
    localStorage.setItem(HINT, '1');
    const exp = Math.floor(Date.now() / 1000) + 300;
    jest
      .spyOn(UserManager.prototype, 'signinSilent')
      .mockImplementation(async function (this: UserManager) {
        const { User } = jest.requireActual('oidc-client-ts');
        const signedIn = new User({
          access_token: 'secret-access',
          refresh_token: 'secret-refresh',
          id_token: 'secret-id',
          token_type: 'Bearer',
          expires_at: exp,
          profile,
        });
        await this.storeUser(signedIn);
        await this.events.load(signedIn);
        return signedIn;
      });
    const session = createOidcSession(config);
    await session.start();

    expect(await session.getAccessToken()).toBe('secret-access');
    expect(session.getSnapshot().user?.sub).toBe('s1');
    const stored = JSON.stringify([{ ...localStorage }, { ...sessionStorage }]);
    expect(stored).not.toContain('secret');
  });
});

describe('toAuthUser', () => {
  it('uses the sub claim as the key and the roles claim as a list', () => {
    expect(
      toAuthUser({
        ...profile,
        email: 'jo@example.com',
        name: 'Jo Doe',
        roles: ['admin', 7],
      } as never)
    ).toMatchObject({
      sub: 's1',
      email: 'jo@example.com',
      displayName: 'Jo Doe',
      roles: ['admin'],
    });
  });

  it.each([undefined, 'admin', { admin: true }])(
    'gives no role for the roles claim %p',
    (roles) => {
      expect(toAuthUser({ ...profile, roles } as never).roles).toEqual([]);
    }
  );
});
