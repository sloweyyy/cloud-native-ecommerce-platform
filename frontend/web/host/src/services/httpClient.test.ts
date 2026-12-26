import { connectAuthSession } from '@ecommerce-platform/auth-provider';
import type { AuthSession } from '@ecommerce-platform/auth-provider';
import MockAdapter from 'axios-mock-adapter';

import { axiosClient } from './httpClient';

describe('the HTTP client of this app', () => {
  let api: MockAdapter;
  let token: string | null;
  const renew = jest.fn(async () => {
    token = 'new';
    return 'renewed' as const;
  });
  const loginAfterRejection = jest.fn(async () => undefined);
  const sentTokens = () =>
    api.history.map(({ headers }) => headers?.['Authorization']);

  beforeEach(() => {
    token = 'old';
    api = new MockAdapter(axiosClient);
    // The client removes the token afterwards, so keep what was sent.
    api.history.push = function (config) {
      return Array.prototype.push.call(this, {
        ...config,
        headers: { ...config.headers },
      });
    };
    connectAuthSession({
      getAccessToken: async () => token,
      renew,
      loginAfterRejection,
    } as unknown as AuthSession);
  });

  afterEach(() => {
    api.restore();
    jest.clearAllMocks();
  });

  it('sends the access token to the API', async () => {
    api.onGet('/Basket').reply(200, {});
    await axiosClient.get('/Basket');
    expect(sentTokens()).toEqual(['Bearer old']);
  });

  it('sends no token for a guest', async () => {
    token = null;
    api.onGet('/Catalog').reply(200, {});
    await axiosClient.get('/Catalog');
    expect(sentTokens()).toEqual([undefined]);
  });

  it('sends no token to another host', async () => {
    api.onGet('https://other.example/').reply(200, {});
    await axiosClient.get('https://other.example/');
    expect(sentTokens()).toEqual([undefined]);
  });

  it('renews the token once on a 401, and then goes to the sign-in', async () => {
    api.onGet('/Basket').reply(401);
    await expect(axiosClient.get('/Basket')).rejects.toBeDefined();
    expect(sentTokens()).toEqual(['Bearer old', 'Bearer new']);
    expect(renew).toHaveBeenCalledTimes(1);
    expect(loginAfterRejection).toHaveBeenCalledTimes(1);
  });
});
